using SDNES.Cli;

namespace SDNES.Core.Tests.Frontend;

[TestClass]
public sealed class CliTests
{
    [TestMethod]
    [DataRow(0, 32)]
    [DataRow(2, 26)]
    [DataRow(4, 28)]
    [DataRow(6, 30)]
    public void ScriptReplaysExactEdgesAndReportsState(int ppuStartupOffset, int firstDotStepEdge)
    {
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("sdnes-cli-test-");
        try
        {
            byte[] image = new byte[16 + 16_384 + 8_192];
            "NES\u001A"u8.CopyTo(image);
            image[4] = 1;
            image[5] = 1;
            image[16] = 0x4C;
            image[18] = 0x80;
            image[16 + 0x3FFD] = 0x80;
            File.WriteAllBytes(Path.Combine(fixture.FullName, "synthetic fixture.nes"), image);
            const string commands = """
                load synthetic fixture.nes
                power-on
                buttons 1 0x81 2
                reset 48
                step cpu
                step dot
                step 64
                inspect Wram 0x10 2
                state
                """;

            string first = RunScript();
            string second = RunScript();
            Assert.AreEqual(first, second);
            StringAssert.Contains(first, "input=ControllerButtons edge=2 order=0");
            StringAssert.Contains(first, "edge=24 state=Paused");
            StringAssert.Contains(first, $"edge={firstDotStepEdge} state=Paused");
            StringAssert.Contains(first, $"edge={firstDotStepEdge + 64} region=Wram offset=0x10 bytes=0000");

            Assert.AreEqual($"edge={firstDotStepEdge + 64} state=Paused",
                first.TrimEnd().Split('\n')[^1].Split(" reset=")[0]);

            string RunScript()
            {
                using var script = new StringReader(commands);
                using var report = new StringWriter();
                Assert.AreEqual(0, ScriptRunner.Run(script, report, fixture.FullName, ppuStartupOffset));
                return report.ToString();
            }
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void InvalidCommandReportsItsOriginalLineNumber()
    {
        using var script = new StringReader("# comment\n\nstep cpu");
        var failure = Assert.ThrowsExactly<ScriptLineException>(
            () => ScriptRunner.Run(script, TextWriter.Null, Directory.GetCurrentDirectory()));
        StringAssert.Contains(failure.Message, "Line 3");
        StringAssert.Contains(failure.Message, "Paused");
    }

}
