using SDL;
using static SDL.SDL_GamepadButton;

namespace SDNES.Desktop;

internal sealed unsafe class LiveGamepadInput : IDisposable
{
    private const int DiscoveryIntervalMilliseconds = 250;
    private SDL_Gamepad* gamepad;
    private long nextDiscovery;

    public LiveGamepadInput()
    {
        // Avalonia owns the window and enforces focus when forwarding gamepad input.
        SDL3.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        if (!SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD))
            throw new InvalidOperationException(SDL3.SDL_GetError());

        // Avalonia does not drain the SDL event queue. Read button state by polling.
        SDL3.SDL_SetGamepadEventsEnabled(false);
        SDL3.SDL_SetJoystickEventsEnabled(false);
    }

    public ControllerButtons Poll()
    {
        long now = Environment.TickCount64;
        if (gamepad == null && now < nextDiscovery)
            return ControllerButtons.None;

        SDL3.SDL_UpdateGamepads();
        if (gamepad != null && !SDL3.SDL_GamepadConnected(gamepad))
        {
            CloseGamepad();
            return ControllerButtons.None;
        }

        if (gamepad == null)
        {
            nextDiscovery = now + DiscoveryIntervalMilliseconds;
            OpenFirstGamepad();
        }

        if (gamepad == null)
            return ControllerButtons.None;

        return Read(SDL_GAMEPAD_BUTTON_SOUTH, ControllerButtons.A)
            | Read(SDL_GAMEPAD_BUTTON_EAST, ControllerButtons.B)
            | Read(SDL_GAMEPAD_BUTTON_BACK, ControllerButtons.Select)
            | Read(SDL_GAMEPAD_BUTTON_START, ControllerButtons.Start)
            | Read(SDL_GAMEPAD_BUTTON_DPAD_UP, ControllerButtons.Up)
            | Read(SDL_GAMEPAD_BUTTON_DPAD_DOWN, ControllerButtons.Down)
            | Read(SDL_GAMEPAD_BUTTON_DPAD_LEFT, ControllerButtons.Left)
            | Read(SDL_GAMEPAD_BUTTON_DPAD_RIGHT, ControllerButtons.Right);
    }

    public void Dispose()
    {
        CloseGamepad();
        SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
    }

    private ControllerButtons Read(SDL_GamepadButton button, ControllerButtons nesButton) =>
        SDL3.SDL_GetGamepadButton(gamepad, button) ? nesButton : ControllerButtons.None;

    private void OpenFirstGamepad()
    {
        int count;
        SDL_JoystickID* devices = SDL3.SDL_GetGamepads(&count);
        if (devices == null)
            return;

        try
        {
            for (int index = 0; index < count && gamepad == null; index++)
                gamepad = SDL3.SDL_OpenGamepad(devices[index]);
        }
        finally
        {
            SDL3.SDL_free(devices);
        }
    }

    private void CloseGamepad()
    {
        if (gamepad == null)
            return;
        SDL3.SDL_CloseGamepad(gamepad);
        gamepad = null;
    }
}
