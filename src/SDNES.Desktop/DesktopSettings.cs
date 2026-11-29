using System.Text.Json;

namespace SDNES.Desktop;

internal static class DesktopSettings
{
    public static string PathFor(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SD-NES", name);

    public static void WriteJson<T>(string path, T settings, JsonSerializerOptions? options = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, options));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

internal sealed record DesktopPreferences
{
    public const double MinimumWidth = 560;
    public const double MinimumHeight = 490;
    public double Volume { get; init; } = 100;
    public bool Muted { get; init; }
    public int Speed { get; init; } = 1;
    public bool IntegerScaling { get; init; }
    public double Width { get; init; } = 820;
    public double Height { get; init; } = 730;
    public bool Maximized { get; init; }

    public static DesktopPreferences Load(string path)
    {
        var defaults = new DesktopPreferences();
        if (!File.Exists(path))
            return defaults;

        DesktopPreferences saved = JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(path)) ?? defaults;
        return saved with
        {
            Volume = saved.Volume is >= 0 and <= 100 ? saved.Volume : defaults.Volume,
            Speed = saved.Speed is >= 0 and <= 3 ? saved.Speed : defaults.Speed,
            Width = double.IsFinite(saved.Width) && saved.Width >= MinimumWidth ? saved.Width : defaults.Width,
            Height = double.IsFinite(saved.Height) && saved.Height >= MinimumHeight ? saved.Height : defaults.Height
        };
    }
}
