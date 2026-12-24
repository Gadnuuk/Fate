using System;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Moves camera anchors (what the virtual cameras follow) to points on the character's head,
    /// with adjustable stabilisation. Unstabilised, every bounce of the head in the walk and run
    /// animations shakes the first-person view; stabilised, the anchor follows a smoothed head
    /// position (smoothed relative to the character, so it never lags behind movement itself).
    ///
    /// Replaces the FPS/TPS kit's PositionConstrained rig that glued the look pivot to the head,
    /// and adds an anchor for the first-person camera, which the kit locked straight to a head bone.
    /// Driven by <see cref="CharacterRigRunner"/>, after body aim and lean.
    /// </summary>
    public class CharacterCameraAnchor : MonoBehaviour
    {
        [Serializable]
        public struct Anchor
        {
            [Tooltip("Point on the head to follow.")]
            public Transform source;

            [Tooltip("Transform moved to it - what a virtual camera follows.")]
            public Transform anchor;
        }

        [SerializeField] private Anchor[] anchors = new Anchor[0];

        [Tooltip("Head motion smoothed away: 0 = follow the head exactly (the kit), 1 = fully smoothed.")]
        [Range(0f, 1f)]
        [SerializeField] private float stabilisation = 0.6f;

        [Tooltip("How quickly the smoothed position follows the head. Lower = steadier but floatier.")]
        [SerializeField] private float followRate = 12f;

        /// <summary>The anchors (for tools such as the body profile, which positions their sources).</summary>
        public Anchor[] Anchors => anchors;

        private Transform _character;
        private Vector3[] _smoothed;
        private bool _initialised;

        private void Awake()
        {
            var controller = GetComponentInParent<CharacterController>();
            _character = controller != null ? controller.transform : transform.root;
            _smoothed = new Vector3[anchors.Length];
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> once the head is in its final pose.</summary>
        public void Solve(float deltaTime)
        {
            float t = 1f - Mathf.Exp(-followRate * deltaTime);

            for (int i = 0; i < anchors.Length; i++)
            {
                Anchor a = anchors[i];
                if (a.source == null || a.anchor == null)
                    continue;

                // Smooth in the character's space so walking/falling itself never lags.
                Vector3 head = _character.InverseTransformPoint(a.source.position);
                _smoothed[i] = _initialised ? Vector3.Lerp(_smoothed[i], head, t) : head;

                Vector3 local = Vector3.Lerp(head, _smoothed[i], stabilisation);
                a.anchor.position = _character.TransformPoint(local);
            }

            _initialised = true;
        }
    }
}
