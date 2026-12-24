using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Hands on Grips are per body and fit every gun; a single gun is fitted by moving its own grip
    /// sockets. When the body's hand offsets were changed to fit one gun, this moves that change
    /// onto the held gun's grips instead (the hands stay exactly where they are on that gun) and
    /// puts the body's offsets back, so the other guns are as they were.
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private void DrawMoveHandsToGun(CharacterBodyProfile profile)
        {
            if (!TryHeldGun(out WeaponModel held, out WeaponArchetype archetype) || archetype.Model == null)
                return;
            if (!Application.isPlaying && !EditorUtility.IsDirty(profile))
                return;
            if (!TryBaselineHands(profile, out CharacterBodyProfile.HandGrip right, out CharacterBodyProfile.HandGrip left, out string since))
                return;

            bool rightChanged = !Same(profile.RightHandGrip, right), leftChanged = !Same(profile.LeftHandGrip, left);
            if (!rightChanged && !leftChanged)
                return;

            EditorGUILayout.HelpBox($"The hand offsets changed since {since}. That moves the hands on every gun this body holds. If it was to fit {archetype.DisplayName} only, move the change onto its grips instead.", MessageType.Warning);
            if (GUILayout.Button(new GUIContent($"Move The Change Onto {archetype.Model.name}'s Grips",
                    "The hands stay exactly where they are on this gun; its grip sockets move to match, and this body's hand offsets go back - so the other guns are as they were.")))
            {
                MoveHandsToGun(profile, held, archetype, rightChanged ? right : (CharacterBodyProfile.HandGrip?)null, leftChanged ? left : null, since);
                GUIUtility.ExitGUI();
            }
        }

        private void MoveHandsToGun(CharacterBodyProfile profile, WeaponModel held, WeaponArchetype archetype,
            CharacterBodyProfile.HandGrip? rightBefore, CharacterBodyProfile.HandGrip? leftBefore, string since)
        {
            if (!EditorUtility.DisplayDialog("Move Hand Change To Gun",
                    $"Move {archetype.Model.name}'s grip sockets so the hands stay where they are on it, and put {profile.name}'s hand offsets back to {since}?\n\nThe gun prefab is saved right away (Discard on the Weapon Preview tab puts it back).", "Move", "Cancel"))
                return;

            List<WeaponModel> targets = ModelTargets(archetype.Model);
            Undo.RecordObject(profile, "Move hand change to gun");
            if (rightBefore is { } r && MoveGrip(held, targets, WeaponGrip.RightHand, "rightHandGrip", profile.RightHandGrip, r))
                profile.RightHandGrip = r;
            if (leftBefore is { } l && MoveGrip(held, targets, WeaponGrip.LeftHand, "leftHandGrip", profile.LeftHandGrip, l))
                profile.LeftHandGrip = l;

            _modelHandles.FlushSaves();
            EditorUtility.SetDirty(profile);
            Changed(profile);
            _profileSo?.Update();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Moves the grip so that, with the offset <paramref name="before"/>, the hand lands where
        /// <paramref name="now"/> puts it today: goal = grip * now = grip' * before.
        /// </summary>
        private bool MoveGrip(WeaponModel held, List<WeaponModel> targets, WeaponGrip which, string key, CharacterBodyProfile.HandGrip now, CharacterBodyProfile.HandGrip before)
        {
            Transform grip = held.GetGrip(which);
            if (grip == null)
                return false;

            Vector3 goal = grip.position + grip.rotation * now.position;
            Quaternion gripRotation = grip.rotation * Quaternion.Euler(now.rotation) * Quaternion.Inverse(Quaternion.Euler(before.rotation));
            Vector3 gripPosition = goal - gripRotation * before.position;

            Transform parent = grip.parent;
            Vector3 localPosition = parent != null ? parent.InverseTransformPoint(gripPosition) : gripPosition;
            Quaternion localRotation = parent != null ? Quaternion.Inverse(parent.rotation) * gripRotation : gripRotation;
            _modelHandles.WritePoint(targets, key, localPosition, localRotation);
            return true;
        }

        /// <summary>The gun in the pawn's hand: the live one in Play mode, the preview gun otherwise.</summary>
        private bool TryHeldGun(out WeaponModel held, out WeaponArchetype archetype)
        {
            held = null;
            archetype = null;
            if (Application.isPlaying)
            {
                var carrier = _pawn != null ? _pawn.GetComponentInChildren<WeaponCarrier>(true) : null;
                if (carrier == null || !carrier.TryGetComponent(out WeaponSwitcher switcher) || switcher.Current == null)
                    return false;
                held = switcher.Current.Model;
                archetype = switcher.Current.Archetype;
            }
            else if (_preview.Running && _preview.InHand >= 0 && _preview.InHand < _preview.Weapons.Length)
            {
                held = _preview.ModelAt(_preview.InHand);
                archetype = _preview.Weapons[_preview.InHand];
            }

            return held != null && archetype != null;
        }

        /// <summary>
        /// The hand offsets to compare against: in Play mode the snapshot from when you started
        /// tuning (or pressed Snapshot), otherwise the profile's last save.
        /// </summary>
        private static bool TryBaselineHands(CharacterBodyProfile profile, out CharacterBodyProfile.HandGrip right, out CharacterBodyProfile.HandGrip left, out string since)
        {
            right = left = default;
            since = null;
            CharacterBodyProfile.HandGrip r = default, l = default;
            bool found = false;

            if (Application.isPlaying)
            {
                if (!s_snapshots.TryGetValue(profile.GetInstanceID(), out string json))
                    return false;
                var copy = CreateInstance<CharacterBodyProfile>();
                EditorJsonUtility.FromJsonOverwrite(json, copy);
                r = copy.RightHandGrip;
                l = copy.LeftHandGrip;
                found = copy.HandGripsSet;
                DestroyImmediate(copy);
                since = "the snapshot (start of this play session, or Snapshot)";
            }
            else
            {
                found = TryReadSavedHands(profile, out r, out l);
                since = "the last save";
            }

            right = r;
            left = l;
            return found;
        }

        private static string s_savedHandsKey;
        private static (bool found, CharacterBodyProfile.HandGrip right, CharacterBodyProfile.HandGrip left) s_savedHands;

        /// <summary>
        /// The hand offsets in the profile's saved file, read from its text (this runs every
        /// repaint, so no import) and cached until the file changes.
        /// </summary>
        private static bool TryReadSavedHands(CharacterBodyProfile profile, out CharacterBodyProfile.HandGrip right, out CharacterBodyProfile.HandGrip left)
        {
            string path = AssetDatabase.GetAssetPath(profile);
            string key = string.IsNullOrEmpty(path) || !System.IO.File.Exists(path) ? null : $"{path}|{System.IO.File.GetLastWriteTimeUtc(path).Ticks}";
            if (key != null && key != s_savedHandsKey)
            {
                s_savedHandsKey = key;
                string text = System.IO.File.ReadAllText(path);
                bool set = System.Text.RegularExpressions.Regex.IsMatch(text, @"\bhandGripsSet:\s*1");
                bool read = TryReadGrip(text, "rightHandGrip", out CharacterBodyProfile.HandGrip r) & TryReadGrip(text, "leftHandGrip", out CharacterBodyProfile.HandGrip l);
                s_savedHands = (set && read, r, l);
            }

            right = s_savedHands.right;
            left = s_savedHands.left;
            return key != null && s_savedHands.found;
        }

        private static bool TryReadGrip(string text, string field, out CharacterBodyProfile.HandGrip grip)
        {
            grip = default;
            var match = System.Text.RegularExpressions.Regex.Match(text,
                @"\b" + field + @":\s*position:\s*\{x:\s*([^,]+),\s*y:\s*([^,]+),\s*z:\s*([^}]+)\}\s*rotation:\s*\{x:\s*([^,]+),\s*y:\s*([^,]+),\s*z:\s*([^}]+)\}");
            if (!match.Success)
                return false;

            float F(int i) => float.Parse(match.Groups[i].Value.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            grip.position = new Vector3(F(1), F(2), F(3));
            grip.rotation = new Vector3(F(4), F(5), F(6));
            return true;
        }

        private static bool Same(CharacterBodyProfile.HandGrip a, CharacterBodyProfile.HandGrip b) =>
            (a.position - b.position).sqrMagnitude < 1e-10f &&
            Quaternion.Angle(Quaternion.Euler(a.rotation), Quaternion.Euler(b.rotation)) < 0.01f;
    }
}
