namespace SDNES.Hardware;

internal sealed class Ram
{
    public const int Capacity = 2048;
    private const int NoPendingWrite = -1;

    private readonly byte[] storage = new byte[Capacity];
    private int pendingWriteAddress = NoPendingWrite;

    public void HoldWriteWindow(int address) => pendingWriteAddress = address;

    public bool TryCloseWriteWindow(out int address)
    {
        address = pendingWriteAddress;
        if (address == NoPendingWrite)
            return false;
        pendingWriteAddress = NoPendingWrite;
        return true;
    }

    public void CancelWriteWindow() => pendingWriteAddress = NoPendingWrite;

    public byte ReadPhysicalByte(int address) => storage[address];
    public void WritePhysicalByte(int address, byte value) => storage[address] = value;
}
