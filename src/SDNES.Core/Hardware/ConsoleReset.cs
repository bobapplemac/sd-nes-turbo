namespace SDNES.Hardware;

internal sealed class ConsoleReset
{
    private bool warmResetRequested;

    // Both chips share this active-low line, initially asserted during cold power-on.
    public Signal ResetN { get; } = new();

    public void RequestWarmReset()
    {
        if (ResetN.Value)
            warmResetRequested = true;
    }

    public bool AdvanceAtCpuCycleBoundary()
    {
        if (!warmResetRequested && ResetN.Value)
            return false;

        // Hold from an assertion boundary to the next boundary of the same divider.
        ResetN.Value = !warmResetRequested;
        warmResetRequested = false;
        return true;
    }
}
