namespace SDNES.Hardware;

internal sealed class ConsoleReset
{
    private bool warmResetRequested;

    // The shared reset is initially asserted during cold power-on.
    public bool Released { get; private set; }

    public void RequestWarmReset()
    {
        if (Released)
            warmResetRequested = true;
    }

    public bool AdvanceAtCpuCycleBoundary()
    {
        if (!warmResetRequested && Released)
            return false;

        // Hold from an assertion boundary to the next boundary of the same divider.
        Released = !warmResetRequested;
        warmResetRequested = false;
        return true;
    }
}
