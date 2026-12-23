using System;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// A bone picked by its Humanoid role (so it resolves on any humanoid character - swap the
    /// model and it still finds the right bone) with an optional explicit transform for bones the
    /// avatar doesn't map.
    /// </summary>
    [Serializable]
    public struct HumanoidBoneRef
    {
        [Tooltip("The Humanoid bone to use. Ignored when Override is set.")]
        public HumanBodyBones bone;

        [Tooltip("Optional explicit transform, for bones the avatar doesn't map.")]
        public Transform overrideTransform;

        public HumanoidBoneRef(HumanBodyBones bone)
        {
            this.bone = bone;
            overrideTransform = null;
        }

        /// <summary>The transform this refers to on <paramref name="animator"/>'s avatar, or null if it has none.</summary>
        public Transform Resolve(Animator animator)
        {
            if (overrideTransform != null)
                return overrideTransform;
            if (animator == null || !animator.isHuman || bone == HumanBodyBones.LastBone)
                return null;
            return animator.GetBoneTransform(bone);
        }
    }
}
