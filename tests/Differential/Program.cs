using System.Globalization;
using System.Security.Cryptography;
using SDNES;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Apu;
using SDNES.Hardware.Ppu;
using SDNES.Performance;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int offset = int.Parse(args[0]);
int end = int.Parse(args[1]);
int detailStart = int.Parse(args[2]);
const int checkpointInterval = 65_536;
const int pressEdge = 123;
const int resetEdge = 2_601_233;
const int releaseEdge = 2_601_407;
byte[] image = args[3] switch
{
    "render" => BenchmarkFixture.MakeNromImage(),
    "transfers" => MakeTransferFixture(),
    "rendering-read" => MakeRenderingReadFixture(),
    var path => File.ReadAllBytes(path)
};
var board = new Motherboard(CartridgeImageLoader.LoadSupported(image), ppuStartupOffset: offset);
using var buffer = new MemoryStream();
using var records = new StreamWriter(buffer, leaveOpen: true);
SettledBehavior previous = SettledBehavior.Read(board);
MapperPins previousMapperPins = ReadMapperPins();
if (board.Mmc3 is not null)
    Record(0, "MMC3", previousMapperPins);
Record(0, "Power", previous);
int edge = 0;
while (edge < end)
{
#if TURBO_SCHEDULER
    int nextInput = edge < pressEdge ? pressEdge :
        edge < resetEdge ? resetEdge : edge < releaseEdge ? releaseEdge : end;
    int untilCheckpoint = checkpointInterval - edge % checkpointInterval;
    int advance = Math.Min(board.TransitionsToNextAction,
        Math.Min(untilCheckpoint, Math.Min(end - edge, nextInput - edge)));
#else
    int advance = 1;
#endif
    edge += advance;
    switch (edge)
    {
        case pressEdge:
            board.Controller1!.PressedButtons = ControllerButtons.A | ControllerButtons.Right;
            break;
        case resetEdge:
            board.Reset.RequestWarmReset();
            break;
        case releaseEdge:
            board.Controller1!.PressedButtons = ControllerButtons.None;
            break;
    }

    try
    {
#if TURBO_SCHEDULER
        board.AdvanceClockBy(advance);
#else
        board.StepClockEdge();
#endif
    }
    catch (UndefinedHardwareSampleException exception)
    {
        Record(edge, "Fault", exception.Message);
        Checkpoint(edge);
        if (detailStart < 0)
            Console.WriteLine($"{edge} FAULT");
        Environment.ExitCode = 2;
        return;
    }

    SettledBehavior current = SettledBehavior.Read(board);
    if (current.Cpu != previous.Cpu || board.Cpu.CpuCycleBoundary)
        Record(edge, "CPU", current.Cpu);
    if (current.Ppu != previous.Ppu)
        Record(edge, "PPU", current.Ppu);
    if (board.Mmc3 is not null)
    {
        MapperPins pins = ReadMapperPins();
        if (pins != previousMapperPins)
            Record(edge, "MMC3", pins);
        previousMapperPins = pins;
    }
    if (current.Audio != previous.Audio)
        Record(edge, "APU", current.Audio);
    if (current.Pixel is DigitalPixel pixel)
        Record(edge, "Pixel", pixel);
    previous = current;

    if (edge % checkpointInterval == 0 || edge == end)
        Checkpoint(edge);
}

MapperPins ReadMapperPins()
{
#if TURBO_SCHEDULER
    return new((board.Ppu.UpperMemoryAddress & 0x1000) != 0, board.CartridgeIrqN);
#else
    return new((board.PpuUpperAddress.Value & 0x1000) != 0, board.CartridgeIrqN.Value);
#endif
}

void Record<T>(int edge, string domain, T value)
{
    if (detailStart < 0)
        records.WriteLine($"{edge} {domain} {value}");
    else if (edge >= detailStart)
        Console.WriteLine($"{edge} {domain} {value}");
}

void Checkpoint(int edge)
{
    if (edge < detailStart)
        return;

    // Include unobserved effects such as a dropped store, even if the workload
    // never reads the affected address back. Dump bytes only during replay.
    Memory("WRAM", 2_048, board.Wram.ReadPhysicalByte);
    Memory("CIRAM", 2_048, board.Ciram.ReadPhysicalByte);
    Memory("OAM", 256, board.Ppu.ReadPhysicalOam);
    if (board.Mmc3 is { } mmc3 && image[10] != 0)
        Memory("PRG-RAM", 8192, mmc3.ReadPrgRamByte);
    Memory("Palette", 32, board.Ppu.ReadPhysicalPalette);
    if (detailStart < 0)
    {
        records.Flush();
        Console.WriteLine($"{edge} {Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))}");
        buffer.SetLength(0);
    }

    void Memory(string name, int size, Func<int, byte> read)
    {
        var bytes = new byte[size];
        for (int address = 0; address < size; address++)
            bytes[address] = read(address);
        Record(edge, name, Convert.ToHexString(bytes));
    }
}

static byte[] MakeTransferFixture()
{
    byte[] image = BenchmarkFixture.MakeNromImage();
    const int prg = 16;
    int loop = Array.IndexOf(image, (byte)0x4C, prg);
    byte[] program =
    [
        0xA9, 0x80, 0x8D, 0x00, 0x20,   // Enable vblank NMI.
        0xA9, 0x0F, 0x8D, 0x10, 0x40,   // Schedule a DMC fetch.
        0xA9, 0x00, 0x8D, 0x12, 0x40, 0x8D, 0x13, 0x40,
        0xA9, 0x11, 0x8D, 0x15, 0x40,
        0xA9, 0x02, 0x8D, 0x14, 0x40,   // OAM DMA from WRAM.
        0xA9, 0x07, 0x8D, 0x16, 0x40,   // Exercise all outputs while latching both controllers.
        0xA9, 0x00, 0x8D, 0x16, 0x40,
        0xA2, 0x08,                     // Read one full serial packet.
        0xAD, 0x16, 0x40, 0x95, 0x00, 0xCA, 0xD0, 0xF8,
        0x4C, (byte)(loop - prg + 5), 0x80
    ];
    program.CopyTo(image, loop);
    image[prg + 0x0100] = 0xE6;         // INC $10; RTI
    image[prg + 0x0101] = 0x10;
    image[prg + 0x0102] = 0x40;
    image[prg + 0x3FFA] = 0x00;
    image[prg + 0x3FFB] = 0x81;
    return image;
}

static byte[] MakeRenderingReadFixture()
{
    byte[] image = BenchmarkFixture.MakeNromImage();
    const int prg = 16;
    int loop = Array.IndexOf(image, (byte)0x4C, prg);
    byte[] program =
    [
        0xAD, 0x07, 0x20, // Read PPUDATA while the renderer is fetching.
        0x95, 0x00, 0xE8, // Leave successive CPU-visible samples in WRAM.
        0x4C, (byte)(loop - prg), 0x80
    ];
    program.CopyTo(image, loop);
    return image;
}

internal readonly record struct MapperPins(bool A12, bool IrqN);

internal readonly record struct BusValue(byte Value, byte Driven, byte Known, byte Conflict)
{
    public static BusValue Read(DataBus8 bus) =>
        new(bus.Value, bus.DrivenMask, bus.KnownMask, bus.ConflictMask);
}

internal readonly record struct CpuBehavior(
    ushort Address, bool Read, bool TransferActive, bool WritableRam, bool CartridgeSelected,
    bool PpuRegisterSelected, BusValue Data, byte InternalData,
    ushort Pc, byte A, byte X, byte Y, byte Stack, byte Status, bool OpcodeFetch,
    bool Reset, bool Nmi, bool NmiAccepted, bool IrqSampled, bool IrqAccepted,
    bool Held, bool OamRead, bool OamWrite, bool DmcRead, bool Get,
        byte? OamOffset, byte? OamData, byte ControllerOutputs, byte Controller1, byte Controller2);

internal readonly record struct PpuBehavior(
    int Scanline, int Dot, bool OddFrame, bool Vblank, bool SpriteZeroHit, bool Overflow,
    bool MemoryRead, bool MemoryWrite, ushort? Address, BusValue? Data,
    byte Control, byte Mask, byte OamAddress, ushort VramAddress, byte ReadBuffer);

internal readonly record struct AudioBehavior(
    AudioLevels Levels, bool FrameIrq, bool DmcIrq, int FrameSequenceAge, bool FiveStepMode,
    ushort DmcAddress, bool DmcSampleGetPending);

internal readonly record struct SettledBehavior(
    CpuBehavior Cpu, PpuBehavior Ppu, AudioBehavior Audio, DigitalPixel? Pixel)
{
    public static SettledBehavior Read(Motherboard board)
    {
        var cpu = board.Cpu;
        var core = cpu.Core;
        var ppu = board.Ppu;
        var apu = cpu.Apu;
#if TURBO_SCHEDULER
        bool ppuRead = ppu.MemoryStrobes.Read;
        bool ppuWrite = ppu.MemoryStrobes.Write;
        ushort ppuAddress = board.PpuMemoryAddress;
        byte controllerOutputs = cpu.ControllerOutputs;
        bool nmiAsserted = !board.NmiN;
        bool m2High = cpu.M2High;
        bool resetAsserted = !board.Reset.Released;
        ushort cpuAddress = cpu.ExternalAddress;
        bool cpuRead = cpu.ExternalRead;
        bool wramSelected = board.WramSelected;
        bool programRomSelected = board.ProgramRomSelected;
        bool ppuRegistersSelected = board.PpuRegistersSelected;
#else
        bool ppuRead = !board.PpuReadN.Value;
        bool ppuWrite = !board.PpuWriteN.Value;
        ushort ppuAddress = board.PpuMemoryAddress.Value;
        byte controllerOutputs = (byte)((board.Out0.Value ? 1 : 0)
            | (board.Out1.Value ? 2 : 0) | (board.Out2.Value ? 4 : 0));
        bool nmiAsserted = !board.NmiN.Value;
        bool m2High = board.M2.Value;
        bool resetAsserted = !board.Reset.ResetN.Value;
        ushort cpuAddress = board.CpuAddress.Value;
        bool cpuRead = board.CpuRead.Value;
        bool wramSelected = !board.WramChipEnableN.Value;
        bool programRomSelected = !board.CartridgeRomSelectN.Value;
        bool ppuRegistersSelected = !board.PpuCpuChipSelectN.Value;
#endif
#if TURBO_SCHEDULER
        bool activeFiveStepMode = apu.ActiveFiveStepMode;
#else
        bool activeFiveStepMode = apu.FiveStepMode;
#endif
        bool ppuMemoryActive = ppuRead || ppuWrite;
        return new(
            new(cpuAddress, cpuRead, m2High,
                wramSelected, programRomSelected, ppuRegistersSelected,
                BusValue.Read(board.CpuData), cpu.InternalRetainedData,
                core.ProgramCounter, core.A, core.X, core.Y, core.StackPointer, core.ProcessorStatus,
                core.OpcodeFetchPending, resetAsserted, nmiAsserted,
                core.NmiAccepted, core.IrqLevelSampled, core.IrqAccepted, cpu.CoreReadHeld,
                cpu.OamDmaReading, cpu.OamDmaWriting, cpu.DmcDmaReading, cpu.DmaGetCycle,
                cpu.OamDmaSourceOffset, cpu.OamDmaBufferedByte, controllerOutputs,
                board.Controller1!.ShiftRegister, board.Controller2!.ShiftRegister),
            new(ppu.Scanline, ppu.Dot, ppu.OddFrame, ppu.Vblank, ppu.SpriteZeroHit, ppu.SpriteOverflow,
                ppuRead, ppuWrite, ppuMemoryActive ? ppuAddress : null,
                ppuMemoryActive ? BusValue.Read(board.PpuAddressData) : null,
                ppu.Control, ppu.Mask, ppu.OamAddress, ppu.CurrentVramAddress, ppu.VramReadBuffer),
            new(apu.ChannelLevels, apu.Status.FrameInterruptRequested, apu.Dmc.InterruptRequested,
                apu.FrameSequenceAge, activeFiveStepMode, apu.Dmc.ReaderAddress, cpu.DmcSampleGetPending),
            ppu.PixelAtThisEdge);
    }
}
