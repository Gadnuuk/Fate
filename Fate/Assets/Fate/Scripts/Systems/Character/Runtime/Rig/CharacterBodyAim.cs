using System;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Bends the upper body toward where the character is aiming: measures the vertical and
    /// horizontal angle between the aim direction and the root bone, then turns each listed bone
    /// by its share of it. Each weight is how much of the aim that bone follows on its own (bones
    /// are set in world space, so weights don't stack down the chain) - 1 points the bone fully at
    /// the aim.
    ///
    /// In third person it can aim at what the crosshair is on (a ray from the camera) rather than
    /// parallel to the view, so the gun visibly lines up with the reticle over the shoulder.
    ///
    /// Ported from the FPS/TPS kit's BodyAim + BodyAimHandler, with: bones found from the Humanoid
    /// avatar (any humanoid character works without rewiring), angle smoothing, and crosshair aim.
    /// Driven by <see cref="CharacterRigRunner"/>.
    /// </summary>
    public class CharacterBodyAim : MonoBehaviour
    {
        [Serializable]
        public struct AimBone
        {
            public HumanoidBoneRef bone;
            [Range(0f, 1f)] public float verticalWeight;
            [Range(0f, 1f)] public float horizontalWeight;
        }

        [SerializeField] private Animator animator;

        [Tooltip("Bone the aim angles are measured against - normally the hips.")]
        [SerializeField] private HumanoidBoneRef rootBone = new(HumanBodyBones.Hips);

        [SerializeField] private AimBone[] bones =
        {
            new() { bone = new HumanoidBoneRef(HumanBodyBones.Spine), verticalWeight = 0.03f, horizontalWeight = 0.12f },
            new() { bone = new HumanoidBoneRef(HumanBodyBones.Chest), verticalWeight = 0.03f, horizontalWeight = 0.21f },
            new() { bone = new HumanoidBoneRef(HumanBodyBones.UpperChest), verticalWeight = 0.03f, horizontalWeight = 1f },
            new() { bone = new HumanoidBoneRef(HumanBodyBones.Head), verticalWeight = 1f, horizontalWeight = 1f },
        };

        [Tooltip("The view - normally the look pivot.")]
        [SerializeField] private Transform viewOrienter;

        [SerializeField] private float maxVerticalAngle = 80f;

        [Tooltip("How quickly the body catches up with the aim. 0 = instantly (the kit's behaviour).")]
        [SerializeField] private float smoothing = 25f;

        [Header("Crosshair aim (third person)")]
        [Tooltip("Aim at what the camera's centre ray hits instead of parallel to the view.")]
        [SerializeField] private bool aimAtCrosshair = true;

        [Tooltip("Only aim at the crosshair point in third person (first person already looks along the view).")]
        [SerializeField] private bool crosshairOnlyInThirdPerson = true;

        [Tooltip("Where the crosshair ray starts - the camera the player sees through.")]
        [SerializeField] private Transform crosshairRayOrigin;

        [Tooltip("Optional. What moves the ray origin (e.g. the Cinemachine brain). While it's disabled - as on other players' copies of this character - aim along the view instead.")]
        [SerializeField] private Behaviour crosshairOriginDriver;

        [SerializeField] private CharacterViewModes viewModes;
        [SerializeField] private LayerMask crosshairMask = ~0;
        [SerializeField] private float crosshairMaxDistance = 200f;

        [Tooltip("Ignore crosshair hits closer than this to the character, which would twist the body sideways.")]
        [SerializeField] private float crosshairMinDistance = 1.5f;

        private Transform _root;
        private Transform[] _bones;
        private Quaternion[] _solved;
        private float _vertical;
        private float _horizontal;
        private bool _hasAngles;

        /// <summary>The direction the upper body is aiming this frame.</summary>
        public Vector3 AimDirection { get; private set; } = Vector3.forward;

        private Transform _self;

        private void Awake()
        {
            var character = GetComponentInParent<CharacterController>();
            _self = character != null ? character.transform : transform.root;
            ResolveBones();
        }

        /// <summary>Looks the bones up again, e.g. after swapping the character model.</summary>
        public void ResolveBones()
        {
            _root = rootBone.Resolve(animator);
            _bones = new Transform[bones.Length];
            _solved = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                _bones[i] = bones[i].bone.Resolve(animator);
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/> after the Animator has posed the character.</summary>
        public void Solve(float deltaTime)
        {
            if (_root == null || viewOrienter == null)
                return;

            Quaternion aim = AimRotation();
            AimDirection = aim * Vector3.forward;

            Vector3 aimUp = aim * Vector3.up;
            Vector3 aimRight = aim * Vector3.right;

            float vertical = -Vector3.SignedAngle(aimUp, _root.up, aimRight);
            vertical = Mathf.Clamp(vertical, -maxVerticalAngle, maxVerticalAngle);
            float horizontal = Vector3.Angle(_root.right, aimRight) * (Vector3.Cross(_root.right, aimRight).y > 0f ? 1f : -1f);

            if (!_hasAngles || smoothing <= 0f)
            {
                _vertical = vertical;
                _horizontal = horizontal;
                _hasAngles = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-smoothing * deltaTime);
                _vertical = Mathf.LerpAngle(_vertical, vertical, t);
                _horizontal = Mathf.LerpAngle(_horizontal, horizontal, t);
            }

            // Work out every bone from the animated pose first, then apply - each bone's weight is
            // its own share of the aim rather than adding to its parents'.
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] != null)
                    _solved[i] = BoneRotation(_bones[i], bones[i].verticalWeight, bones[i].horizontalWeight);
            }

            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] != null)
                    _bones[i].rotation = _solved[i];
            }
        }

        private Quaternion AimRotation()
        {
            Quaternion view = viewOrienter.rotation;

            bool useCrosshair = aimAtCrosshair && crosshairRayOrigin != null &&
                                (crosshairOriginDriver == null || crosshairOriginDriver.isActiveAndEnabled) &&
                                !(crosshairOnlyInThirdPerson && viewModes != null && viewModes.IsFirstPerson);
            if (!useCrosshair)
                return view;

            var ray = new Ray(crosshairRayOrigin.position, crosshairRayOrigin.forward);
            Vector3 target = CharacterPhysics.Raycast(_self, ray, crosshairMaxDistance, crosshairMask, out RaycastHit hit)
                ? hit.point
                : ray.GetPoint(crosshairMaxDistance);

            Vector3 toTarget = target - viewOrienter.position;
            if (toTarget.magnitude < crosshairMinDistance)
                return view;

            return Quaternion.LookRotation(toTarget, Vector3.up);
        }

        private Quaternion BoneRotation(Transform bone, float verticalWeight, float horizontalWeight)
        {
            float vertical = _vertical * verticalWeight;
            float horizontal = _horizontal * horizontalWeight;

            Quaternion turned = Quaternion.AngleAxis(horizontal, _root.up) * bone.rotation;

            Vector3 rootEuler = _root.eulerAngles;
            Vector3 pitchAxis = Quaternion.Euler(rootEuler.x, rootEuler.y + horizontal, 0f) * Vector3.right;

            return Quaternion.AngleAxis(vertical, pitchAxis) * turned;
        }
    }
}
