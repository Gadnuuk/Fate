using System;
using System.Collections.Generic;
using Fate.Systems.Character;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>A weapon a character is carrying, and where it physically is right now.</summary>
    public sealed class CarriedWeapon
    {
        public WeaponInstance Instance { get; }
        public WeaponModel Model { get; }

        /// <summary>Where it's shown while not in hand (possibly shared with another weapon when all its mounts are taken), or null if this character has none of its mounts (then it's hidden).</summary>
        public WeaponMount Mount { get; internal set; }

        /// <summary>0 = on its mount, 1 = in hand. Driven by the switch animations.</summary>
        public float InHand { get; internal set; }

        /// <summary>0 = in the right hand, 1 = in the left (mid-draw from some mounts).</summary>
        public float HeldInLeftHand { get; internal set; }

        public WeaponStats Stats => Instance.Stats;
        public WeaponArchetype Archetype => Instance.Archetype;

        internal CarriedWeapon(WeaponInstance instance, WeaponModel model)
        {
            Instance = instance;
            Model = model;
        }
    }

    /// <summary>
    /// The weapons a character is carrying: spawns their models, puts each on a free mount of its
    /// class (sharing one if all are taken), and places every model each frame between its mount
    /// and the hand. Purely mechanical - it never decides what a character is *allowed* to carry;
    /// that's the game design layer, which calls <see cref="Add"/> / <see cref="Remove"/>.
    /// Which weapon is in hand is <see cref="WeaponSwitcher"/>'s job.
    ///
    /// Replaces the FPS/TPS kit's WeaponController slot list and WeaponSlotRigs (4 fixed slots).
    /// </summary>
    public class WeaponCarrier : MonoBehaviour, ICharacterHeldItems
    {
        [SerializeField] private CharacterWeaponMounts mounts;

        [Tooltip("Parent for spawned weapon models. Keep it off the skeleton - models are placed in world space every frame.")]
        [SerializeField] private Transform modelRoot;

        [Header("Placeholder until the game design layer")]
        [Tooltip("Weapons given on spawn. The game design layer (loadouts, loot) will replace this.")]
        [SerializeField] private WeaponArchetype[] startingWeapons = new WeaponArchetype[0];

        private readonly List<CarriedWeapon> _carried = new();

        public IReadOnlyList<CarriedWeapon> Carried => _carried;

        private bool _drivenExternally;
        private bool _started;
        private bool _gaveStartingWeapons;

        /// <summary>
        /// When true, the carried list comes from the network (other players' copies) - no starting
        /// weapons. If it turns false after spawning (ownership settled late), the starting weapons
        /// are given then.
        /// </summary>
        public bool DrivenExternally
        {
            get => _drivenExternally;
            set
            {
                _drivenExternally = value;
                if (!value && _started)
                    GiveStartingWeapons();
            }
        }

        /// <summary>Raised after a weapon is added or removed.</summary>
        public event Action Changed;

        private void Start()
        {
            _started = true;
            if (!DrivenExternally)
                GiveStartingWeapons();
        }

        private void GiveStartingWeapons()
        {
            if (_gaveStartingWeapons || _carried.Count > 0)
                return;

            _gaveStartingWeapons = true;
            foreach (WeaponArchetype archetype in startingWeapons)
                Add(WeaponInstance.Create(archetype));
        }

        /// <summary>Starts carrying <paramref name="instance"/>. Returns null if it has no model.</summary>
        public CarriedWeapon Add(WeaponInstance instance)
        {
            if (instance?.Archetype == null || instance.Archetype.Model == null)
            {
                Debug.LogWarning($"{nameof(WeaponCarrier)}: can't carry '{instance}' - it has no model.", this);
                return null;
            }

            WeaponModel model = Instantiate(instance.Archetype.Model, modelRoot != null ? modelRoot : transform);
            model.UseOptic(instance.Archetype.Optic);
            model.ApplyFinish(instance.Archetype.Finish);
            var carried = new CarriedWeapon(instance, model) { Mount = FreeMountFor(instance.Archetype.Class) };
            _carried.Add(carried);

            PlaceHeldItems();
            Changed?.Invoke();
            return carried;
        }

        /// <summary>Stops carrying a weapon and destroys its model. Mounts it freed go to weapons that had none.</summary>
        public bool Remove(CarriedWeapon carried)
        {
            if (carried == null || !_carried.Remove(carried))
                return false;

            if (carried.Model != null)
                Destroy(carried.Model.gameObject);

            foreach (CarriedWeapon other in _carried)
            {
                if (other.Mount == null)
                    other.Mount = FreeMountFor(other.Archetype.Class);
            }

            Changed?.Invoke();
            return true;
        }

        /// <summary>Removes everything.</summary>
        public void Clear()
        {
            for (int i = _carried.Count - 1; i >= 0; i--)
                Remove(_carried[i]);
        }

        private WeaponMount FreeMountFor(WeaponClass weaponClass)
        {
            if (weaponClass == null || mounts == null)
                return null;

            foreach (WeaponMount mount in weaponClass.PreferredMounts)
            {
                if (mount != null && mounts.GetPoint(mount) != null && !IsMountUsed(mount))
                    return mount;
            }

            // All taken: share the first one this character has rather than hide the weapon
            // (it hangs in the same spot as the weapon already there).
            foreach (WeaponMount mount in weaponClass.PreferredMounts)
            {
                if (mount != null && mounts.GetPoint(mount) != null)
                    return mount;
            }

            return null;
        }

        private bool IsMountUsed(WeaponMount mount)
        {
            foreach (CarriedWeapon carried in _carried)
            {
                if (carried.Mount == mount)
                    return true;
            }

            return false;
        }

        /// <summary>Called by <see cref="CharacterRigRunner"/>: puts each model between its mount and the hand.</summary>
        public void PlaceHeldItems()
        {
            if (mounts == null)
                return;

            Transform right = mounts.RightHandPoint;
            Transform left = mounts.LeftHandPoint;

            foreach (CarriedWeapon carried in _carried)
            {
                if (carried.Model == null)
                    continue;

                Vector3 handPosition = right != null ? right.position : transform.position;
                Quaternion handRotation = right != null ? right.rotation : transform.rotation;
                if (left != null && carried.HeldInLeftHand > 0f)
                {
                    handPosition = Vector3.Lerp(handPosition, left.position, carried.HeldInLeftHand);
                    // Never fully the left hand's rotation - matches the kit, whose grab clips expect it.
                    handRotation = Quaternion.Lerp(handRotation, left.rotation, Mathf.Min(carried.HeldInLeftHand, 0.99f));
                }

                Transform mountPoint = mounts.GetPoint(carried.Mount);
                bool visible = mountPoint != null || carried.InHand > 0.001f;
                if (carried.Model.gameObject.activeSelf != visible)
                    carried.Model.gameObject.SetActive(visible);
                if (!visible)
                    continue;

                if (mountPoint == null)
                {
                    carried.Model.transform.SetPositionAndRotation(handPosition, handRotation);
                    continue;
                }

                carried.Model.HolsteredPose(carried.Mount, mountPoint, out Vector3 holsterPosition, out Quaternion holsterRotation);
                carried.Model.transform.SetPositionAndRotation(
                    Vector3.Lerp(holsterPosition, handPosition, carried.InHand),
                    Quaternion.Lerp(holsterRotation, handRotation, carried.InHand));
            }
        }
    }
}
