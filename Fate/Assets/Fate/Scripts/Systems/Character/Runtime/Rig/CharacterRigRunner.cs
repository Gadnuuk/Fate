using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Runs the character's procedural rig every frame, after the Animator has posed the
    /// skeleton, in a fixed order:
    /// <list type="number">
    /// <item>lean and body aim bend the upper body,</item>
    /// <item>camera anchors follow the head,</item>
    /// <item>weapons are placed in hand / holster,</item>
    /// <item>the held weapon's pose stack runs (ADS, sway, recoil, wall collision),</item>
    /// <item>weapons are placed again on the posed hand,</item>
    /// <item>hand target drivers move IK targets that depend on the weapon (e.g. reload),</item>
    /// <item>hand IK puts the hands on the weapon.</item>
    /// </list>
    /// Weapons are placed twice on purpose: ADS alignment needs to know where the sight is
    /// relative to the hand this frame, and then the weapon has to follow the newly posed hand.
    ///
    /// Replaces the FPS/TPS kit's RigExecutor + RigLists + LocalRig extension framework, whose
    /// order lived in Inspector lists.
    /// </summary>
    [DefaultExecutionOrder(-50)] // LateUpdate before the Cinemachine brain reads the camera anchors
    public class CharacterRigRunner : MonoBehaviour
    {
        [SerializeField] private CharacterLean lean;
        [SerializeField] private CharacterBodyAim bodyAim;
        [SerializeField] private CharacterCameraAnchor cameraAnchor;
        [SerializeField] private WeaponPoseStack weaponPose;
        [SerializeField] private CharacterHandIK[] hands = new CharacterHandIK[0];

        [Tooltip("Places carried items (in hand and on the body) - must implement ICharacterHeldItems. Run before and after the weapon pose.")]
        [SerializeField] private MonoBehaviour heldItems;

        [Tooltip("Optional. Hides the head from the first-person camera (restored before the rig runs, hidden after).")]
        [SerializeField] private CharacterFirstPersonHead firstPersonHead;

        [Tooltip("Move hand IK targets after the weapon is placed, before hand IK - each must implement ICharacterHandTargets.")]
        [SerializeField] private MonoBehaviour[] handTargetDrivers = new MonoBehaviour[0];

        private ICharacterHeldItems _heldItems;

        private bool _started;

        // Skip the first frame for an object spawned mid-frame (e.g. over the network), whose
        // components may not have run Start yet.
        private void Start() => _started = true;

        private void Awake()
        {
            _heldItems = heldItems as ICharacterHeldItems;
            if (heldItems != null && _heldItems == null)
                Debug.LogWarning($"{nameof(CharacterRigRunner)}: {heldItems.GetType().Name} isn't an {nameof(ICharacterHeldItems)}.", this);
        }

        private void LateUpdate()
        {
            if (!_started)
                return;

            float dt = Time.deltaTime;

            if (firstPersonHead != null) firstPersonHead.Restore();

            if (lean != null) lean.Solve(dt);
            if (bodyAim != null) bodyAim.Solve(dt);
            if (cameraAnchor != null) cameraAnchor.Solve(dt);

            PlaceWeapons();
            if (weaponPose != null) weaponPose.Solve(dt);
            PlaceWeapons();

            foreach (MonoBehaviour driver in handTargetDrivers)
            {
                if (driver is ICharacterHandTargets targets && driver.isActiveAndEnabled)
                    targets.UpdateHandTargets(dt);
            }

            foreach (CharacterHandIK hand in hands)
            {
                if (hand != null)
                    hand.Solve();
            }

            if (firstPersonHead != null) firstPersonHead.HideIfFirstPerson();
        }

        private void PlaceWeapons()
        {
            _heldItems?.PlaceHeldItems();
        }
    }
}
