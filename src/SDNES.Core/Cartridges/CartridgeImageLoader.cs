namespace SDNES.Cartridges;

public static class CartridgeImageLoader
{
    private const int HeaderSize = 16;
    private const string TrailingDataMessage = "The image contains data after its declared CHR-ROM.";

    public static NromCartridge Load(ReadOnlySpan<byte> image) => (NromCartridge)LoadImage(image, allowMappers: false);

    public static NromCartridge Load(Stream image) => (NromCartridge)LoadImage(image, allowMappers: false);

    public static CartridgeImage LoadSupported(ReadOnlySpan<byte> image) => LoadImage(image, allowMappers: true);

    public static CartridgeImage LoadSupported(Stream image) => LoadImage(image, allowMappers: true);

    private static CartridgeImage LoadImage(ReadOnlySpan<byte> image, bool allowMappers)
    {
        if (image.Length < HeaderSize)
            throw TruncatedSection("header");

        CartridgeHeader header = ParseHeader(image[..HeaderSize], allowMappers);
        int chrRomOffset = HeaderSize + header.PrgSize;
        int declaredImageLength = chrRomOffset + header.ChrSize;
        if (image.Length < chrRomOffset)
            throw TruncatedSection("PRG-ROM");
        if (image.Length < declaredImageLength)
            throw TruncatedSection("CHR-ROM");
        if (image.Length > declaredImageLength)
            throw new InvalidDataException(TrailingDataMessage);

        return Create(header, image[HeaderSize..chrRomOffset], image[chrRomOffset..]);
    }

    private static CartridgeImage LoadImage(Stream image, bool allowMappers)
    {
        ArgumentNullException.ThrowIfNull(image);

        Span<byte> headerBytes = stackalloc byte[HeaderSize];
        ReadDeclaredBytes(image, headerBytes, "header");
        CartridgeHeader header = ParseHeader(headerBytes, allowMappers);
        byte[] prgRom = new byte[header.PrgSize];
        byte[] chrRom = new byte[header.ChrSize];
        ReadDeclaredBytes(image, prgRom, "PRG-ROM");
        ReadDeclaredBytes(image, chrRom, "CHR-ROM");
        if (image.ReadByte() != -1)
            throw new InvalidDataException(TrailingDataMessage);

        return Create(header, prgRom, chrRom);
    }

    private static CartridgeImage Create(CartridgeHeader header, ReadOnlySpan<byte> prg, ReadOnlySpan<byte> chr) =>
        header.Mmc3Board is { } mmc3
            ? new Mmc3Cartridge(mmc3, header.AlternateIrq, header.Mirroring, prg, chr)
            : header.Mmc1Board is { } mmc1
                ? new Mmc1Cartridge(mmc1, prg, chr)
                : NromCartridge.Create(header.Variant, header.Mirroring, prg, chr);

    private static CartridgeHeader ParseHeader(ReadOnlySpan<byte> header, bool allowMappers)
    {
        if (!header[..4].SequenceEqual("NES\u001A"u8))
            throw new InvalidDataException("The iNES/NES 2.0 magic is missing.");

        byte flags6 = header[6];
        byte flags7 = header[7];
        int headerFormat = flags7 & 0x0C;
        bool nes20 = headerFormat == 0x08;
        if (!nes20 && headerFormat != 0)
            throw new NotSupportedException("Header byte 7 declares an unsupported iNES format.");
        if (!nes20 && header[10..].ContainsAnyExcept((byte)0))
            throw new NotSupportedException("Nonzero legacy header bytes 10–15 make the iNES format ambiguous.");

        int mapper = (flags6 >> 4) | (flags7 & 0xF0);
        if (nes20)
            mapper |= (header[8] & 0x0F) << 8;

        if (mapper != 0 && (!allowMappers || mapper is not (1 or 4)))
            throw new NotSupportedException($"Mapper {mapper} is outside the supported cartridge scope.");
        if (mapper == 0 && nes20 && (header[8] >> 4) != 0)
            throw new NotSupportedException("Only mapper 0 submapper 0 is supported.");
        if ((flags7 & 3) != 0)
            throw new NotSupportedException("Only the standard NES console type is supported.");
        if (mapper == 0 && (flags6 & 0x02) != 0)
            throw new NotSupportedException("Header byte 6 declares battery-backed memory.");
        if ((flags6 & 0x04) != 0)
            throw new NotSupportedException("Header byte 6 declares a trainer.");
        if ((flags6 & 0x08) != 0)
            throw new NotSupportedException("Header byte 6 declares four-screen mirroring.");

        if (nes20)
            ValidateNes20Extensions(header, mapper == 0);
        else
            ValidateInesExtensions(header);

        int prgSize = ReadRomSize(header[4], nes20 ? header[9] & 0x0F : 0, NromCartridge.Nrom128PrgSize, "PRG-ROM");
        int chrSize = ReadRomSize(header[5], nes20 ? header[9] >> 4 : 0, NromCartridge.ChrRomSize, "CHR-ROM");
        if (mapper == 1)
        {
            if (!nes20)
                throw new NotSupportedException("Mapper 1 requires NES 2.0 board metadata.");
            Mmc1BoardKind board = ClassifyMmc1(header, prgSize, chrSize);
            return new CartridgeHeader(prgSize, chrSize, default, default, board);
        }

        var mirroring = (flags6 & 1) == 0 ? NametableMirroring.Horizontal : NametableMirroring.Vertical;
        if (mapper == 4)
        {
            if (!nes20)
                throw new NotSupportedException("Mapper 4 requires NES 2.0 board metadata.");
            Mmc3BoardKind board = ClassifyMmc3(header, prgSize, chrSize);
            return new CartridgeHeader(prgSize, chrSize, default, mirroring, null, board, header[8] >> 4 == 4);
        }

        NromVariant variant = prgSize switch
        {
            NromCartridge.Nrom128PrgSize => NromVariant.Nrom128,
            NromCartridge.Nrom256PrgSize => NromVariant.Nrom256,
            _ => throw new NotSupportedException($"NROM requires 16 or 32 KiB of PRG-ROM. Header declares {prgSize} bytes.")
        };
        if (chrSize != NromCartridge.ChrRomSize)
            throw new NotSupportedException($"NROM requires 8 KiB of CHR-ROM. Header declares {chrSize} bytes.");

        return new CartridgeHeader(prgSize, chrSize, variant, mirroring, null);
    }

    private static Mmc1BoardKind ClassifyMmc1(ReadOnlySpan<byte> header, int prgSize, int chrSize)
    {
        int submapper = header[8] >> 4;
        bool battery = (header[6] & 2) != 0;
        if (submapper == 5 && prgSize == 32_768 && chrSize == 16_384 &&
            !battery && header[10] == 0 && header[11] == 0)
            return Mmc1BoardKind.Serom;

        bool bankedRom = submapper == 0 && prgSize is 131_072 or 262_144 &&
            chrSize is >= 8192 and <= 131_072 && (chrSize & (chrSize - 1)) == 0 && header[11] == 0;
        if (bankedRom && !battery && header[10] == 0)
            return Mmc1BoardKind.Slrom;
        if (bankedRom && battery && header[10] == 0x70)
            return Mmc1BoardKind.Skrom;
        throw new NotSupportedException("Mapper 1 header is outside the qualified SEROM, SLROM, and SKROM configurations.");
    }

    private static Mmc3BoardKind ClassifyMmc3(ReadOnlySpan<byte> header, int prgSize, int chrSize)
    {
        if ((header[8] >> 4) is not (0 or 4) || prgSize is not (131_072 or 262_144 or 524_288))
            throw new NotSupportedException("Unsupported MMC3 submapper or PRG-ROM geometry.");
        bool battery = (header[6] & 2) != 0;
        if (chrSize == 0 && header[11] == 0x07 && !battery && header[10] == 0)
            return Mmc3BoardKind.Tgrom;

        bool chrRom = chrSize is >= 8192 and <= 262_144 && (chrSize & (chrSize - 1)) == 0 && header[11] == 0;
        if (chrRom && !battery && header[10] == 0)
            return Mmc3BoardKind.Tlrom;
        if (chrRom && !battery && header[10] == 0x07)
            return Mmc3BoardKind.Tsrom;
        if (chrRom && battery && header[10] == 0x70)
            return Mmc3BoardKind.Tkrom;
        throw new NotSupportedException("Mapper 4 header is outside the qualified TLROM, TSROM, TKROM, and TGROM configurations.");
    }

    private static void ValidateInesExtensions(ReadOnlySpan<byte> header)
    {
        if (header[8] != 0)
            throw new NotSupportedException("The iNES header declares PRG RAM.");
        if ((header[9] & 0xFE) != 0)
            throw new InvalidDataException("The iNES timing byte contains reserved bits.");
        if ((header[9] & 1) != 0)
            throw new NotSupportedException("The iNES header declares PAL-only timing.");
    }

    private static void ValidateNes20Extensions(ReadOnlySpan<byte> header, bool nrom)
    {
        if (nrom && header[10] != 0)
            throw new NotSupportedException("NES 2.0 byte 10 declares PRG RAM or nonvolatile memory.");
        if (nrom && header[11] != 0)
            throw new NotSupportedException("NES 2.0 byte 11 declares CHR RAM or nonvolatile memory.");
        if ((header[12] & 0xFC) != 0)
            throw new InvalidDataException("NES 2.0 timing byte 12 has reserved bits set.");
        if (header[12] is not (0 or 2))
            throw new NotSupportedException($"NES 2.0 timing mode {header[12]} from byte 12 excludes NTSC.");
        if (header[13] != 0)
            throw new InvalidDataException("NES 2.0 byte 13 must be zero for a standard console.");
        if ((header[14] & 0xFC) != 0)
            throw new InvalidDataException("NES 2.0 miscellaneous ROM byte 14 has reserved bits set.");
        if (header[14] != 0)
            throw new NotSupportedException($"NES 2.0 byte 14 declares {header[14]} miscellaneous ROMs.");
        if ((header[15] & 0x80) != 0)
            throw new InvalidDataException("NES 2.0 expansion device byte 15 has its reserved high bit set.");
        if (header[15] > 1)
            throw new NotSupportedException($"NES 2.0 byte 15 declares unsupported expansion device ${header[15]:X2}.");
    }

    private static int ReadRomSize(byte lowSize, int highSize, int unitSize, string section)
    {
        if (highSize != 0x0F)
            return ((highSize << 8) | lowSize) * unitSize;

        // NES 2.0 exponent notation is in bytes. Check before shifting.
        int exponent = lowSize >> 2;
        int multiplier = (lowSize & 3) * 2 + 1;
        if (exponent >= 31 || multiplier > (int.MaxValue >> exponent))
            throw new InvalidDataException($"The NES 2.0 {section} size exceeds supported image lengths.");

        return multiplier << exponent;
    }

    private static void ReadDeclaredBytes(Stream image, Span<byte> destination, string section)
    {
        try
        {
            image.ReadExactly(destination);
        }
        catch (EndOfStreamException exception)
        {
            throw TruncatedSection(section, exception);
        }
    }

    private static InvalidDataException TruncatedSection(string section, EndOfStreamException? cause = null) =>
        new($"The cartridge image has a truncated {section}.", cause);

    private readonly record struct CartridgeHeader(
        int PrgSize, int ChrSize, NromVariant Variant, NametableMirroring Mirroring, Mmc1BoardKind? Mmc1Board,
        Mmc3BoardKind? Mmc3Board = null, bool AlternateIrq = false);
}
