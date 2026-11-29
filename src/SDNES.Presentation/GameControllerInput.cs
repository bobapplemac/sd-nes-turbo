namespace SDNES.Presentation;

/// <summary>Turns one game view's button transitions into complete pad states for one port.</summary>
public sealed class GameControllerInput
{
    private readonly NesMachine machine;
    private readonly int port;
    private Guid? sessionId;
    private ControllerButtons heldButtons;

    public GameControllerInput(NesMachine machine, int port)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (port is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(port));

        this.machine = machine;
        this.port = port;
        MachineState state = machine.GetState();
        if (state.PowerState != MachinePowerState.Off)
            sessionId = state.SessionId;
    }

    public ScheduledInput SetButton(ControllerButtons button, bool pressed)
    {
        int bit = (byte)button;
        if (bit == 0 || (bit & (bit - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(button), "Select one NES button.");

        ControllerButtons nextButtons = pressed ? heldButtons | button : heldButtons & ~button;
        return SetButtons(nextButtons);
    }

    public ScheduledInput ReleaseAll() => SetButtons(ControllerButtons.None);

    public ScheduledInput SetButtons(ControllerButtons buttons)
    {
        // Check the session at admission so a restart cannot carry this view's
        // held buttons into a fresh controller. An off-session adapter binds
        // when its first input is accepted.
        Guid targetSession = sessionId ?? machine.GetState().SessionId;
        ScheduledInput input = machine.QueueControllerButtons(targetSession, port, buttons);
        sessionId = targetSession;
        heldButtons = buttons;
        return input;
    }
}
