using UnityEngine;
namespace Fate.Systems.Game
{
    /// <summary>
    /// This is the link from a PlayerController to anything in game from a player character to a main menu controller
    /// </summary>
    public class Pawn : MonoBehaviour
    {
        [Tooltip("Player-facing name for this pawn, shown in UI such as the lobby's pawn picker. Leave empty to fall back to a name derived from the prefab.")]
        [SerializeField]
        private string displayName;

        [Tooltip("Whether players can pick this pawn in the lobby (see PawnCatalog). Turn off to hide a work-in-progress pawn without moving or deleting it.")]
        [SerializeField]
        private bool listedInCatalog = true;

        /// <summary>The friendly name set on this pawn, or empty if none - see <see cref="PawnCatalog.Entry.DisplayName"/> for the name with fallback.</summary>
        public string DisplayName => displayName;

        /// <summary>Whether <see cref="PawnCatalog"/> offers this pawn for selection.</summary>
        public bool ListedInCatalog => listedInCatalog;

        [SerializeField]
        private bool isGlobal = false;
        public bool IsGlobal{ get => isGlobal; set => isGlobal = value;}

        [Tooltip("Input actions that mean something while driving this pawn. A PlayerController switches to this context when it possesses the pawn; if left empty it falls back to PlayerControllerManager's default gameplay context. Ignored for global pawns - the global controller keeps its own context.")]
        [SerializeField]
        private InputContext inputContext;

        /// <summary>The context a possessing <see cref="PlayerController"/> should filter input through, or null to use the default.</summary>
        public InputContext InputContext => inputContext;

        private IPossessionHandler[] _possessionHandlers;

        /// <summary>The controller currently possessing this pawn, or null if none.</summary>
        public PlayerController Controller { get; private set; }

        public bool IsPossessed => Controller != null;

        private void Awake()
        {
            _possessionHandlers = GetComponents<IPossessionHandler>();
        }

        private void OnEnable()
        {
            if (isGlobal)
                PlayerControllerManager.Instance.GlobalController.PossessGlobalPawn(this);
        }

        private void OnDisable()
        {
            if (isGlobal)
                PlayerControllerManager.Instance.GlobalController.UnpossessGlobalPawn(this);
        }

        /// <summary>
        /// Called by a <see cref="PlayerController"/> taking possession. Notifies every sibling
        /// <see cref="IPossessionHandler"/> so components can bind to their input actions without
        /// caring which context the controller is filtering through.
        /// </summary>
        public void Possess(PlayerController controller)
        {
            if (Controller == controller)
                return;

            if (Controller != null)
                Unpossess();

            Controller = controller;
            foreach (IPossessionHandler handler in _possessionHandlers)
                handler.OnPossessed(controller);
        }

        /// <summary>Releases the current controller, notifying every sibling <see cref="IPossessionHandler"/> to unbind.</summary>
        public void Unpossess()
        {
            if (Controller == null)
                return;

            PlayerController previous = Controller;
            Controller = null;
            foreach (IPossessionHandler handler in _possessionHandlers)
                handler.OnUnpossessed(previous);
        }
    }
}
