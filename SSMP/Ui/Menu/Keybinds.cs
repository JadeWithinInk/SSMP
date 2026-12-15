using InControl;

namespace SSMP.Ui.Menu;

/// <summary>
/// Class that stores keybinds for SSMP, to allow them to be (de)serialized to the settings file.
/// </summary>
internal class Keybinds : PlayerActionSet {
    /// <summary>
    /// The gamepad button that gives up on waiting to be pulled back up and goes to the bench, so that no keyboard is
    /// needed once the game is running.
    ///
    /// Pressing down the left stick is the only button the game itself leaves alone: it binds both triggers, both
    /// bumpers, all four face buttons, pressing down the right stick, and the two buttons beside them, and anything
    /// past the fourth face button does not exist on a real gamepad.
    ///
    /// The key that paired saves shared it until 0.4.91, when saves stopped being paired. A settings file that still
    /// names that key is read past it (PlayerActionSetConverter).
    /// </summary>
    private const InputControlType CoopButton = InputControlType.LeftStickButton;

    public PlayerAction OpenCommands { get; }
    public PlayerAction CoopLeave { get; }
    public PlayerAction CoopAction { get; }
    public PlayerAction QuickSave { get; }
    public PlayerAction QuickLoad { get; }

    public Keybinds() {
        OpenCommands = CreatePlayerAction(nameof(OpenCommands));
        OpenCommands.AddDefaultBinding(Key.Slash);

        CoopLeave = CreatePlayerAction("CoopLeave");
        CoopLeave.AddDefaultBinding(Key.K);
        CoopLeave.AddDefaultBinding(new DeviceBindingSource(CoopButton));

        CoopAction = CreatePlayerAction(nameof(CoopAction));
        CoopAction.AddDefaultBinding(Key.G);
        CoopAction.AddDefaultBinding(new DeviceBindingSource(CoopButton));

        QuickSave = CreatePlayerAction("QuickSave");
        QuickSave.AddDefaultBinding(Key.F5);
        QuickLoad = CreatePlayerAction("QuickLoad");
        QuickLoad.AddDefaultBinding(Key.F9);
    }
}
