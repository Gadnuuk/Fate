using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Framing the Scene view on what you're tuning: F in the Scene view frames the active handle
    /// (instead of the selection, usually the prefab root), and each tab's Focus button frames its
    /// active handle or, with none, the tab's own thing (all sockets, both hands, the collider, the gun).
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private const float PointFrameSize = 0.25f;

        /// <summary>
        /// F with a handle active (and its tab shown): frame the handle, not the selection. Called
        /// from the Scene view, and from this window - after picking a handle from a dropdown or
        /// button here, this window has keyboard focus, so F arrives here instead.
        /// </summary>
        private void HandleFocusKey(SceneView view)
        {
            if (view == null)
                return;
            Event e = Event.current;
            if (e.type != EventType.KeyDown || e.keyCode != KeyCode.F || e.modifiers != EventModifiers.None)
                return;
            if (GUIUtility.hotControl != 0 || EditorGUIUtility.editingTextField)
                return;
            if (!TryActiveHandle(out Section owner, out Bounds bounds) || !IsShown(owner))
                return;

            view.Frame(bounds, false);
            e.Use();
        }

        /// <summary>The tab's Focus button: its active handle, else the tab's default framing.</summary>
        private void FocusTab(Section tab)
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
                return;

            if ((TryActiveHandle(out Section owner, out Bounds bounds) && owner == tab) || TryTabBounds(tab, out bounds))
            {
                view.Frame(bounds, false);
                view.Focus();
            }
        }

        private bool IsShown(Section tab) => tab switch
        {
            Section.Sockets => showSockets,
            Section.HandsOnGrips => showHands,
            Section.Collider => showCollider,
            _ => showWeapon,
        };

        /// <summary>Where the active handle is (and which tab owns it), or false with none.</summary>
        private bool TryActiveHandle(out Section owner, out Bounds bounds)
        {
            owner = Section.Sockets;
            bounds = default;
            if (_pawn == null || _applier == null || _applier.Profile == null)
                return false;

            CharacterBodyProfile profile = _applier.Profile;
            if (_modelHandles.Selected != null)
            {
                owner = Section.WeaponPreview;
                WeaponModel shown = ShownWeapon(out _, out _);
                Transform point = shown != null ? WeaponModelHandles.Resolve(shown, _modelHandles.Selected, _modelHandles.Optic) : null;
                return point != null && Around(point.position, out bounds);
            }

            switch (_handle)
            {
                case ColliderHandle:
                    owner = Section.Collider;
                    return TryTabBounds(Section.Collider, out bounds);
                case RightHandHandle:
                case LeftHandHandle:
                    owner = Section.HandsOnGrips;
                    return TryHandGoal(_handle == RightHandHandle, out Vector3 goal) && Around(goal, out bounds);
                case InHandHandle:
                case AdsHandle:
                case HolsterHandle:
                {
                    owner = Section.WeaponPreview;
                    WeaponModel shown = ShownWeapon(out _, out _);
                    return shown != null && Around(shown.transform.position, out bounds);
                }
                default:
                {
                    if (_handle < 0 || _handle >= profile.Sockets.Count)
                        return false;
                    owner = Section.Sockets;
                    Transform t = _applier.Find(profile.Sockets[_handle].name);
                    return t != null && Around(SocketPosition(t), out bounds);
                }
            }
        }

        /// <summary>A tab's framing with no handle active.</summary>
        private bool TryTabBounds(Section tab, out Bounds bounds)
        {
            bounds = default;
            CharacterBodyProfile profile = _applier != null ? _applier.Profile : null;
            if (_pawn == null || profile == null)
                return false;

            bool any = false;
            switch (tab)
            {
                case Section.Sockets:
                    foreach (CharacterBodyProfile.Socket socket in profile.Sockets)
                    {
                        Transform t = _applier.Find(socket.name);
                        if (t != null)
                            Add(ref bounds, ref any, SocketPosition(t));
                    }
                    break;

                case Section.HandsOnGrips:
                    foreach (bool right in new[] { true, false })
                    {
                        if (TryHandGoal(right, out Vector3 goal))
                            Add(ref bounds, ref any, goal);
                    }
                    break;

                case Section.Collider:
                    if (ColliderFrame(out Vector3 bottom, out Vector3 up, out _))
                    {
                        float height = profile.ColliderHeight;
                        bounds = new Bounds(bottom + up * height * 0.5f, new Vector3(profile.ColliderRadius * 2f, height, profile.ColliderRadius * 2f));
                        return true;
                    }
                    return false;

                case Section.WeaponPreview:
                {
                    WeaponModel shown = ShownWeapon(out _, out _);
                    if (shown == null)
                        return false;
                    foreach (Renderer r in shown.GetComponentsInChildren<Renderer>())
                    {
                        if (!any) bounds = r.bounds; else bounds.Encapsulate(r.bounds);
                        any = true;
                    }
                    if (!any)
                        return Around(shown.transform.position, out bounds);
                    return true;
                }
            }

            if (any)
                bounds.Expand(PointFrameSize);
            return any;
        }

        /// <summary>The gun being tuned on this character: the live one in Play mode, the preview gun otherwise.</summary>
        private WeaponModel ShownWeapon(out WeaponMount mount, out bool inHand)
        {
            mount = null;
            inHand = false;
            var carrier = _pawn != null ? _pawn.GetComponentInChildren<WeaponCarrier>(true) : null;
            if (carrier == null)
                return null;

            WeaponArchetype archetype = _modelArchetype;
            if (archetype == null && !Application.isPlaying && weaponIndex >= 0 && weaponIndex < _preview.Weapons.Length)
                archetype = _preview.Weapons[weaponIndex];
            if (archetype == null && Application.isPlaying && carrier.TryGetComponent(out WeaponSwitcher live) && live.Current != null)
                archetype = live.Current.Archetype;
            if (archetype == null)
                return null;

            carrier.TryGetComponent(out WeaponSwitcher switcher);
            return ShownModel(archetype, carrier, switcher, out mount, out inHand);
        }

        private bool TryHandGoal(bool right, out Vector3 goal)
        {
            goal = default;
            CharacterHandIK ik = _applier.HandIK(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Transform grip = ik != null ? CurrentGrip(ik, right) : null;
            if (grip == null)
                return false;
            ik.GoalFor(grip, out goal, out _);
            return true;
        }

        private static bool Around(Vector3 position, out Bounds bounds)
        {
            bounds = new Bounds(position, Vector3.one * PointFrameSize);
            return true;
        }

        private static void Add(ref Bounds bounds, ref bool any, Vector3 point)
        {
            if (any) bounds.Encapsulate(point); else bounds = new Bounds(point, Vector3.zero);
            any = true;
        }
    }
}
