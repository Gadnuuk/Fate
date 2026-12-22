namespace Fate.Systems.Game
{
    /// <summary>
    /// What the mouse cursor should do while an <see cref="InputContext"/> is in effect for the
    /// keyboard-and-mouse player. Applied by <see cref="CursorController"/>.
    /// </summary>
    public enum InputCursorMode
    {
        /// <summary>Visible and free to leave the window - menus, UI.</summary>
        Free,

        /// <summary>Hidden and held at the centre of the screen - mouse-look gameplay.</summary>
        Locked,

        /// <summary>Visible but kept inside the game window - e.g. top-down or strategy controls.</summary>
        Confined,
    }
}
