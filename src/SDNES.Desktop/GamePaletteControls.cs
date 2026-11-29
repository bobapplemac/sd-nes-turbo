using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SDNES.Presentation;

namespace SDNES.Desktop;

internal sealed class GamePaletteControls : WrapPanel
{
    private readonly ComboBox selector = new() { MinWidth = 190 };
    private readonly Button import = new() { Content = "Import .pal…" };
    private readonly Border[] swatches = new Border[64];
    private readonly TextBlock message;
    private readonly Window window;
    private readonly string preferencePath;
    private PaletteChoice? imported;
    private bool replacingChoices;
    private bool closed;

    public NesRgbPalette SelectedPalette { get; private set; } = BuiltInNesPalettes.Default.Colors;
    public event Action? PaletteChanged;
    public bool HasKeyboardFocus => IsKeyboardFocusWithin || selector.IsDropDownOpen;

    public GamePaletteControls(Window window, TextBlock message)
    {
        this.window = window;
        this.message = message;
        preferencePath = DesktopSettings.PathFor("video-palette.json");

        ItemSpacing = 8;
        LineSpacing = 4;
        Children.Add(new TextBlock { Text = "Palette", VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(selector, "NES RGB palette");
        Children.Add(selector);
        Children.Add(import);
        Children.Add(CreatePreview());

        SetChoices(ReadPreference());
        selector.SelectionChanged += SelectPalette;
        import.Click += ImportPalette;
        window.Closed += (_, _) => closed = true;
    }

    private Control CreatePreview()
    {
        var preview = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(preview, "Palette codes $00–$3F, with no color emphasis");
        AutomationProperties.SetName(preview, "Selected palette preview, without color emphasis");
        for (int row = 0; row < 4; row++)
        {
            var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };
            for (int column = 0; column < 16; column++)
            {
                int code = row * 16 + column;
                var swatch = new Border { Width = 11, Height = 8 };
                ToolTip.SetTip(swatch, $"${code:X2}");
                swatches[code] = swatch;
                colors.Children.Add(swatch);
            }
            preview.Children.Add(colors);
        }
        return preview;
    }

    private PaletteChoice ReadPreference()
    {
        try
        {
            if (File.Exists(preferencePath))
            {
                PalettePreference? preference = JsonSerializer.Deserialize<PalettePreference>(File.ReadAllText(preferencePath));
                if (preference?.Id == "imported" && preference.FileName is { Length: > 0 } name
                    && preference.Rgb is byte[] rgb)
                {
                    imported = CreateImportedChoice(name, rgb);
                    return imported;
                }
                NesPalettePreset? preset = BuiltInNesPalettes.All.FirstOrDefault(option => option.Id == preference?.Id);
                if (preset is not null)
                    return FromPreset(preset);

                message.Text = $"Saved palette selection is unavailable. Using {BuiltInNesPalettes.Default.Name}.";
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            message.Text = $"Could not load the saved palette. {exception.Message}";
        }
        return FromPreset(BuiltInNesPalettes.Default);
    }

    private void SetChoices(PaletteChoice selected)
    {
        var choices = BuiltInNesPalettes.All.Select(FromPreset).ToList();
        if (imported is not null)
            choices.Add(imported);
        replacingChoices = true;
        selector.ItemsSource = choices;
        selector.SelectedItem = choices.Single(choice => choice.Preference.Id == selected.Preference.Id);
        replacingChoices = false;
        ShowPalette(selected.Colors);
    }

    private void SelectPalette(object? sender, SelectionChangedEventArgs args)
    {
        if (replacingChoices || selector.SelectedItem is not PaletteChoice choice)
            return;
        ShowPalette(choice.Colors);
        SavePreference(choice.Preference);
    }

    private void ShowPalette(NesRgbPalette palette)
    {
        SelectedPalette = palette;
        for (byte code = 0; code < swatches.Length; code++)
            swatches[code].Background = new SolidColorBrush(Color.FromUInt32(palette.ToOpaqueArgb(code, 0)));
        PaletteChanged?.Invoke();
    }

    private async void ImportPalette(object? sender, RoutedEventArgs args)
    {
        import.IsEnabled = false;
        try
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import an NES RGB palette",
                FileTypeFilter = [new FilePickerFileType("NES RGB palette") { Patterns = ["*.pal"] }]
            });
            if (closed || files.Count == 0)
                return;

            using IStorageFile file = files[0];
            await using Stream stream = await file.OpenReadAsync();
            await ImportPalette(stream, file.Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            if (!closed)
                message.Text = $"Could not import the palette. {exception.Message}";
        }
        finally
        {
            import.IsEnabled = true;
        }
    }

    private async Task ImportPalette(Stream stream, string fileName)
    {
        var buffer = new byte[NesRgbPalette.FullPaletteBytes + 1];
        int length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
        if (closed)
            return;

        imported = CreateImportedChoice(fileName, buffer[..length]);
        SetChoices(imported);
        SavePreference(imported.Preference);
    }

    private void SavePreference(PalettePreference preference)
    {
        try
        {
            DesktopSettings.WriteJson(preferencePath, preference);
            message.Text = "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            message.Text = $"Palette applied, but the selection could not be saved. {exception.Message}";
        }
    }

    private static PaletteChoice FromPreset(NesPalettePreset preset) =>
        new(preset.Name, preset.Colors, new PalettePreference(preset.Id, null, null));

    private static PaletteChoice CreateImportedChoice(string name, byte[] rgb)
    {
        NesRgbPalette palette = NesRgbPalette.FromPal(rgb);
        string description = rgb.Length == NesRgbPalette.FullPaletteBytes ? "512 colors" : "64 colors, derived emphasis";
        return new PaletteChoice($"{name} ({description})", palette, new PalettePreference("imported", name, rgb));
    }

    private sealed record PalettePreference(string Id, string? FileName, byte[]? Rgb);

    private sealed record PaletteChoice(string Name, NesRgbPalette Colors, PalettePreference Preference)
    {
        public override string ToString() => Name;
    }
}
