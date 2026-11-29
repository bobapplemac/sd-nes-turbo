using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Input;

namespace SDNES.Desktop;

internal sealed class KeyboardBindings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly Dictionary<ControllerButtons, Key> keys;

    private KeyboardBindings(Dictionary<ControllerButtons, Key> keys) => this.keys = keys;

    public static KeyboardBindings Defaults() => new(new()
    {
        [ControllerButtons.Up] = Key.Up,
        [ControllerButtons.Down] = Key.Down,
        [ControllerButtons.Left] = Key.Left,
        [ControllerButtons.Right] = Key.Right,
        [ControllerButtons.A] = Key.Z,
        [ControllerButtons.B] = Key.X,
        [ControllerButtons.Start] = Key.Enter,
        [ControllerButtons.Select] = Key.RightShift
    });

    public KeyboardBindings Copy() => new(new(keys));
    public Key KeyFor(ControllerButtons button) => keys[button];

    public ControllerButtons ButtonFor(Key key)
    {
        foreach ((ControllerButtons button, Key boundKey) in keys)
        {
            if (boundKey == key)
                return button;
        }
        return ControllerButtons.None;
    }

    public string? Bind(ControllerButtons button, Key key)
    {
        if (key is Key.Escape or Key.F11 or Key.Tab)
            return $"{Label(key)} is reserved for window navigation and shortcuts.";
        if (!CanBind(key))
            return "Press a keyboard key to assign it.";
        ControllerButtons assigned = ButtonFor(key);
        if (assigned != ControllerButtons.None && assigned != button)
            return $"{Label(key)} is already assigned to {assigned}.";
        keys[button] = key;
        return null;
    }

    public static string Label(Key key) => key switch
    {
        Key.LeftShift => "Left Shift",
        Key.RightShift => "Right Shift",
        Key.LeftCtrl => "Left Ctrl",
        Key.RightCtrl => "Right Ctrl",
        _ => key.ToString()
    };

    public static KeyboardBindings Load(string path)
    {
        KeyboardBindings defaults = Defaults();
        if (!File.Exists(path))
            return defaults;

        var saved = JsonSerializer.Deserialize<Dictionary<ControllerButtons, Key>>(File.ReadAllText(path), JsonOptions);
        if (saved is null || saved.Count != defaults.keys.Count || defaults.keys.Keys.Any(button => !saved.ContainsKey(button))
            || saved.Values.Any(key => !CanBind(key)) || saved.Values.Distinct().Count() != saved.Count)
            throw new InvalidDataException("The file must assign eight different keys to the eight NES buttons.");
        return new KeyboardBindings(saved);
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(keys, JsonOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static bool CanBind(Key key) =>
        Enum.IsDefined(key) && key is not (Key.None or Key.System or Key.ImeProcessed or Key.Escape or Key.F11 or Key.Tab);
}
