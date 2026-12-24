using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Inventory tab: the guns (<see cref="WeaponCarrier"/>) and grenades (<see cref="GrenadeThrower"/>)
    /// this pawn spawns with. Edits the open pawn prefab, so they're saved with it. A placeholder
    /// until the game design layer (loadouts, loot) takes over.
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private static readonly string[] GrenadeFields = { "startingGrenades", "maxGrenades", "throwCooldown" };

        private WeaponArchetype[] _allWeapons;
        private GrenadeArchetype[] _allGrenades;

        private void ForgetInventoryAssets()
        {
            _allWeapons = null;
            _allGrenades = null;
        }

        private void DrawInventory()
        {
            if (Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Stop Play mode to change what this pawn spawns with - the live pawn already has its inventory.", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("What this pawn spawns with. Saved with the pawn prefab. Placeholder until the game design layer (loadouts, loot).", EditorStyles.wordWrappedMiniLabel);

            var carrier = _pawn.GetComponentInChildren<WeaponCarrier>(true);
            var thrower = _pawn.GetComponentInChildren<GrenadeThrower>(true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Starting guns", EditorStyles.boldLabel);
            if (carrier == null)
                EditorGUILayout.HelpBox("This pawn has no WeaponCarrier, so it can't carry guns.", MessageType.None);
            else
                DrawStartingGuns(carrier);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Starting grenades", EditorStyles.boldLabel);
            if (thrower == null)
                EditorGUILayout.HelpBox("This pawn has no GrenadeThrower, so it can't carry grenades.", MessageType.None);
            else
                DrawStartingGrenades(thrower);
        }

        private void DrawStartingGuns(WeaponCarrier carrier)
        {
            var so = new SerializedObject(carrier);
            SerializedProperty list = so.FindProperty("startingWeapons");
            var mounts = so.FindProperty("mounts").objectReferenceValue as CharacterWeaponMounts;

            int remove = -1, up = -1;
            for (int i = 0; i < list.arraySize; i++)
            {
                var weapon = list.GetArrayElementAtIndex(i).objectReferenceValue as WeaponArchetype;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"{i + 1}.", GUILayout.Width(20f));
                    EditorGUILayout.LabelField(weapon != null ? weapon.DisplayName : "(missing)", GUILayout.MinWidth(80f));
                    EditorGUILayout.LabelField(weapon != null && weapon.Class != null ? weapon.Class.DisplayName : "", EditorStyles.miniLabel, GUILayout.Width(70f));
                    using (new EditorGUI.DisabledScope(i == 0))
                    {
                        if (GUILayout.Button(new GUIContent("▲", "Move up (the first gun is the one drawn on spawn)."), EditorStyles.miniButtonLeft, GUILayout.Width(22f)))
                            up = i;
                    }
                    if (GUILayout.Button(new GUIContent("✕", "Remove"), EditorStyles.miniButtonRight, GUILayout.Width(22f)))
                        remove = i;
                }

                string problem = GunProblem(weapon, mounts);
                if (problem != null)
                    EditorGUILayout.LabelField(problem, EditorStyles.wordWrappedMiniLabel);
            }

            if (list.arraySize == 0)
                EditorGUILayout.LabelField("None - spawns unarmed.", EditorStyles.miniLabel);

            if (_allWeapons is not { Length: > 0 })
                _allWeapons = FindAll(() => Resources.Load<WeaponCatalog>(WeaponCatalog.ResourcePath) is WeaponCatalog c ? c.Weapons : null, a => a.DisplayName);

            if (GUILayout.Button(new GUIContent("Add Gun…", "Every weapon type in the project."), EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                foreach (WeaponArchetype weapon in _allWeapons)
                {
                    string label = weapon.Class != null ? $"{weapon.Class.DisplayName}/{weapon.DisplayName}" : weapon.DisplayName;
                    menu.AddItem(new GUIContent(label), false, () => AddStartingGun(carrier, weapon));
                }

                if (_allWeapons.Length == 0)
                    menu.AddDisabledItem(new GUIContent("No weapon types found"));
                menu.ShowAsContext();
            }

            if (remove < 0 && up < 0)
                return;

            if (remove >= 0)
                list.DeleteArrayElementAtIndex(remove);
            else
                list.MoveArrayElement(up, up - 1);

            so.ApplyModifiedProperties();
            InventoryChanged(carrier);
        }

        private void AddStartingGun(WeaponCarrier carrier, WeaponArchetype weapon)
        {
            if (carrier == null)
                return;
            var so = new SerializedObject(carrier);
            SerializedProperty list = so.FindProperty("startingWeapons");
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = weapon;
            so.ApplyModifiedProperties();
            InventoryChanged(carrier);
        }

        /// <summary>
        /// Every <typeparamref name="T"/> asset in the project, plus whatever <paramref name="fromCatalog"/>
        /// lists (in case the asset search comes back empty, as it can right after a recompile).
        /// </summary>
        private static T[] FindAll<T>(System.Func<IEnumerable<T>> fromCatalog, System.Func<T, string> name) where T : Object
        {
            IEnumerable<T> found = AssetDatabase.FindAssets($"t:{typeof(T).Name}")
                .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid)));
            IEnumerable<T> listed = fromCatalog() ?? Enumerable.Empty<T>();
            return found.Concat(listed).Where(a => a != null).Distinct().OrderBy(name).ToArray();
        }

        /// <summary>Why a starting gun won't show or behave as expected on this pawn, or null.</summary>
        private static string GunProblem(WeaponArchetype weapon, CharacterWeaponMounts mounts)
        {
            if (weapon == null)
                return "    ! Missing weapon type - remove it.";
            if (weapon.Model == null)
                return "    ! Has no gun model - it can't be carried.";
            if (mounts == null || weapon.Class == null || weapon.Class.PreferredMounts == null)
                return null;
            return weapon.Class.PreferredMounts.Any(m => m != null && mounts.GetPoint(m) != null)
                ? null
                : $"    ! This body has no mount for {weapon.Class.DisplayName} - it only shows while in hand.";
        }

        private void DrawStartingGrenades(GrenadeThrower thrower)
        {
            var so = new SerializedObject(thrower);
            SerializedProperty list = so.FindProperty("startingGrenades");
            SerializedProperty max = so.FindProperty("maxGrenades");

            int remove = -1;
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(max, new GUIContent("Carry limit", "Most grenades this character can carry, all types together."));
            EditorGUILayout.PropertyField(so.FindProperty("throwCooldown"), new GUIContent("Throw cooldown", "Seconds after a throw before another grenade (of any type) can be readied."));
            EditorGUILayout.Space(2f);
            for (int i = 0; i < list.arraySize; i++)
            {
                SerializedProperty supply = list.GetArrayElementAtIndex(i);
                var grenade = supply.FindPropertyRelative("archetype").objectReferenceValue as GrenadeArchetype;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(grenade != null ? grenade.DisplayName : "(missing)", GUILayout.MinWidth(80f));
                    SerializedProperty count = supply.FindPropertyRelative("count");
                    count.intValue = Mathf.Max(0, EditorGUILayout.IntField(count.intValue, GUILayout.Width(40f)));
                    if (GUILayout.Button(new GUIContent("✕", "Remove"), EditorStyles.miniButton, GUILayout.Width(22f)))
                        remove = i;
                }
            }

            bool countsChanged = EditorGUI.EndChangeCheck();
            if (list.arraySize == 0)
                EditorGUILayout.LabelField("None.", EditorStyles.miniLabel);

            int total = Enumerable.Range(0, list.arraySize).Sum(i => list.GetArrayElementAtIndex(i).FindPropertyRelative("count").intValue);
            if (total > max.intValue)
                EditorGUILayout.LabelField($"    ! {total} starting grenades but the carry limit is {max.intValue} - only the first {max.intValue} are given.", EditorStyles.wordWrappedMiniLabel);

            if (_allGrenades is not { Length: > 0 })
                _allGrenades = FindAll(() => Resources.Load<GrenadeCatalog>(GrenadeCatalog.ResourcePath) is GrenadeCatalog c ? c.Grenades : null, g => g.DisplayName);

            if (GUILayout.Button(new GUIContent("Add Grenade…", "Every grenade type in the project."), EditorStyles.miniPullDown))
            {
                var held = new HashSet<Object>(Enumerable.Range(0, list.arraySize)
                    .Select(i => list.GetArrayElementAtIndex(i).FindPropertyRelative("archetype").objectReferenceValue));
                var menu = new GenericMenu();
                foreach (GrenadeArchetype grenade in _allGrenades)
                {
                    if (held.Contains(grenade))
                        menu.AddDisabledItem(new GUIContent($"{grenade.DisplayName} (already added)"));
                    else
                        menu.AddItem(new GUIContent(grenade.DisplayName), false, () => AddStartingGrenade(thrower, grenade));
                }

                if (_allGrenades.Length == 0)
                    menu.AddDisabledItem(new GUIContent("No grenade types found"));
                menu.ShowAsContext();
            }

            if (!countsChanged && remove < 0)
                return;

            if (remove >= 0)
                list.DeleteArrayElementAtIndex(remove);

            so.ApplyModifiedProperties();
            InventoryChanged(thrower);
        }

        private void AddStartingGrenade(GrenadeThrower thrower, GrenadeArchetype grenade)
        {
            if (thrower == null)
                return;
            var so = new SerializedObject(thrower);
            SerializedProperty list = so.FindProperty("startingGrenades");
            list.arraySize++;
            SerializedProperty added = list.GetArrayElementAtIndex(list.arraySize - 1);
            added.FindPropertyRelative("archetype").objectReferenceValue = grenade;
            added.FindPropertyRelative("count").intValue = 2;
            so.ApplyModifiedProperties();
            InventoryChanged(thrower);
        }

        private void InventoryChanged(Component changed)
        {
            EditorUtility.SetDirty(changed);
            if (_pawn != null && _pawn.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(_pawn.scene);

            // The preview shows the starting guns: rebuild it from the new list.
            if (changed is WeaponCarrier carrier)
            {
                _preview.Rebind(carrier);
                SyncPreview();
            }

            Repaint();
        }

        // --- Discard ------------------------------------------------------------------------------

        /// <summary>The open pawn prefab's saved asset, when tuning a pawn in prefab mode.</summary>
        private GameObject SavedPawnAsset()
        {
            if (Application.isPlaying || _pawn == null)
                return null;
            PrefabStage stage = PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.prefabContentsRoot == _pawn ? AssetDatabase.LoadAssetAtPath<GameObject>(stage.assetPath) : null;
        }

        private bool CanDiscardInventory()
        {
            GameObject saved = SavedPawnAsset();
            if (saved == null)
                return false;
            return Differs<WeaponCarrier>(saved, "startingWeapons") || GrenadeFields.Any(f => Differs<GrenadeThrower>(saved, f));
        }

        private bool Differs<T>(GameObject saved, string field) where T : Component
        {
            var current = _pawn.GetComponentInChildren<T>(true);
            var original = saved.GetComponentInChildren<T>(true);
            if (current == null || original == null)
                return false;
            return !SerializedProperty.DataEquals(new SerializedObject(current).FindProperty(field), new SerializedObject(original).FindProperty(field));
        }

        /// <summary>Puts the starting guns and grenades back to the saved pawn prefab's.</summary>
        private void DiscardInventory()
        {
            GameObject saved = SavedPawnAsset();
            if (saved == null || !EditorUtility.DisplayDialog("Discard Changes", $"Put {_pawn.name}'s starting guns, grenades, carry limit and throw cooldown back to its last save? You can undo this.", "Discard", "Cancel"))
                return;

            Restore<WeaponCarrier>(saved, "startingWeapons");
            foreach (string field in GrenadeFields)
                Restore<GrenadeThrower>(saved, field);
        }

        private void Restore<T>(GameObject saved, string field) where T : Component
        {
            var current = _pawn.GetComponentInChildren<T>(true);
            var original = saved.GetComponentInChildren<T>(true);
            if (current == null || original == null)
                return;

            var so = new SerializedObject(current);
            so.CopyFromSerializedProperty(new SerializedObject(original).FindProperty(field));
            so.ApplyModifiedProperties();
            InventoryChanged(current);
        }
    }
}
