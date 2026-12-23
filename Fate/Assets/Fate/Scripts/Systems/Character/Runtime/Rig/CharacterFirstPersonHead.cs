using Cinemachine;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Hides the character's own head from its first-person camera by shrinking the head bone to
    /// nothing after the rig has run, while that camera is live. For characters whose head isn't a
    /// separate mesh (e.g. Synty), where the head would otherwise fill the view.
    ///
    /// Only this character's live first-person camera triggers it, so other players' copies - and
    /// this one in third person - keep their heads. The head's position doesn't change (camera
    /// anchors under it stay put), and it's restored before the rig runs each frame, so nothing
    /// else ever sees the shrunken bone. Its shadow loses the head too.
    /// Driven by <see cref="CharacterRigRunner"/>.
    /// </summary>
    public class CharacterFirstPersonHead : MonoBehaviour
    {
        [SerializeField] private Animator animator;

        [Tooltip("The character's first-person camera. The head hides while it's live.")]
        [SerializeField] private CinemachineVirtualCamera firstPersonCamera;

        [Tooltip("Head bone scale while hidden. 0 removes it; a little above 0 avoids a degenerate bone if a shader minds.")]
        [SerializeField] private float hiddenScale = 0.0001f;

        private Transform _head;
        private Vector3 _restScale;
        private bool _hidden;

        private void Awake() => ResolveBones();

        private void OnDisable() => Restore();

        /// <summary>Finds the head bone again, e.g. after swapping the character model.</summary>
        public void ResolveBones()
        {
            Restore();
            _head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (_head != null)
                _restScale = _head.localScale;
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> before the rig runs.</summary>
        public void Restore()
        {
            if (!_hidden || _head == null)
                return;
            _head.localScale = _restScale;
            _hidden = false;
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> after the rig has run.</summary>
        public void HideIfFirstPerson()
        {
            if (_head == null || firstPersonCamera == null || !isActiveAndEnabled)
                return;
            if (!CinemachineCore.Instance.IsLive(firstPersonCamera))
                return;

            _head.localScale = _restScale * hiddenScale;
            _hidden = true;
        }
    }
}
