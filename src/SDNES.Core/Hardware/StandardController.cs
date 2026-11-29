namespace SDNES.Hardware;

// One 4021 shift register with active-low button inputs.
internal sealed class StandardController
{
    private byte shiftRegister = byte.MaxValue;
    private bool previousParallelLoad;
    private bool wasSelected;

    public ControllerButtons PressedButtons { get; set; }
    public byte ShiftRegister => shiftRegister;
    public bool SerialDataN => (shiftRegister & 1) != 0;

    public void ApplyPortLevels(bool parallelLoad, bool selected)
    {
        if (parallelLoad || previousParallelLoad)
        {
            shiftRegister = (byte)((byte)PressedButtons ^ byte.MaxValue);
        }
        else if (wasSelected && !selected)
        {
            // Ending a read clocks the shift register. A raw low enters at the top.
            shiftRegister >>= 1;
        }

        previousParallelLoad = parallelLoad;
        wasSelected = selected;
    }
}
