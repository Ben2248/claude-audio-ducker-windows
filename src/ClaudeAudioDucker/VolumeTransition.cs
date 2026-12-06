namespace ClaudeAudioDucker;

internal sealed record Options(bool Enabled = true, int Reduction = 70, int FadeMilliseconds = 350,
    int MaximumVolume = 100, bool DuckForSpeech = false)
{
    public PlaybackLimit Limit => new((100 - Reduction) / 100f, MaximumVolume / 100f);
}

internal readonly record struct PlaybackLimit(float Gain, float Maximum)
{
    public static readonly PlaybackLimit Unrestricted = new(1f, 1f);

    public float Apply(float baseline) => Math.Min(baseline * Gain, Maximum);
}

// One baseline per session. A mixer adjustment made elsewhere becomes the new baseline.
internal sealed class VolumeTransition(float initialVolume)
{
    private float baseline = initialVolume;
    private float lastVolume = initialVolume;
    private float startVolume = initialVolume;
    private float target = initialVolume;
    private long startedAt;

    public bool InProgress { get; private set; }

    public float DesiredVolume(float current, PlaybackLimit limit, long now, int fadeMilliseconds)
    {
        if (Math.Abs(current - lastVolume) > 0.0001f)
        {
            baseline = current;
            lastVolume = current;
            // Restart from the externally chosen volume, even if the target matches.
            InProgress = false;
            target = current;
        }

        float nextTarget = limit.Apply(baseline);
        if (target != nextTarget)
        {
            startVolume = current;
            target = nextTarget;
            startedAt = now;
            InProgress = true;
        }

        if (!InProgress)
            return target;

        float progress = fadeMilliseconds == 0 ? 1f
            : Math.Clamp((now - startedAt) / (float)fadeMilliseconds, 0f, 1f);
        if (progress >= 1)
        {
            InProgress = false;
            return target;
        }

        float eased = progress * progress * (3 - 2 * progress);
        return startVolume + (target - startVolume) * eased;
    }

    public void Applied(float level) => lastVolume = level;
}
