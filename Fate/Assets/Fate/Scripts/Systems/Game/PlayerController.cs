using System;
using System.Collections.Generic;
using Fate.Systems.InputActions;
using Fate.Systems.Player;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Spawned for each player. Reads the shared <see cref="InputManager"/> and filters it
    /// through this player's active <see cref="InputContext"/>, relaying only the actions that
    /// pass that filter (as events, and as queryable button/axis state) to whichever
    /// <see cref="Pawn"/> it currently possesses.
    /// </summary>
    public class PlayerController : MonoBehaviour
    {
        [SerializeField]
        private InputManager inputManager;

        [SerializeField]
        private InputContext activeContext;

        [Tooltip("When enabled, this controller only relays/queries actions driven by targetDevice - input from every other device is ignored.")]
        [SerializeField]
        private bool filterByDevice;

        [SerializeField]
        private InputDevice targetDevice = InputDevice.Keyboard;

        public event Action<InputAction> ActionPressed;
        public event Action<InputAction> ActionReleased;

        /// <summary>Same as <see cref="ActionPressed"/>/<see cref="ActionReleased"/> but also carries which device triggered it - for controllers (like the global controller) that listen to every device and need to tell them apart.</summary>
        public event Action<InputAction, InputDevice> ActionPressedForDevice;
        public event Action<InputAction, InputDevice> ActionReleasedForDevice;

        private readonly HashSet<Pawn> _globalPawns = new();

        public Pawn PossessedPawn { get; private set; }

        /// <summary>The profile this controller belongs to, or null for the global controller (which belongs to no single player).</summary>
        public PlayerId? OwnerPlayerId { get; private set; }

        /// <summary>True for the manager's single global controller (<see cref="OwnerPlayerId"/> is null).</summary>
        public bool IsGlobalController => !OwnerPlayerId.HasValue;

        /// <summary>
        /// The context this controller would filter through on its own - set by possession (see
        /// <see cref="Possess"/>). Temporarily superseded while a context override is active (see
        /// <see cref="SetContextOverride"/>); setting it during an override takes effect once the
        /// override is cleared.
        /// </summary>
        public InputContext ActiveContext
        {
            get => activeContext;
            set => activeContext = value;
        }

        private bool _hasContextOverride;
        private InputContext _contextOverride;

        /// <summary>The context this controller uses while it isn't driving a pawn - whatever was configured on the prefab. Restored by <see cref="Unpossess"/>.</summary>
        private InputContext _unpossessedContext;

        /// <summary>True while <see cref="SetContextOverride"/> is in effect.</summary>
        public bool HasContextOverride => _hasContextOverride;

        /// <summary>The context input is actually filtered through right now: the override if one is set, otherwise <see cref="ActiveContext"/>.</summary>
        public InputContext EffectiveContext => _hasContextOverride ? _contextOverride : activeContext;

        /// <summary>
        /// Temporarily filters input through <paramref name="context"/> instead of
        /// <see cref="ActiveContext"/> - e.g. the player menu switching its owner to the menu
        /// context, or blocking every other local player while paused. Pass null to block all
        /// input. Possession keeps updating <see cref="ActiveContext"/> underneath, so clearing
        /// the override always lands on the right context.
        /// </summary>
        public void SetContextOverride(InputContext context)
        {
            _hasContextOverride = true;
            _contextOverride = context;
        }

        /// <summary>Removes the override set by <see cref="SetContextOverride"/>, returning to <see cref="ActiveContext"/>.</summary>
        public void ClearContextOverride()
        {
            _hasContextOverride = false;
            _contextOverride = null;
        }

        /// <summary>The single device this controller listens to, or null to accept input from any device.</summary>
        public InputDevice? TargetDevice
        {
            get => filterByDevice ? targetDevice : null;
            set
            {
                filterByDevice = value.HasValue;
                if (value.HasValue)
                    targetDevice = value.Value;
            }
        }

        private void Awake()
        {
            _unpossessedContext = activeContext;

            if (inputManager == null)
                inputManager = FindFirstObjectByType<InputManager>();
        }

        private void OnEnable()
        {
            if (inputManager == null)
                return;

            inputManager.ActionPressed += HandleActionPressed;
            inputManager.ActionReleased += HandleActionReleased;
        }

        private void OnDisable()
        {
            if (inputManager == null)
                return;

            inputManager.ActionPressed -= HandleActionPressed;
            inputManager.ActionReleased -= HandleActionReleased;
        }

        /// <summary>Sets which profile (or none, for the global controller) and which device this controller is bound to. Called once by <see cref="PlayerControllerManager"/> right after spawning.</summary>
        public void Initialize(PlayerId? ownerPlayerId, InputDevice? targetDevice)
        {
            OwnerPlayerId = ownerPlayerId;
            TargetDevice = targetDevice;
        }

        /// <summary>
        /// Adds <paramref name="pawn"/> to the set of pawns this controller drives alongside any others,
        /// without taking the exclusive <see cref="PossessedPawn"/> slot used by <see cref="Possess"/>.
        /// Intended for the global controller driving every <see cref="Pawn.IsGlobal"/> pawn at once.
        /// </summary>
        public void PossessGlobalPawn(Pawn pawn)
        {
            if (!_globalPawns.Add(pawn))
                return;

            pawn.Possess(this);
        }

        /// <summary>Removes <paramref name="pawn"/> from the set added via <see cref="PossessGlobalPawn"/>.</summary>
        public void UnpossessGlobalPawn(Pawn pawn)
        {
            if (!_globalPawns.Remove(pawn))
                return;

            pawn.Unpossess();
        }

        /// <summary>
        /// Takes possession of <paramref name="pawn"/>, releasing whatever this controller currently
        /// possesses first, and switches <see cref="ActiveContext"/> to the pawn's own
        /// <see cref="Pawn.InputContext"/> (or <see cref="PlayerControllerManager.DefaultGameplayContext"/>
        /// if the pawn doesn't set one) - the pawn decides which actions matter while driving it.
        /// </summary>
        public void Possess(Pawn pawn)
        {
            if (PossessedPawn == pawn)
                return;

            Unpossess();

            PossessedPawn = pawn;
            ActiveContext = pawn.InputContext != null
                ? pawn.InputContext
                : PlayerControllerManager.Instance.DefaultGameplayContext;
            pawn.Possess(this);
        }

        /// <summary>
        /// Releases the currently possessed pawn, if any, and returns <see cref="ActiveContext"/> to
        /// the controller's unpossessed context, so the pawn's context (e.g. a locked cursor)
        /// doesn't follow the player back into menus.
        /// </summary>
        public void Unpossess()
        {
            Pawn pawn = PossessedPawn;

            // ReferenceEquals, not ==: a pawn destroyed out from under us (e.g. its scene unloaded)
            // compares equal to null, but this controller still needs its context reset.
            if (ReferenceEquals(pawn, null))
                return;

            PossessedPawn = null;
            ActiveContext = _unpossessedContext;

            if (pawn != null)
                pawn.Unpossess();
        }

        /// <summary>Whether this action is currently held. Always false for actions outside the active context.</summary>
        public bool GetButton(InputAction action)
        {
            if (inputManager == null || !IsInContext(action))
                return false;

            return inputManager.GetButton(action, TargetDevice);
        }

        /// <summary>The current value of an axis action. Always 0 for actions outside the active context.</summary>
        public float GetAxis(InputAction action)
        {
            if (inputManager == null || !IsInContext(action))
                return 0f;

            return inputManager.GetAxis(action, TargetDevice);
        }

        /// <summary>Whether this action is currently held on <paramref name="device"/> specifically, bypassing this controller's own <see cref="TargetDevice"/> filter. Always false for actions outside the active context.</summary>
        public bool GetButtonForDevice(InputAction action, InputDevice device)
        {
            if (inputManager == null || !IsInContext(action))
                return false;

            return inputManager.GetButton(action, device);
        }

        /// <summary>The current value of an axis action on <paramref name="device"/> specifically, bypassing this controller's own <see cref="TargetDevice"/> filter. Always 0 for actions outside the active context.</summary>
        public float GetAxisForDevice(InputAction action, InputDevice device)
        {
            if (inputManager == null || !IsInContext(action))
                return 0f;

            return inputManager.GetAxis(action, device);
        }

        private bool IsInContext(InputAction action)
        {
            InputContext context = EffectiveContext;
            return context != null && context.Contains(action);
        }

        private bool MatchesTargetDevice(InputDevice device) => !TargetDevice.HasValue || TargetDevice.Value == device;

        private void HandleActionPressed(InputAction action, InputDevice device)
        {
            if (!IsInContext(action) || !MatchesTargetDevice(device))
                return;

            ActionPressed?.Invoke(action);
            ActionPressedForDevice?.Invoke(action, device);
        }

        private void HandleActionReleased(InputAction action, InputDevice device)
        {
            if (!IsInContext(action) || !MatchesTargetDevice(device))
                return;

            ActionReleased?.Invoke(action);
            ActionReleasedForDevice?.Invoke(action, device);
        }
    }
}
