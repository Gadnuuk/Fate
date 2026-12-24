using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// One-off: re-orients the grips on every Fate weapon to the grip axis convention (see
    /// <see cref="WeaponModel"/>) without moving any hand.
    ///
    /// The grips came from the FPS/TPS kit in that kit's hand-bone axes, and the body profiles'
    /// hand offsets were captured against them. A hand's goal is <c>grip * offset</c>, so turning
    /// every grip a hand uses by the same correction C (<c>grip * C</c>) and every offset for that
    /// hand by its inverse (<c>C⁻¹ * offset</c>) leaves every hand exactly where it was, on every
    /// gun and every body. C is picked so the reference gun's grips come out square with the gun;
    /// the other guns keep their differences from it (grip rake, support-hand angle) as real data.
    ///
    /// Running it again does nothing: the reference gun is already square, so C is the identity.
    /// </summary>
    internal static class WeaponGripAxesMigration
    {
        private const string ReferenceWeapon = "Assets/Fate/Assets/Weapons/Types/N4_Rifle/N4_Rifle.prefab";
        private const string Root = "Assets/Fate";

        private static readonly string[] RightGrips = { "rightHandGrip", "rightHandguardGrip" };
        private static readonly string[] LeftGrips = { "leftHandGrip", "leftHandguardGrip" };

        [MenuItem("Fate/Tools/Migrate Grip Axes")]
        private static void Migrate()
        {
            if (Application.isPlaying)
            {
                EditorUtility.DisplayDialog("Migrate Grip Axes", "Stop Play mode first.", "OK");
                return;
            }

            if (!TryCorrections(out Quaternion right, out Quaternion left))
                return;

            if (IsIdentity(right) && IsIdentity(left))
            {
                EditorUtility.DisplayDialog("Migrate Grip Axes", $"Nothing to do: {System.IO.Path.GetFileNameWithoutExtension(ReferenceWeapon)}'s grips are already square with the gun.", "OK");
                return;
            }

            string[] prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { Root }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            string[] profiles = AssetDatabase.FindAssets("t:CharacterBodyProfile", new[] { Root }).Select(AssetDatabase.GUIDToAssetPath).ToArray();

            if (!EditorUtility.DisplayDialog("Migrate Grip Axes",
                    $"Turns the grips on every weapon prefab under {Root} to the grip axis convention, and turns every body profile's and pawn's hand offsets the opposite way, so no hand moves.\n\n" +
                    $"Reference (comes out square): {System.IO.Path.GetFileNameWithoutExtension(ReferenceWeapon)}\n" +
                    $"Right-hand correction: {right.eulerAngles}\nLeft-hand correction: {left.eulerAngles}\n\n" +
                    "This saves prefabs and assets and can't be undone (use version control).", "Migrate", "Cancel"))
                return;

            var log = new StringBuilder("Migrate Grip Axes:\n");

            // Work out every new value before writing anything, so a nested prefab picking up a
            // change from its base can't be turned twice: each write is an absolute value.
            var weaponWrites = new List<(string path, Dictionary<string, Quaternion> grips)>();
            var handWrites = new List<(string path, Dictionary<string, (Vector3, Vector3)> hands)>();
            foreach (string path in prefabs)
            {
                GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null)
                    continue;

                if (asset.TryGetComponent(out WeaponModel model))
                {
                    var grips = new Dictionary<string, Quaternion>();
                    if (CollectGrips(model, right, left, grips, path, log) && grips.Count > 0)
                        weaponWrites.Add((path, grips));
                }

                var hands = new Dictionary<string, (Vector3, Vector3)>();
                foreach (CharacterHandIK ik in asset.GetComponentsInChildren<CharacterHandIK>(true))
                {
                    Quaternion c = ik.Hand == HumanBodyBones.RightHand ? right : left;
                    hands[HierarchyPath(asset.transform, ik.transform)] = Turn(c, ik.PositionOffset, ik.RotationOffset);
                }

                if (hands.Count > 0)
                    handWrites.Add((path, hands));
            }

            foreach ((string path, Dictionary<string, Quaternion> grips) in weaponWrites)
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                var so = new SerializedObject(contents.GetComponent<WeaponModel>());
                foreach ((string key, Quaternion rotation) in grips)
                {
                    if (so.FindProperty(key).objectReferenceValue is Transform t)
                        t.localRotation = rotation;
                }

                PrefabUtility.SaveAsPrefabAsset(contents, path);
                PrefabUtility.UnloadPrefabContents(contents);
                log.AppendLine($"  weapon {path}: {string.Join(", ", grips.Keys)}");
            }

            foreach ((string path, Dictionary<string, (Vector3, Vector3)> hands) in handWrites)
            {
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                foreach (CharacterHandIK ik in contents.GetComponentsInChildren<CharacterHandIK>(true))
                {
                    if (hands.TryGetValue(HierarchyPath(contents.transform, ik.transform), out (Vector3 position, Vector3 rotation) offset))
                        ik.SetGripOffset(offset.position, offset.rotation);
                }

                PrefabUtility.SaveAsPrefabAsset(contents, path);
                PrefabUtility.UnloadPrefabContents(contents);
                log.AppendLine($"  pawn hand IK {path}");
            }

            foreach (string path in profiles)
            {
                var profile = AssetDatabase.LoadAssetAtPath<CharacterBodyProfile>(path);
                if (profile == null || !profile.HandGripsSet)
                    continue;

                profile.RightHandGrip = Turn(right, profile.RightHandGrip);
                profile.LeftHandGrip = Turn(left, profile.LeftHandGrip);
                EditorUtility.SetDirty(profile);
                profile.NotifyChanged();
                log.AppendLine($"  body profile {path}");
            }

            AssetDatabase.SaveAssets();
            Debug.Log(log.ToString());
        }

        /// <summary>The corrections that make the reference gun's right and left grips square with the gun.</summary>
        private static bool TryCorrections(out Quaternion right, out Quaternion left)
        {
            right = left = Quaternion.identity;
            GameObject reference = AssetDatabase.LoadAssetAtPath<GameObject>(ReferenceWeapon);
            WeaponModel model = reference != null ? reference.GetComponent<WeaponModel>() : null;
            Transform rightGrip = model != null ? model.GetGrip(WeaponGrip.RightHand) : null;
            Transform leftGrip = model != null ? model.GetGrip(WeaponGrip.LeftHand) : null;
            if (rightGrip == null || leftGrip == null)
            {
                EditorUtility.DisplayDialog("Migrate Grip Axes", $"The reference weapon {ReferenceWeapon} needs a WeaponModel with right and left grips.", "OK");
                return false;
            }

            Quaternion gun = model.transform.rotation;
            right = Quaternion.Inverse(Quaternion.Inverse(gun) * rightGrip.rotation);
            left = Quaternion.Inverse(Quaternion.Inverse(gun) * leftGrip.rotation);
            return true;
        }

        /// <summary>Each grip's new local rotation (old * C). Skips a weapon where one transform serves both hands.</summary>
        private static bool CollectGrips(WeaponModel model, Quaternion right, Quaternion left, Dictionary<string, Quaternion> grips, string path, StringBuilder log)
        {
            var so = new SerializedObject(model);
            var byTransform = new Dictionary<Transform, bool>(); // transform -> is right hand
            foreach ((string[] keys, bool isRight) in new[] { (RightGrips, true), (LeftGrips, false) })
            {
                foreach (string key in keys)
                {
                    if (so.FindProperty(key).objectReferenceValue is not Transform t)
                        continue;
                    if (byTransform.TryGetValue(t, out bool seenRight) && seenRight != isRight)
                    {
                        log.AppendLine($"  ! skipped {path}: {t.name} is a grip for both hands");
                        grips.Clear();
                        return false;
                    }

                    byTransform[t] = isRight;
                    grips[key] = t.localRotation * (isRight ? right : left);
                }
            }

            return true;
        }

        private static CharacterBodyProfile.HandGrip Turn(Quaternion c, CharacterBodyProfile.HandGrip grip)
        {
            (Vector3 position, Vector3 rotation) = Turn(c, grip.position, grip.rotation);
            return new CharacterBodyProfile.HandGrip { position = position, rotation = rotation };
        }

        /// <summary>An offset in the old grip space, re-expressed in the turned grip's space (C⁻¹ * offset).</summary>
        private static (Vector3, Vector3) Turn(Quaternion c, Vector3 position, Vector3 rotation)
        {
            Quaternion inverse = Quaternion.Inverse(c);
            return (inverse * position, (inverse * Quaternion.Euler(rotation)).eulerAngles);
        }

        private static bool IsIdentity(Quaternion q) => Quaternion.Angle(q, Quaternion.identity) < 0.01f;

        private static string HierarchyPath(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (Transform p = t; p != null && p != root; p = p.parent)
                parts.Add($"{p.name}#{p.GetSiblingIndex()}");
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
