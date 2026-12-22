using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Keeps each local player's Cinemachine rig to its own virtual cameras in split-screen.
    /// A Cinemachine 2 brain picks the highest-priority live virtual camera among *all* of them,
    /// filtered only by its camera's culling mask - so two possessed pawns would steal each
    /// other's views. On possession this puts the pawn's virtual cameras on the layer
    /// "VCamSlot{n}" (n = the controller's split-screen slot) and sets the brain's camera to see
    /// that slot and no other slot.
    ///
    /// The brain camera is the pawn's own (disabled) camera - it never renders, so its culling
    /// mask only steers which virtual cameras the brain considers.
    /// </summary>
    [RequireComponent(typeof(Pawn))]
    public class PawnVirtualCameraSlot : MonoBehaviour, IPossessionHandler
    {
        private const string SlotLayerPrefix = "VCamSlot";
        private const int SlotCount = 4;

        [Tooltip("The camera the pawn's Cinemachine brain sits on.")]
        [SerializeField] private Camera brainCamera;

        [Tooltip("The GameObjects carrying the pawn's virtual cameras.")]
        [SerializeField] private GameObject[] virtualCameras = new GameObject[0];

        public void OnPossessed(PlayerController controller)
        {
            int slot = SlotFor(controller);
            int layer = LayerMask.NameToLayer(SlotLayerPrefix + slot);
            if (layer < 0)
            {
                Debug.LogError($"{nameof(PawnVirtualCameraSlot)}: layer '{SlotLayerPrefix}{slot}' is missing from the Tags and Layers settings.", this);
                return;
            }

            foreach (GameObject vcam in virtualCameras)
            {
                if (vcam != null)
                    vcam.layer = layer;
            }

            if (brainCamera != null)
                brainCamera.cullingMask = (brainCamera.cullingMask & ~AllSlotsMask()) | (1 << layer);
        }

        public void OnUnpossessed(PlayerController controller) { }

        /// <summary>The controller's index among the per-player controllers - the same order split-screen cameras use. The global controller gets slot 0.</summary>
        private static int SlotFor(PlayerController controller)
        {
            var controllers = PlayerControllerManager.Instance.ActiveControllers;
            for (int i = 0; i < controllers.Count; i++)
            {
                if (controllers[i] == controller)
                    return Mathf.Min(i, SlotCount - 1);
            }

            return 0;
        }

        private static int AllSlotsMask()
        {
            int mask = 0;
            for (int i = 0; i < SlotCount; i++)
            {
                int layer = LayerMask.NameToLayer(SlotLayerPrefix + i);
                if (layer >= 0)
                    mask |= 1 << layer;
            }

            return mask;
        }
    }
}
