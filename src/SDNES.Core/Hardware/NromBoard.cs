using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class NromBoard
{
    private readonly AddressBus16 ppuUpperAddress;
    private readonly Signal ciramChipEnableN;
    private readonly Signal ciramA10;
    private readonly ushort ciramAddressSourceMask;
    private readonly NromCartridge cartridge;
    private readonly DataBusDriver prgDataDriver;
    private readonly DataBusDriver chrDataDriver;
    private readonly int prgAddressMask;

    public Signal ChrChipEnableN { get; } = new() { Value = true };

    public NromBoard(
        NromCartridge cartridge,
        DataBus8 cpuData,
        AddressBus16 ppuUpperAddress,
        DataBus8 ppuAddressData,
        Signal ciramChipEnableN,
        Signal ciramA10)
    {
        this.cartridge = cartridge;
        this.ppuUpperAddress = ppuUpperAddress;
        this.ciramChipEnableN = ciramChipEnableN;
        this.ciramA10 = ciramA10;
        prgDataDriver = cpuData.ConnectDriver();
        chrDataDriver = ppuAddressData.ConnectDriver();
        prgAddressMask = cartridge.PrgRom.Length - 1;
        ciramAddressSourceMask = cartridge.Mirroring == NametableMirroring.Horizontal
            ? (ushort)0x0800
            : (ushort)0x0400;
    }

    public void DriveProgramData(ushort address, bool selected)
    {
        // NROM-128 mirrors the lower 16 KiB at $C000. A selected write can contend.
        if (selected)
            prgDataDriver.Drive(ReadProgramByte(address & prgAddressMask));
        else
            prgDataDriver.Release();
    }

    public void DriveCharacterData(ushort address, bool reading)
    {
        if (reading && !ChrChipEnableN.Value)
            chrDataDriver.Drive(ReadCharacterByte(address & (NromCartridge.ChrRomSize - 1)));
        else
            chrDataDriver.Release();
    }

    public byte ReadProgramByte(int physicalAddress) => cartridge.PrgRom[physicalAddress];
    public byte ReadCharacterByte(int physicalAddress) => cartridge.ChrRom[physicalAddress];

    public void DriveNametableAndChrSelectPins()
    {
        ushort upperAddress = ppuUpperAddress.Value;
        bool nametableSpace = (upperAddress & 0x2000) != 0;
        ChrChipEnableN.Value = nametableSpace;
        ciramChipEnableN.Value = !nametableSpace;
        ciramA10.Value = (upperAddress & ciramAddressSourceMask) != 0;
    }
}
