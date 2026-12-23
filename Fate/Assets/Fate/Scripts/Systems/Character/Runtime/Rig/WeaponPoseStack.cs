using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// One step in a <see cref="WeaponPoseStack"/>: adjusts the held weapon's pose. Layers run in
    /// the stack's order, each seeing the pose the previous ones produced.
    /// </summary>
    public interface IWeaponPoseLayer
    {
        /// <param name="stack">The stack being solved (for <see cref="WeaponPoseStack.Node"/> and friends).</param>
        /// <param name="position">Node position in its parent's space. Add offsets, or replace it.</param>
        /// <param name="rotation">Node rotation in its parent's space. Multiply on the right to rotate around the weapon's grip.</param>
        void ApplyPose(WeaponPoseStack stack, float deltaTime, ref Vector3 position, ref Quaternion rotation);
    }

    /// <summary>
    /// Builds the held weapon's pose from a list of layers - aim-down-sights alignment, sway,
    /// recoil, wall collision, and whatever comes later (bob, sprint lowering, landing dip...) -
    /// and writes the result to a single transform (<see cref="Node"/>) the weapon hangs from.
    ///
    /// Replaces the FPS/TPS kit's chain of proxy objects + position/rotation constraint rigs +
    /// "return" extensions, which needed two extra components per effect. Adding feel is now one
    /// component implementing <see cref="IWeaponPoseLayer"/> dropped into <see cref="layers"/>.
    /// Driven by <see cref="CharacterRigRunner"/>.
    /// </summary>
    public class WeaponPoseStack : MonoBehaviour
    {
        [Tooltip("The transform the layers pose. The weapon's grip point hangs below it.")]
        [SerializeField] private Transform node;

        [Tooltip("Applied in order. Each must implement IWeaponPoseLayer.")]
        [SerializeField] private List<MonoBehaviour> layers = new();

        private readonly List<IWeaponPoseLayer> _layers = new();
        private Vector3 _restPosition;
        private Quaternion _restRotation = Quaternion.identity;

        public Transform Node => node;

        private void Awake()
        {
            if (node != null)
            {
                _restPosition = node.localPosition;
                _restRotation = node.localRotation;
            }

            foreach (MonoBehaviour layer in layers)
            {
                if (layer is IWeaponPoseLayer poseLayer)
                    _layers.Add(poseLayer);
                else if (layer != null)
                    Debug.LogWarning($"{nameof(WeaponPoseStack)}: {layer.GetType().Name} isn't an {nameof(IWeaponPoseLayer)} - skipped.", this);
            }
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> once the body is posed and the weapon is in the hand.</summary>
        public void Solve(float deltaTime)
        {
            if (node == null)
                return;

            Vector3 position = _restPosition;
            Quaternion rotation = _restRotation;

            foreach (IWeaponPoseLayer layer in _layers)
            {
                if (layer is Behaviour { isActiveAndEnabled: false })
                    continue;
                layer.ApplyPose(this, deltaTime, ref position, ref rotation);
            }

            node.SetLocalPositionAndRotation(position, rotation);
        }
    }
}
