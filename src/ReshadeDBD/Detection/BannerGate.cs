namespace ReshadeDBD.Detection;

internal sealed class BannerGate
{
    private DetectedMap? first;
    private long observed;
    private long quietUntil, lastSample;
    private bool latched, absent;

    public void Resume(long now)
    {
        if (latched && now - lastSample > 45000) latched = false;
    }

    public bool WaitingForConfirmation => first != null;
    public bool IsQuiet(long now) => now < quietUntil;

    public void Interrupt() => first = null;

    public void Suppress(long now)
    {
        first = null;
        quietUntil = now + 20000;
        lastSample = now;
        latched = true;
        absent = false;
    }

    public bool Observe(DetectedMap? map, long now)
    {
        lastSample = now;
        if (IsQuiet(now)) return false;
        if (latched)
        {
            if (map == null && absent) latched = false;
            absent = map == null;
            return false;
        }
        if (map != null && map == first && now - observed is >= 100 and < 2400)
        {
            Suppress(now);
            return true;
        }
        first = map;
        observed = now;
        return false;
    }
}
