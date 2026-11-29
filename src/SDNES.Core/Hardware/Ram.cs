namespace SDNES.Hardware;

internal sealed class Ram
{
    public const int Capacity = 2048;

    private readonly byte[] storage = new byte[Capacity];
    private int? pendingWriteAddress;

    public void UpdateWriteWindow(int address, bool writing, DataBus8 settledData)
    {
        if (writing)
        {
            pendingWriteAddress = address;
            return;
        }

        if (pendingWriteAddress is not int previousAddress)
            return;

        // Closing the window consumes the old bus sample exactly once.
        pendingWriteAddress = null;
        if (settledData.KnownMask != byte.MaxValue)
            throw new UndefinedSramWriteException(previousAddress, settledData.ReadFaultSample());
        storage[previousAddress] = settledData.Value;
    }

    public void CancelWriteWindow() => pendingWriteAddress = null;

    public byte ReadPhysicalByte(int address) => storage[address];
}
