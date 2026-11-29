using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class NromBoard
{
    private readonly int nametablePageShift;
    private readonly NromCartridge cartridge;
    private readonly int prgAddressMask;

    public NromBoard(NromCartridge cartridge)
    {
        this.cartridge = cartridge;
        prgAddressMask = cartridge.PrgRom.Length - 1;
        nametablePageShift = cartridge.Mirroring == NametableMirroring.Horizontal ? 1 : 0;
    }

    // NROM-128 mirrors the lower 16 KiB at $C000.
    public byte ReadMappedProgramByte(ushort address) => ReadProgramByte(address & prgAddressMask);

    public byte ReadPatternByte(ushort address) => ReadCharacterByte(address & (NromCartridge.ChrRomSize - 1));

    public byte ReadProgramByte(int physicalAddress) => cartridge.PrgRom[physicalAddress];
    public byte ReadCharacterByte(int physicalAddress) => cartridge.ChrRom[physicalAddress];

    // Horizontal mirroring uses PPU A11 for CIRAM A10. Vertical uses PPU A10.
    public ushort MapNametableAddress(ushort address) =>
        (ushort)((address & 0x03FF) | ((address >> nametablePageShift) & 0x0400));
}
