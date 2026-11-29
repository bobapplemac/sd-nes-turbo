using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace SDNES.Desktop;

internal sealed class KeyboardBindingsWindow : Window
{
    private readonly Dictionary<ControllerButtons, Button> buttons = [];
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
    private KeyboardBindings bindings;
    private ControllerButtons capture;

    public KeyboardBindingsWindow(KeyboardBindings current)
    {
        Title = "Player 1 keyboard";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        bindings = current.Copy();

        var choices = new UniformGrid { Columns = 2, ColumnSpacing = 8, RowSpacing = 8 };
        foreach (ControllerButtons button in new[]
            { ControllerButtons.Up, ControllerButtons.Down, ControllerButtons.Left, ControllerButtons.Right,
                ControllerButtons.A, ControllerButtons.B, ControllerButtons.Start, ControllerButtons.Select })
        {
            var choice = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(choice, $"Bind {button}");
            choice.Click += (_, _) =>
            {
                capture = button;
                message.Text = $"Press a key for {button}. Esc cancels.";
            };
            buttons.Add(button, choice);
            choices.Children.Add(choice);
        }

        var reset = new Button { Content = "Restore defaults" };
        reset.Click += (_, _) =>
        {
            bindings = KeyboardBindings.Defaults();
            capture = ControllerButtons.None;
            ShowBindings();
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close();
        var save = new Button { Content = "Save", IsDefault = true };
        save.Click += (_, _) => Close(bindings);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                choices,
                message,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { reset, cancel, save } }
            }
        };
        AddHandler(KeyDownEvent, CaptureKey, RoutingStrategies.Tunnel);
        ShowBindings();
    }

    private void CaptureKey(object? sender, KeyEventArgs args)
    {
        if (capture == ControllerButtons.None)
            return;
        args.Handled = true;
        if (args.Key == Key.Escape)
        {
            capture = ControllerButtons.None;
            ShowBindings();
            return;
        }
        if (bindings.Bind(capture, args.Key) is string error)
        {
            message.Text = error;
            return;
        }
        capture = ControllerButtons.None;
        ShowBindings();
    }

    private void ShowBindings()
    {
        foreach ((ControllerButtons button, Button choice) in buttons)
            choice.Content = $"{button} · {KeyboardBindings.Label(bindings.KeyFor(button))}";
        message.Text = "Select an NES button to change its key.";
    }
}
