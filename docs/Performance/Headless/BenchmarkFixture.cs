using SDNES.Cartridges;

namespace SDNES.Performance;

public static class BenchmarkFixture
{
    public static byte[] MakeNromImage(bool pollController = false, bool showControllerInput = false)
    {
        var image = new byte[16 + 16_384 + 8_192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = image[5] = 1;
        byte[] program =
        [
            0x78,                         // SEI
            0xA9, 0, 0x8D, 0x00, 0x20,   // Disable NMI and rendering.
            0x8D, 0x01, 0x20,
            0x2C, 0x02, 0x20, 0x10, 0xFB, // Wait for two vblanks before writing PPU registers.
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0xA9, 0x3F, 0x8D, 0x06, 0x20, 0xA9, 0, 0x8D, 0x06, 0x20,
            0xA9, 0x0F, 0x8D, 0x07, 0x20, 0xA9, 0x21, 0x8D, 0x07, 0x20,
            0xA9, 0, 0x8D, 0x05, 0x20, 0x8D, 0x05, 0x20,
            0xA9, 1, 0x8D, 0x15, 0x40,   // Enable a continuous pulse on channel 1.
            0xA9, 0xBF, 0x8D, 0x00, 0x40, 0xA9, 0xFD, 0x8D, 0x02, 0x40,
            0xA9, 0xF8, 0x8D, 0x03, 0x40,
            0xA9, 0x1E, 0x8D, 0x01, 0x20  // Enable backgrounds and sprites.
        ];
        program.CopyTo(image, 16);
        int loop = 16 + program.Length;
        byte[] loopBody = showControllerInput
            ?
            [
                0xA9, 1, 0x8D, 0x16, 0x40,  // Latch player 1.
                0x4A, 0x8D, 0x16, 0x40,      // End the latch and begin serial reads.
                0xAD, 0x16, 0x40, 0x29, 1,   // Read A, the first serial bit.
                0x0A, 0x0A, 0x0A, 0x0A, 0x0A, // Shift A into the red emphasis bit.
                0x09, 0x1E, 0x8D, 0x01, 0x20, // Keep rendering enabled and show that bit.
                0x4C, (byte)program.Length, 0x80
            ]
            : pollController
            ?
            [
                0xA9, 1, 0x8D, 0x16, 0x40,  // Latch player 1, then switch to serial reads.
                0xA9, 0, 0x8D, 0x16, 0x40,
                0xA2, 8,
                0xAD, 0x16, 0x40, 0x4A, 0x26, 0x80, 0xCA, 0xD0, 0xF7,
                0xA5, 0x80, 0x05, 0x81, 0x85, 0x81, // Record current and ever-observed buttons.
                0x4C, (byte)program.Length, 0x80
            ]
            : [0x4C, (byte)program.Length, 0x80];
        loopBody.CopyTo(image, loop);
        image[16 + 0x3FFD] = 0x80;
        for (int row = 0; row < 8; row++)
            image[16 + 16_384 + row] = row % 2 == 0 ? (byte)0xAA : (byte)0x55;
        return image;
    }

    public static NromCartridge Cartridge(bool pollController = false) =>
        CartridgeImageLoader.Load(MakeNromImage(pollController: pollController));
}
