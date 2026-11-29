using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class NromBoard
{
    private readonly int nametablePageShift;
    private readonly NromCartridge cartridge;
    private readonly DataBusDriver prgDataDriver;
    private readonly DataBusDriver chrDataDriver;
    private readonly int prgAddressMask;

    public NromBoard(NromCartridge cartridge, DataBus8 cpuData, DataBus8 ppuAddressData)
    {
        this.cartridge = cartridge;
        prgDataDriver = cpuData.ConnectDriver();
        chrDataDriver = ppuAddressData.ConnectDriver();
        prgAddressMask = cartridge.PrgRom.Length - 1;
        nametablePageShift = cartridge.Mirroring == NametableMirroring.Horizontal ? 1 : 0;
    }

    public void DriveProgramData(ushort address, bool selected)
    {
        // NROM-128 mirrors the lower 16 KiB at $C000. A selected write can contend.
        if (selected)
            prgDataDriver.Drive(ReadProgramByte(address & prgAddressMask));
        else
            prgDataDriver.Release();
    }

    public void DriveCharacterData(ushort address, bool selectedRead)
    {
        if (selectedRead)
            chrDataDriver.Drive(ReadCharacterByte(address & (NromCartridge.ChrRomSize - 1)));
        else
            chrDataDriver.Release();
    }

    public byte ReadProgramByte(int physicalAddress) => cartridge.PrgRom[physicalAddress];
    public byte ReadCharacterByte(int physicalAddress) => cartridge.ChrRom[physicalAddress];

    // Horizontal mirroring uses PPU A11 for CIRAM A10. Vertical uses PPU A10.
    public ushort MapNametableAddress(ushort address) =>
        (ushort)((address & 0x03FF) | ((address >> nametablePageShift) & 0x0400));
}
