using System.Runtime.InteropServices;

namespace ClaudeAudioDucker;

internal sealed class AudioMonitor : IDisposable
{
    private const int ScanInterval = 300;
    private const int FadeInterval = 25;
    private readonly AutoResetEvent changed = new(false);
    private readonly Thread worker;
    private volatile Options options;
    private volatile bool stopping;
    private volatile string status = "Checking audio ...";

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
        changed.Set();
    }

    private void Run()
    {
        while (!stopping)
        {
            try
            {
                using var audio = new CoreAudio();
                Monitor(audio);
            }
            catch (Exception error) when (error is COMException or InvalidCastException)
            {
                status = "Windows audio unavailable";
                changed.WaitOne(1500);
            }
        }
    }

    private void Monitor(CoreAudio audio)
    {
        var tracked = new Dictionary<string, TrackedSession>();
        var processes = new Dictionary<uint, bool?>();
        long nextScan = 0;
        bool ducking = false;
        try
        {
            while (!stopping)
            {
                long now = Environment.TickCount64;
                Options settings = options;
                PlaybackLimit configuredLimit = settings.Limit;
                bool scan = now >= nextScan;
                if (scan)
                {
                    nextScan = now + ScanInterval;
                    processes.Clear();
                    bool claudeIsRecording = false;
                    bool captureAvailable = !settings.Enabled || audio.Scan(AudioFlow.Capture, session =>
                    {
                        if (!claudeIsRecording && session.TryGetState(out var state) &&
                            state == SessionState.Active && session.GetProcessId(out uint pid) >= 0)
                            claudeIsRecording = IsClaude(pid) == true;
                        return false;
                    });
                    ducking = claudeIsRecording;
                    bool renderAvailable = !ducking || configuredLimit == PlaybackLimit.Unrestricted ||
                        audio.Scan(AudioFlow.Render, TrackPlayback);
                    status = !settings.Enabled ? "Paused"
                        : !captureAvailable || !renderAvailable ? "Some Windows audio devices are unavailable"
                        : ducking ? "Claude is using the microphone" : "Waiting for Claude";
                }

                PlaybackLimit limit = ducking && settings.Enabled ? configuredLimit : PlaybackLimit.Unrestricted;
                bool animating = false;
                foreach (var (id, session) in tracked)
                {
                    // Restore paused sessions promptly, before Windows can retire them.
                    bool retired = scan && session.Audio.TryGetState(out var state) && state != SessionState.Active;
                    var result = session.Update(retired ? PlaybackLimit.Unrestricted : limit, now,
                        retired ? 0 : settings.FadeMilliseconds, scan);
                    if (result == UpdateResult.Finished)
                    {
                        tracked.Remove(id);
                        session.Audio.Dispose();
                    }

                    animating |= result == UpdateResult.Animating;
                }

                int delay = animating ? FadeInterval : (int)Math.Max(1, nextScan - Environment.TickCount64);
                if (!stopping && changed.WaitOne(delay))
                    nextScan = 0;
            }
        }
        finally
        {
            foreach (var session in tracked.Values)
            {
                try { session.Update(PlaybackLimit.Unrestricted, Environment.TickCount64, 0, true); }
                catch (COMException) { }
                finally { session.Audio.Dispose(); }
            }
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

        bool TrackPlayback(AudioSession session)
        {
            if (!session.TryGetState(out var state) || state != SessionState.Active ||
                !session.TryGetId(out string id) || tracked.ContainsKey(id))
                return false;

            // A cross-process session cannot safely be attributed to a single application.
            if (!session.IsSystemSounds && (session.GetProcessId(out uint pid) != 0 || IsClaude(pid) != false))
                return false;

            if (session.Volume is not { } volume || volume.GetMasterVolume(out float level) < 0 || level <= 0)
                return false;

            tracked.Add(id, new TrackedSession(session, volume, level));
            return true;
        }
    }

    public void Dispose()
    {
        stopping = true;
        changed.Set();
        worker.Join();
        changed.Dispose();
    }

    private enum UpdateResult { Steady, Animating, Finished }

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
                hr = volume.SetMasterVolume(desired, VolumeEventContext);
                if (hr < 0)
                    return HandleVolumeFailure(hr);

                transition.Applied(desired);
            }

            previousLimit = limit;
            if (transition.InProgress)
                return UpdateResult.Animating;

            return limit == PlaybackLimit.Unrestricted ? UpdateResult.Finished : UpdateResult.Steady;
        }

        private static readonly Guid VolumeEventContext = new("2DF7F0F6-0564-4254-954A-AC3995B539C6");

        private static UpdateResult HandleVolumeFailure(int hr) => hr switch
        {
            unchecked((int)0x88890004) => UpdateResult.Finished, // Device invalidated.
            unchecked((int)0x88890026) => UpdateResult.Finished, // Resources invalidated.
            _ => UpdateResult.Steady // Retry transient failures at the next scan.
        };
    }
}
