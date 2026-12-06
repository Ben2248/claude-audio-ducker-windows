using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

// Sleeps until Windows reports a change. Timers only run during a fade or after a failure.
internal sealed class AudioMonitor : IDisposable
{
    private const int FadeInterval = 25;
    private const int FirstRetryDelay = 500;
    private const int LongestRetryDelay = 30_000;
    private const long NoRetry = long.MaxValue;
    private readonly AutoResetEvent changed = new(false);
    private readonly Thread worker;
    private volatile Options options;
    private volatile bool stopping;
    private volatile string status = "Checking audio ...";
    private int retryDelay = FirstRetryDelay;
    private bool recovering;

    public AudioMonitor(Options options)
    {
        this.options = options;
        worker = new Thread(Run) { IsBackground = true, Name = "Core Audio" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }

    public string Status => status;

    public void Configure(Options value)
    {
        options = value;
        Signal();
    }

    private void Signal() => changed.Set();

    private void Run()
    {
        while (!stopping)
        {
            try
            {
                using var audio = new CoreAudio(Signal);
                Monitor(audio);
            }
            catch (Exception error) when (error is COMException or InvalidCastException)
            {
            }

            if (stopping)
                break;

            // The audio service stopped or failed. Give it time before starting over.
            status = "Windows audio unavailable";
            recovering = true;
            changed.WaitOne(NextRetryDelay());
        }
    }

    private int NextRetryDelay()
    {
        int delay = retryDelay;
        retryDelay = Math.Min(delay * 2, LongestRetryDelay);
        return delay;
    }

    private void Monitor(CoreAudio audio)
    {
        var tracked = new Dictionary<string, TrackedSession>();
        var processes = new Dictionary<uint, bool?>();
        long retryAt = NoRetry;
        bool scan = true; // False for the timer ticks of a fade, which only move volumes.
        bool ducking = false;
        try
        {
            while (!stopping && !audio.ServiceStopped)
            {
                long now = Environment.TickCount64;
                Options settings = options;
                bool complete = true;
                if (scan)
                {
                    processes.Clear();
                    complete = audio.Synchronize();
                    // After a restart of the audio service, an empty list means it is not ready yet.
                    if (recovering)
                        complete &= audio.HasDevices;

                    ducking = IsClaudeRecording(ref complete) && settings.Enabled;
                    foreach (var (id, session) in tracked)
                    {
                        if (session.Audio.IsLost)
                        {
                            Restore(session);
                            Forget(id, session);
                        }
                    }

                    audio.ReleaseRetired();
                    if (ducking && settings.Limit != PlaybackLimit.Unrestricted)
                    {
                        foreach (var session in audio.Sessions(AudioFlow.Render))
                            complete &= TrackPlayback(session);
                    }
                }

                PlaybackLimit limit = ducking && settings.Enabled ? settings.Limit : PlaybackLimit.Unrestricted;
                bool animating = false;
                foreach (var (id, session) in tracked)
                {
                    // Restore paused sessions promptly, before Windows can retire them.
                    bool retired = scan && session.Audio.TryGetState(out var state) && state != SessionState.Active;
                    var result = session.Update(retired ? PlaybackLimit.Unrestricted : limit, now,
                        retired ? 0 : settings.FadeMilliseconds, scan);
                    if (result == UpdateResult.Finished)
                        Forget(id, session);

                    animating |= result == UpdateResult.Animating;
                    complete &= result != UpdateResult.Failed;
                }

                if (scan)
                {
                    status = !settings.Enabled ? "Paused"
                        : !complete ? "Some Windows audio devices are unavailable"
                        : ducking ? "Claude is using the microphone" : "Waiting for Claude";
                }

                if (scan && complete)
                {
                    retryAt = NoRetry;
                    retryDelay = FirstRetryDelay;
                    recovering = false;
                }
                else if (!complete && (retryAt == NoRetry || now >= retryAt))
                    retryAt = now + NextRetryDelay();

                int wait = animating ? FadeInterval : Timeout.Infinite;
                if (retryAt != NoRetry)
                {
                    int untilRetry = (int)Math.Max(1, retryAt - Environment.TickCount64);
                    wait = animating ? Math.Min(wait, untilRetry) : untilRetry;
                }

                bool signalled = changed.WaitOne(wait);
                scan = signalled || Environment.TickCount64 >= retryAt;
            }
        }
        finally
        {
            foreach (var session in tracked.Values)
                Restore(session);
        }

        bool? IsClaude(uint pid)
        {
            if (!processes.TryGetValue(pid, out bool? result))
            {
                result = AudioSession.IsClaude(pid);
                processes.Add(pid, result);
            }

            return result;
        }

        bool IsClaudeRecording(ref bool complete)
        {
            bool recording = false;
            foreach (var session in audio.Sessions(AudioFlow.Capture))
            {
                if (!session.TryGetState(out var state))
                    complete = false;
                else if (state == SessionState.Active)
                {
                    if (session.GetProcessId(out uint pid) < 0)
                        complete = false;
                    else
                        recording |= IsClaude(pid) == true;
                }
            }

            return recording;
        }

        // Returns false if the session could not be read.
        bool TrackPlayback(AudioSession session)
        {
            if (tracked.ContainsKey(session.Id))
                return true;

            if (!session.TryGetState(out var state))
                return false;

            if (state != SessionState.Active)
                return true;

            if (!session.IsSystemSounds)
            {
                int hr = session.GetProcessId(out uint pid);
                if (hr < 0)
                    return false;

                // A cross-process session cannot safely be attributed to a single application.
                if (hr != 0 || IsClaude(pid) != false)
                    return true;
            }

            if (session.Volume is not { } volume)
                return true;

            if (volume.GetMasterVolume(out float level) < 0)
                return false;

            if (level > 0)
            {
                tracked.Add(session.Id, new TrackedSession(session, volume, level));
                session.InUse = true;
            }

            return true;
        }

        void Forget(string id, TrackedSession session)
        {
            tracked.Remove(id);
            session.Audio.InUse = false;
        }
    }

    private static void Restore(TrackedSession session)
    {
        try { session.Update(PlaybackLimit.Unrestricted, Environment.TickCount64, 0, true); }
        catch (COMException) { }
    }

    public void Dispose()
    {
        stopping = true;
        Signal();
        worker.Join();
        changed.Dispose();
    }

    private enum UpdateResult { Steady, Animating, Finished, Failed }

    private sealed class TrackedSession(AudioSession audio, ISessionVolume volume, float initialVolume)
    {
        private readonly VolumeTransition transition = new(initialVolume);
        private PlaybackLimit? previousLimit;

        public AudioSession Audio => audio;

        public UpdateResult Update(PlaybackLimit limit, long now, int fadeMilliseconds, bool scan)
        {
            if (!scan && !transition.InProgress && limit == previousLimit)
                return UpdateResult.Steady;

            int hr = volume.GetMasterVolume(out float current);
            if (hr < 0)
                return HandleVolumeFailure(hr);

            float desired = transition.DesiredVolume(current, limit, now, fadeMilliseconds);
            if (current != desired)
            {
                hr = volume.SetMasterVolume(desired, AudioSession.VolumeEventContext);
                if (hr < 0)
                    return HandleVolumeFailure(hr);

                transition.Applied(desired);
            }

            previousLimit = limit;
            if (transition.InProgress)
                return UpdateResult.Animating;

            return limit == PlaybackLimit.Unrestricted ? UpdateResult.Finished : UpdateResult.Steady;
        }

        private static UpdateResult HandleVolumeFailure(int hr) => hr switch
        {
            unchecked((int)0x88890004) => UpdateResult.Finished, // Device invalidated.
            unchecked((int)0x88890026) => UpdateResult.Finished, // Resources invalidated.
            _ => UpdateResult.Failed // Transient, so try again later.
        };
    }
}
