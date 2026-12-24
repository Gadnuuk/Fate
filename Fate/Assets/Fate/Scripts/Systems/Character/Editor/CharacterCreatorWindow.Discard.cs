using System;
using System.IO;
using Fate.Systems.Character;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// Each tab's Discard: puts just that tab's values back to the last saved state.
    /// <list type="bullet">
    /// <item>Sockets / Hands on Grips / Collider: those fields of the body profile, from the saved
    /// file. Other tabs' unsaved changes are kept.</item>
    /// <item>Weapon Preview: the weapon type asset from its saved file, and the gun's prefab as it was
    /// before this editor session first changed it (its edits save as soon as a drag ends, so its
    /// "last saved state" is the one from before you started).</item>
    /// </list>
    /// Profile and weapon type discards can be undone.
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private static readonly string[] SocketFields = { "sockets" };
        private static readonly string[] HandFields = { "handGripsSet", "rightHandGrip", "leftHandGrip" };
        private static readonly string[] ColliderFields = { "colliderHeight", "colliderRadius", "crouchColliderHeight" };

        private bool CanDiscard(Section tab)
        {
            if (tab != Section.WeaponPreview)
                return _applier != null && _applier.Profile != null && EditorUtility.IsDirty(_applier.Profile);

            WeaponArchetype archetype = TunedArchetype();
            return archetype != null && (EditorUtility.IsDirty(archetype) || WeaponModelHandles.HasOriginal(archetype.Model));
        }

        private static string DiscardTooltip(Section tab) => tab == Section.WeaponPreview
            ? "Put this weapon back: the weapon type asset to its last save, and the gun's prefab to how it was before this editor session's first change."
            : "Put this tab's values back to the body profile's last save. Other tabs' unsaved changes are kept.";

        private void Discard(Section tab)
        {
            if (tab == Section.WeaponPreview)
            {
                DiscardWeapon();
                return;
            }

            CharacterBodyProfile profile = _applier != null ? _applier.Profile : null;
            if (profile == null)
                return;

            string tabName = SectionNames[(int)tab];
            if (!EditorUtility.DisplayDialog("Discard Changes", $"Put {tabName} on {profile.name} back to its last save?\n\nEvery pawn using this profile is affected. You can undo this.", "Discard", "Cancel"))
                return;

            string[] fields = tab switch
            {
                Section.Sockets => SocketFields,
                Section.HandsOnGrips => HandFields,
                _ => ColliderFields,
            };

            WithSavedCopy(profile, saved =>
            {
                var from = new SerializedObject(saved);
                _profileSo.Update();
                foreach (string field in fields)
                    _profileSo.CopyFromSerializedProperty(from.FindProperty(field));
                _profileSo.ApplyModifiedProperties();
            });

            Changed(profile);
            SceneView.RepaintAll();
        }

        private void DiscardWeapon()
        {
            WeaponArchetype archetype = TunedArchetype();
            if (archetype == null)
                return;

            WeaponModel model = archetype.Model;
            bool modelChanged = WeaponModelHandles.HasOriginal(model);
            bool archetypeChanged = EditorUtility.IsDirty(archetype);
            string what = archetypeChanged && modelChanged ? $"{archetype.DisplayName}'s handling and its gun's prefab ({model.name})"
                : modelChanged ? $"{archetype.DisplayName}'s gun prefab ({model.name})"
                : $"{archetype.DisplayName}'s handling";
            string undo = modelChanged ? "The gun prefab can't be undone (use version control)." : "You can undo this.";
            if (!EditorUtility.DisplayDialog("Discard Changes", $"Put {what} back?\n\nEvery weapon of this type is affected. {undo}", "Discard", "Cancel"))
                return;

            if (archetypeChanged)
            {
                WithSavedCopy(archetype, saved =>
                {
                    var from = new SerializedObject(saved);
                    var to = new SerializedObject(archetype);
                    SerializedProperty property = from.GetIterator();
                    for (bool enter = true; property.NextVisible(enter); enter = false)
                    {
                        if (property.propertyPath is "m_Script" or "m_Name")
                            continue;
                        to.CopyFromSerializedProperty(property);
                    }

                    to.ApplyModifiedProperties();
                });
                PushWeaponLive(archetype);
            }

            if (modelChanged && _modelHandles.RestoreOriginal(model))
            {
                // The preview guns are copies of the old prefab: rebuild them.
                _preview.Stop();
                SyncPreview();
                RefreshInHandOffsets();
            }

            _weaponSo = null;
            SceneView.RepaintAll();
        }

        /// <summary>The weapon the Weapon Preview tab is showing and tuning.</summary>
        private WeaponArchetype TunedArchetype()
        {
            if (_modelArchetype != null)
                return _modelArchetype;
            if (!Application.isPlaying)
                return weaponIndex >= 0 && weaponIndex < _preview.Weapons.Length ? _preview.Weapons[weaponIndex] : null;
            if (_weaponPinned != null)
                return _weaponPinned;
            var carrier = _pawn != null ? _pawn.GetComponentInChildren<WeaponCarrier>(true) : null;
            return carrier != null && carrier.TryGetComponent(out WeaponSwitcher switcher) && switcher.Current != null ? switcher.Current.Archetype : null;
        }

        /// <summary>
        /// Loads the saved file of <paramref name="asset"/> as a temporary second asset (a copy of
        /// the file on disk, so unsaved changes aren't in it), hands it to <paramref name="use"/>,
        /// then deletes it.
        /// </summary>
        private static void WithSavedCopy<T>(T asset, Action<T> use) where T : Object
        {
            string path = AssetDatabase.GetAssetPath(asset);
            string temp = AssetDatabase.GenerateUniqueAssetPath($"{Path.GetDirectoryName(path)!.Replace('\\', '/')}/__saved_{Path.GetFileName(path)}");
            File.Copy(path, temp);
            try
            {
                AssetDatabase.ImportAsset(temp, ImportAssetOptions.ForceSynchronousImport);
                var saved = AssetDatabase.LoadAssetAtPath<T>(temp);
                if (saved != null)
                    use(saved);
            }
            finally
            {
                AssetDatabase.DeleteAsset(temp);
            }
        }
    }
}
