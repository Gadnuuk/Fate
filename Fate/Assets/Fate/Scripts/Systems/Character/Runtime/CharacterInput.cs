using System.Collections.Generic;
using Fate.Systems.Game;
using Fate.Systems.InputActions;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Feeds a Fate character (see <see cref="ICharacterInput"/>) from the
    /// <see cref="PlayerController"/> possessing this <see cref="Pawn"/>, so it goes through the
    /// same bindings, input contexts (pause blocks it), device filtering and rebinds as every
    /// other pawn. Reads nothing while unpossessed - which is also every remote player's copy of
    /// the pawn, since only the owning client possesses it (see <see cref="PawnNetworkBridge"/>).
    ///
    /// Cursor locking is not handled here: the pawn's <see cref="Pawn.InputContext"/> sets it via
    /// <see cref="CursorController"/>.
    /// </summary>
    [RequireComponent(typeof(Pawn))]
    public class CharacterInput : MonoBehaviour, IPossessionHandler, ICharacterInput
    {
        [Header("Movement")]
        [SerializeField] private InputAction moveHorizontalAction;
        [SerializeField] private InputAction moveVerticalAction;
        [SerializeField] private InputAction sprintAction;
        [SerializeField] private InputAction crouchAction;
        [SerializeField] private InputAction jumpAction;
        [SerializeField] private InputAction leanAction;

        [Header("Look")]
        [SerializeField] private InputAction lookHorizontalAction;
        [SerializeField] private InputAction lookVerticalAction;

        [Header("Weapons")]
        [SerializeField] private InputAction fireAction;
        [SerializeField] private InputAction aimAction;
        [SerializeField] private InputAction sightCycleAction;
        [SerializeField] private InputAction weaponNextAction;

        [Tooltip("Axis (e.g. the scroll wheel) that steps through carried weapons: negative = next, positive = previous, so scrolling down goes forward.")]
        [SerializeField] private InputAction weaponCycleAction;
        [SerializeField] private InputAction reloadAction;
        [SerializeField] private InputAction grenadeAction;
        [SerializeField] private InputAction grenadeCycleAction;

        [Tooltip("Index 0 selects weapon slot 1, index 1 slot 2, and so on.")]
        [SerializeField] private InputAction[] weaponSlotActions = new InputAction[4];

        [Header("Other")]
        [SerializeField] private InputAction toggleViewAction;
        [SerializeField] private InputAction interactAction;

        private readonly Dictionary<InputAction, int> _pressedFrame = new();
        private PlayerController _controller;

        public void OnPossessed(PlayerController controller)
        {
            _controller = controller;
            _pressedFrame.Clear();
            controller.ActionPressed += HandleActionPressed;
        }

        public void OnUnpossessed(PlayerController controller)
        {
            controller.ActionPressed -= HandleActionPressed;
            if (_controller == controller)
                _controller = null;
            _pressedFrame.Clear();
        }

        private void OnDestroy()
        {
            if (_controller != null)
                _controller.ActionPressed -= HandleActionPressed;
        }

        // InputManager runs early (see its DefaultExecutionOrder), so presses land before the character components' Updates read them this frame.
        private void HandleActionPressed(InputAction action) => _pressedFrame[action] = Time.frameCount;

        private bool Pressed(InputAction action) =>
            action != null && _pressedFrame.TryGetValue(action, out int frame) && frame == Time.frameCount;

        private bool Held(InputAction action) => _controller != null && action != null && _controller.GetButton(action);

        private float Axis(InputAction action) => _controller != null && action != null ? _controller.GetAxis(action) : 0f;

        public Vector2 Move => Vector2.ClampMagnitude(new Vector2(Axis(moveHorizontalAction), Axis(moveVerticalAction)), 1f);
        public Vector2 Look => new(Axis(lookHorizontalAction), Axis(lookVerticalAction));
        public float Lean => Axis(leanAction);

        public bool SprintHeld => Held(sprintAction);
        public bool FireHeld => Held(fireAction);
        public bool FirePressed => Pressed(fireAction);
        public bool CrouchPressed => Pressed(crouchAction);
        public bool JumpPressed => Pressed(jumpAction);
        public bool AimHeld => Held(aimAction);
        public bool AimPressed => Pressed(aimAction);
        public bool SightCyclePressed => Pressed(sightCycleAction);
        public bool ViewTogglePressed => Pressed(toggleViewAction);
        public bool InteractPressed => Pressed(interactAction);
        public bool WeaponNextPressed => Pressed(weaponNextAction);
        public bool ReloadPressed => Pressed(reloadAction);
        public bool GrenadeHeld => Held(grenadeAction);
        public bool GrenadePressed => Pressed(grenadeAction);
        public bool GrenadeCyclePressed => Pressed(grenadeCycleAction);

        public int WeaponCycle
        {
            get
            {
                float value = Axis(weaponCycleAction);
                return value < 0f ? 1 : value > 0f ? -1 : 0;
            }
        }

        public int WeaponSlotPressed
        {
            get
            {
                for (int i = 0; i < weaponSlotActions.Length; i++)
                {
                    if (Pressed(weaponSlotActions[i]))
                        return i + 1;
                }

                return 0;
            }
        }
    }
}
