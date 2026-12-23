using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// How a weapon kicks when fired: the camera (pitch, yaw) and the weapon model (rotation and
    /// position), each axis an animation curve over one second scaled by <see cref="force"/>.
    /// Same layout as the FPS/TPS kit's RecoilParametersModel so tuned values carry over.
    /// </summary>
    [Serializable]
    public class WeaponRecoilProfile
    {
        [Serializable]
        public struct Axis
        {
            [Tooltip("With Random Value: the roll can go either way.")]
            public bool canBeNegative;

            [Tooltip("Roll a value between 0 (or -force) and force each shot instead of always using force.")]
            public bool randomValue;

            [Tooltip("Seconds to blend from the previous shot's kick into this one's.")]
            public float smoothReturnTime;

            [Range(0f, 1f)] public float share;

            [Tooltip("Kick over one second, multiplied by the rolled value.")]
            public AnimationCurve curve;
        }

        public float force = 1f;

        [Tooltip("x = pitch, y = yaw.")]
        public Axis[] camera = new Axis[0];

        [Tooltip("x, y, z degrees.")]
        public Axis[] modelRotation = new Axis[0];

        [Tooltip("x, y, z metres.")]
        public Axis[] modelPosition = new Axis[0];
    }
}
