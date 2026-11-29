using System.Globalization;
using SDNES.Cartridges;
using SDNES.Observation;

namespace SDNES.Cli;

internal static class ScriptRunner
{
    public static int Run(TextReader script, TextWriter output, string scriptDirectory, int ppuStartupOffset = 0)
    {
        using var machine = new NesMachine(ppuStartupOffset);
        int lineNumber = 0;
        bool hardwareFaultObserved = false;
        try
        {
            while (script.ReadLine() is string scriptLine)
            {
                lineNumber++;
                string line = scriptLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                    continue;

                string[] words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                string command = words[0];
                switch (command)
                {
                    case "load":
                        using (FileStream image = File.OpenRead(ResolvePath(line, command, scriptDirectory)))
                            machine.InsertCartridge(CartridgeImageLoader.LoadSupported(image));
                        break;
                    case "power-on":
                        RequireArgumentCount(words, 0);
                        machine.PowerOn();
                        break;
                    case "power-off":
                        RequireArgumentCount(words, 0);
                        machine.PowerOff();
                        break;
                    case "eject":
                        RequireArgumentCount(words, 0);
                        machine.EjectCartridge();
                        break;
                    case "step":
                    {
                        RequireArgumentCount(words, 1);
                        MachineState state = words[1] switch
                        {
                            "cpu" => machine.StepCpuCycle(),
                            "dot" => machine.StepPpuDot(),
                            _ => machine.StepEdges(ParseInt(words[1]))
                        };
                        WriteState(output, state);
                        hardwareFaultObserved |= state.Fault is not null;
                        break;
                    }
                    case "reset":
                        RequireArgumentCount(words, 1);
                        WriteAdmission(output, machine.QueueReset(ParseEdge(words[1])));
                        break;
                    case "buttons":
                        RequireArgumentCount(words, 3);
                        WriteAdmission(output, machine.QueueControllerButtons(
                            ParseInt(words[1]), (ControllerButtons)checked((byte)ParseNumber(words[2])), ParseEdge(words[3])));
                        break;
                    case "state":
                        RequireArgumentCount(words, 0);
                        WriteState(output, machine.GetState());
                        break;
                    case "inspect":
                        RequireArgumentCount(words, 3);
                        MemoryRegion region = ParseEnum<MemoryRegion>(words[1]);
                        int offset = ParseInt(words[2]);
                        int length = ParseInt(words[3]);
                        WriteMemory(output, machine.InspectPhysicalMemory(region, offset, length));
                        break;
                    default:
                        throw new FormatException($"Unknown command '{command}'.");
                }
            }
            return hardwareFaultObserved ? 1 : 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or NotSupportedException or FormatException or OverflowException)
        {
            throw new ScriptLineException(lineNumber, exception);
        }
    }

    private static void WriteState(TextWriter output, MachineState state)
    {
        output.WriteLine(FormattableString.Invariant(
            $"edge={state.Edge} state={state.PowerState} reset={state.ResetAsserted} cpu_phase={state.CpuCyclePhase} raster={state.Scanline}:{state.Dot}"));
        if (state.Fault is { } fault)
        {
            HardwareFaultSample sample = fault.Sample;
            output.WriteLine(FormattableString.Invariant(
                $"fault edge={fault.AttemptedEdge} last_completed={fault.LastCompletedEdge} access={fault.Access} address=0x{fault.Address:X} signal={sample.SignalId} value=0x{sample.Value:X2} driven=0x{sample.DrivenMask:X2} known=0x{sample.KnownMask:X2} conflict=0x{sample.ConflictMask:X2} undefined=0x{sample.UndefinedMask:X2}"));
        }
    }

    private static void WriteMemory(TextWriter output, PhysicalMemoryRead memory)
    {
        output.WriteLine(FormattableString.Invariant(
            $"edge={memory.Edge} region={memory.Region} offset=0x{memory.Offset:X} bytes={Convert.ToHexString(memory.Bytes.ToArray())}"));
    }

    private static void WriteAdmission(TextWriter output, ScheduledInput input) =>
        output.WriteLine(FormattableString.Invariant(
            $"input={input.Kind} edge={input.TargetEdge} order={input.AdmissionOrder}"));

    private static ulong? ParseEdge(string value) => value == "next" ? null : ParseNumber(value);

    private static int ParseInt(string value) => checked((int)ParseNumber(value));

    private static ulong ParseNumber(string value) => value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? ulong.Parse(value.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
        : ulong.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    private static T ParseEnum<T>(string value) where T : struct, Enum
    {
        if (!Enum.TryParse(value, ignoreCase: true, out T result) || !Enum.IsDefined(result))
            throw new FormatException($"Unknown {typeof(T).Name} '{value}'.");
        return result;
    }

    private static string ResolvePath(string line, string command, string scriptDirectory)
    {
        string path = line[command.Length..].Trim();
        if (path.Length == 0)
            throw new FormatException($"The '{command}' command requires a path.");
        return Path.GetFullPath(path, scriptDirectory);
    }

    private static void RequireArgumentCount(string[] words, int argumentCount)
    {
        if (words.Length != argumentCount + 1)
            throw new FormatException($"Command '{words[0]}' expects {argumentCount} arguments.");
    }
}

internal sealed class ScriptLineException(int lineNumber, Exception cause)
    : Exception($"Line {lineNumber}: {cause.Message}", cause);
