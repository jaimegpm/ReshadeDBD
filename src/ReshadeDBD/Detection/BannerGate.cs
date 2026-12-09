namespace ReshadeDBD.Detection;

internal sealed class BannerGate
{
    private DetectedMap? first, failed, skipped;
    private long observed;
    private long quietUntil, lastSample;
    private bool latched, absent;

    public void Resume(long now)
    {
        if (now - lastSample > 45000) ClearBanner();
    }

    public bool WaitingForConfirmation => first != null;
    public bool IsQuiet(long now) => now < quietUntil;

    public void Interrupt() => first = null;

    public void Failed(DetectedMap map)
    {
        if (failed == map) Skip(map);
        else failed = map;
    }

    public void Skip(DetectedMap map) => skipped = map;

    private void ClearBanner()
    {
        first = failed = skipped = null;
        latched = absent = false;
    }

    public void Suppress(long now)
    {
        ClearBanner();
        quietUntil = now + 20000;
        lastSample = now;
        latched = true;
    }

    public bool Observe(DetectedMap? map, long now)
    {
        lastSample = now;
        if (IsQuiet(now)) return false;
        if (map == null)
        {
            first = null;
            if (absent) ClearBanner();
            absent = true;
            return false;
        }
        absent = false;
        if (latched || skipped == map || failed != null && map != failed)
        {
            first = null;
            return false;
        }
        if (map == first && now - observed is >= 100 and < 2400)
        {
            first = null;
            return true;
        }
        first = map;
        observed = now;
        return false;
    }
}
