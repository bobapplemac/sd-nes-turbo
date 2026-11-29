using SDL;

internal sealed unsafe class VirtualGamepad : IDisposable
{
    private SDL_JoystickID id;
    private SDL_Joystick* joystick;

    public VirtualGamepad()
    {
        // Expose every standard button through Right, so the virtual joystick
        // button indexes match SDL's mapped gamepad button indexes.
        const int buttons = (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT + 1;
        var description = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc),
            type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            nbuttons = buttons,
            button_mask = (1u << buttons) - 1
        };
        id = SDL3.SDL_AttachVirtualJoystick(&description);
        joystick = SDL3.SDL_OpenJoystick(id);
        if (joystick == null)
        {
            string? error = SDL3.SDL_GetError();
            Dispose();
            throw new InvalidOperationException(error);
        }
    }

    public void Press(SDL_GamepadButton button)
    {
        if (!SDL3.SDL_SetJoystickVirtualButton(joystick, (int)button, true))
            throw new InvalidOperationException(SDL3.SDL_GetError());
    }

    public void Dispose()
    {
        if (joystick != null)
        {
            SDL3.SDL_CloseJoystick(joystick);
            joystick = null;
        }
        if (!id.Equals(default(SDL_JoystickID)))
        {
            SDL3.SDL_DetachVirtualJoystick(id);
            id = default;
        }
    }
}
