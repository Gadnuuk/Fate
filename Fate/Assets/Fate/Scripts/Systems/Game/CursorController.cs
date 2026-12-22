using System.Collections.Generic;
using Fate.Systems.InputActions;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Sets the machine's single mouse cursor from the keyboard-and-mouse player's current
    /// <see cref="InputContext.CursorMode"/>. Gamepad players' contexts never affect it.
    ///
    /// Re-applied every frame by <see cref="PlayerControllerManager"/> rather than only on context
    /// changes, because Unity frees the cursor on its own (Escape in the editor's Game view,
    /// alt-tab) - this re-locks it once the window has focus again.
    ///
    /// Screens that aren't driven by an input context (e.g. the developer menu) can force the
    /// cursor free with <see cref="RequestFree"/> / <see cref="ReleaseFree"/>.
    /// </summary>
    public static class CursorController
    {
        private static readonly HashSet<object> FreeRequests = new();

        /// <summary>Keeps the cursor free while <paramref name="owner"/> holds a request, whatever the context says.</summary>
        public static void RequestFree(object owner) => FreeRequests.Add(owner);

        /// <summary>Drops <paramref name="owner"/>'s request made with <see cref="RequestFree"/>.</summary>
        public static void ReleaseFree(object owner) => FreeRequests.Remove(owner);

        /// <summary>
        /// Picks the controller that owns the mouse - the first per-player controller on the
        /// keyboard (or listening to every device) that is in play, else the global controller - and applies its
        /// effective context's cursor mode. A blocked controller (null context) counts as Free.
        /// </summary>
        public static void Apply(IReadOnlyList<PlayerController> activeControllers, PlayerController globalController)
        {
            if (!Application.isFocused)
                return;

            // A per-player controller only owns the mouse while it's actually in play: driving a
            // live pawn, or held by an override (the player menu). Otherwise - main menu, lobby,
            // or a pawn destroyed without an Unpossess - the global controller decides.
            PlayerController mouseOwner = null;
            foreach (PlayerController controller in activeControllers)
            {
                if (controller != null && UsesKeyboard(controller) && (controller.PossessedPawn != null || controller.HasContextOverride))
                {
                    mouseOwner = controller;
                    break;
                }
            }

            if (mouseOwner == null)
                mouseOwner = globalController;

            InputCursorMode mode = InputCursorMode.Free;
            if (FreeRequests.Count == 0 && mouseOwner != null && mouseOwner.EffectiveContext != null)
                mode = mouseOwner.EffectiveContext.CursorMode;

            Set(mode);
        }

        private static bool UsesKeyboard(PlayerController controller)
        {
            InputDevice? device = controller.TargetDevice;
            return !device.HasValue || device.Value == InputDevice.Keyboard;
        }

        private static void Set(InputCursorMode mode)
        {
            CursorLockMode lockState = mode switch
            {
                InputCursorMode.Locked => CursorLockMode.Locked,
                InputCursorMode.Confined => CursorLockMode.Confined,
                _ => CursorLockMode.None,
            };
            bool visible = mode != InputCursorMode.Locked;

            if (Cursor.lockState != lockState)
                Cursor.lockState = lockState;
            if (Cursor.visible != visible)
                Cursor.visible = visible;
        }

        // Static state survives entering play mode when domain reload is disabled - start clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => FreeRequests.Clear();
    }
}
