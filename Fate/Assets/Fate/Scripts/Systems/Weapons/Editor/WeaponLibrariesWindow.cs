using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// One place for the weapon look-and-sound libraries: creates the Sound / VFX / Finish
    /// libraries if they're missing, and per tab has an Edit view (the list, and the picked entry's
    /// inspector right under it) and a Create view (new entries - empty, or straight from the clips /
    /// prefabs / materials selected in the Project window - filed under Weapons/Library and added to
    /// the library). The Profiles tab does the same for the four kinds of profile: weapon audio,
    /// weapon VFX, grenade audio and grenade VFX.
    /// </summary>
    public class WeaponLibrariesWindow : EditorWindow
    {
        private const string LibraryFolder = "Assets/Fate/Assets/Weapons/Library";

        private enum Tab { Sounds, Vfx, Finishes, Profiles }

        private enum Mode { Edit, Create }

        private enum ProfileKind { WeaponAudio, WeaponVfx, GrenadeAudio, GrenadeVfx }

        private static readonly string[] TabNames = { "Sounds", "VFX", "Finishes", "Profiles" };
        private static readonly string[] ModeNames = { "Edit", "Create" };
        private static readonly string[] ProfileKindNames = { "Weapon Audio", "Weapon VFX", "Grenade Audio", "Grenade VFX" };

        [SerializeField] private Tab tab;
        [SerializeField] private Mode mode;
        [SerializeField] private ProfileKind profileKind;
        [SerializeField] private string newName = "";
        [SerializeField] private WeaponSoundSlot newSoundSlot;
        [SerializeField] private WeaponVfxSlot newVfxSlot;
        [SerializeField] private ScriptableObject copyProfile;

        private Object _picked;
        private Editor _pickedEditor;
        private Vector2 _listScroll, _inspectorScroll;

        [MenuItem("Fate/Tools/Weapon Libraries", priority = 203)]
        private static void Open() => GetWindow<WeaponLibrariesWindow>("Weapon Libraries");

        private void OnEnable() => Selection.selectionChanged += Repaint;

        private void OnDisable()
        {
            Selection.selectionChanged -= Repaint;
            if (_pickedEditor != null)
                DestroyImmediate(_pickedEditor);
        }

        private void OnGUI()
        {
            int picked = EditorTabs.Main((int)tab, TabNames);
            if (picked != (int)tab)
            {
                tab = (Tab)picked;
                copyProfile = null;
                Pick(null);
            }

            mode = (Mode)EditorTabs.Sub((int)mode, ModeNames);

            if (tab == Tab.Profiles)
            {
                int kind = EditorTabs.Choice("Kind", (int)profileKind, ProfileKindNames);
                if (kind != (int)profileKind)
                {
                    profileKind = (ProfileKind)kind;
                    copyProfile = null;
                    Pick(null);
                }
            }

            switch (tab)
            {
                case Tab.Sounds:
                    DrawLibraryTab<WeaponSoundLibrary, WeaponSoundCue>("Sounds", "Sound_", e => e.Slot.ToString());
                    break;
                case Tab.Vfx:
                    DrawLibraryTab<WeaponVfxLibrary, WeaponVfx>("VFX", "VFX_", e => e.Slot.ToString(), DrawVfxScale);
                    break;
                case Tab.Finishes:
                    DrawLibraryTab<WeaponFinishLibrary, WeaponFinish>("Finishes", "Finish_", e => $"{e.Materials.Count} material(s)");
                    break;
                case Tab.Profiles:
                    DrawProfilesTab();
                    break;
            }

            if (mode == Mode.Edit)
                DrawPicked();
        }

        // --- Library tabs -------------------------------------------------------------------------

        /// <summary>The VFX row's size slider. It edits the asset, so it lands at once in play mode and is kept afterwards.</summary>
        private static void DrawVfxScale(WeaponVfx vfx)
        {
            var so = new SerializedObject(vfx);
            SerializedProperty scale = so.FindProperty("scale");
            EditorGUI.BeginChangeCheck();
            float value = EditorGUILayout.Slider(GUIContent.none, scale.floatValue, WeaponVfx.MinScale, WeaponVfx.MaxScale, GUILayout.MinWidth(120f));
            if (GUILayout.Button(new GUIContent("1x", "Reset to its authored size."), EditorStyles.miniButton, GUILayout.Width(26f)))
                value = 1f;
            if (EditorGUI.EndChangeCheck() || !Mathf.Approximately(value, scale.floatValue))
            {
                scale.floatValue = value;
                so.ApplyModifiedProperties();
            }
        }

        private void DrawLibraryTab<TLibrary, TEntry>(string subfolder, string prefix, Func<TEntry, string> describe, Action<TEntry> drawRowExtra = null)
            where TLibrary : WeaponLibrary<TEntry> where TEntry : ScriptableObject
        {
            TLibrary library = FindLibrary<TLibrary>();
            if (library == null)
            {
                EditorGUILayout.HelpBox($"There's no {ObjectNames.NicifyVariableName(typeof(TLibrary).Name.Replace("Weapon", ""))} yet.", MessageType.Info);
                if (GUILayout.Button($"Create {typeof(TLibrary).Name.Replace("Weapon", "")}"))
                    CreateLibrary<TLibrary>();
                return;
            }

            if (mode == Mode.Create)
            {
                DrawCreateEntry<TEntry>(library, subfolder, prefix);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Library", library, typeof(TLibrary), false);
                if (GUILayout.Button(new GUIContent("Add Unlisted", $"Adds every {typeof(TEntry).Name} in the project that isn't listed yet."), EditorStyles.miniButton, GUILayout.Width(90f)))
                    AddUnlisted<TEntry>(library);
            }

            // The list.
            using (var scroll = new EditorGUILayout.ScrollViewScope(_listScroll, GUILayout.MinHeight(80f), GUILayout.MaxHeight(220f)))
            {
                _listScroll = scroll.scrollPosition;
                if (library.Entries.Count == 0)
                    EditorGUILayout.LabelField("Empty - make one in Create.", EditorStyles.miniLabel);

                for (int i = 0; i < library.Entries.Count; i++)
                {
                    TEntry entry = library.Entries[i];
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (entry == null)
                        {
                            EditorGUILayout.LabelField("(missing)", EditorStyles.miniLabel);
                        }
                        else
                        {
                            bool on = GUILayout.Toggle(_picked == entry, entry.name, EditorStyles.miniButtonLeft, GUILayout.MinWidth(140f));
                            if (on && _picked != entry)
                                Pick(entry);
                            GUILayout.Label(describe(entry), EditorStyles.miniLabel, GUILayout.Width(110f));
                            drawRowExtra?.Invoke(entry);
                        }

                        if (GUILayout.Button(new GUIContent("Remove", "Take it out of the library (the asset stays)."), EditorStyles.miniButtonRight, GUILayout.Width(60f)))
                        {
                            RemoveAt(library, i);
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }

            if (_picked == null && library.Entries.Count > 0)
                EditorGUILayout.LabelField("Pick one above to edit it here.", EditorStyles.miniLabel);
        }

        /// <summary>Create view of a library tab: a new entry, empty or from the Project-window selection.</summary>
        private void DrawCreateEntry<TEntry>(WeaponLibrary<TEntry> library, string subfolder, string prefix) where TEntry : ScriptableObject
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"New {typeof(TEntry).Name.Replace("Weapon", "")}", EditorStyles.boldLabel);
                newName = EditorGUILayout.TextField("Name", newName);
                if (typeof(TEntry) == typeof(WeaponSoundCue))
                    newSoundSlot = (WeaponSoundSlot)EditorGUILayout.EnumPopup("Slot", newSoundSlot);
                else if (typeof(TEntry) == typeof(WeaponVfx))
                    newVfxSlot = (WeaponVfxSlot)EditorGUILayout.EnumPopup("Slot", newVfxSlot);

                Object[] selected = SelectedSources<TEntry>();
                string what = typeof(TEntry) == typeof(WeaponSoundCue) ? "audio clips" : typeof(TEntry) == typeof(WeaponVfx) ? "prefabs" : "materials";
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(newName)))
                    {
                        if (GUILayout.Button("Create Empty"))
                            CreateEntry<TEntry>(library, subfolder, prefix, new Object[0]);
                    }

                    using (new EditorGUI.DisabledScope(selected.Length == 0))
                    {
                        string label = selected.Length > 0 ? $"Create From {selected.Length} Selected {what}" : $"Create From Selected {what}";
                        if (GUILayout.Button(new GUIContent(label, $"Select {what} in the Project window; they become its variations. Name defaults to the first one's.")))
                            CreateEntry<TEntry>(library, subfolder, prefix, selected);
                    }
                }
            }
        }

        private static TLibrary FindLibrary<TLibrary>() where TLibrary : WeaponLibrary
        {
            string guid = AssetDatabase.FindAssets($"t:{typeof(TLibrary).Name}").FirstOrDefault();
            return guid != null ? AssetDatabase.LoadAssetAtPath<TLibrary>(AssetDatabase.GUIDToAssetPath(guid)) : null;
        }

        private static void CreateLibrary<TLibrary>() where TLibrary : WeaponLibrary
        {
            EnsureFolder(LibraryFolder);
            var library = CreateInstance<TLibrary>();
            string path = AssetDatabase.GenerateUniqueAssetPath($"{LibraryFolder}/{typeof(TLibrary).Name.Replace("Weapon", "")}.asset");
            AssetDatabase.CreateAsset(library, path);
            AssetDatabase.SaveAssets();
            WeaponLibraries.Invalidate();
        }

        /// <summary>The Project-window selection usable as variations for <typeparamref name="TEntry"/>.</summary>
        private static Object[] SelectedSources<TEntry>()
        {
            if (typeof(TEntry) == typeof(WeaponSoundCue))
                return Selection.GetFiltered<AudioClip>(SelectionMode.Assets).Cast<Object>().ToArray();
            if (typeof(TEntry) == typeof(WeaponVfx))
                return Selection.GetFiltered<GameObject>(SelectionMode.Assets).Where(EditorUtility.IsPersistent).Cast<Object>().ToArray();
            return Selection.GetFiltered<Material>(SelectionMode.Assets).Cast<Object>().ToArray();
        }

        private void CreateEntry<TEntry>(WeaponLibrary<TEntry> library, string subfolder, string prefix, Object[] sources) where TEntry : ScriptableObject
        {
            string baseName = !string.IsNullOrWhiteSpace(newName) ? newName.Trim() : sources[0].name;
            string folder = $"{LibraryFolder}/{subfolder}";
            EnsureFolder(folder);

            var entry = CreateInstance<TEntry>();
            string fileName = baseName.StartsWith(prefix) ? baseName : prefix + baseName;
            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{fileName}.asset");
            AssetDatabase.CreateAsset(entry, path);

            var so = new SerializedObject(entry);
            switch (entry)
            {
                case WeaponSoundCue:
                    so.FindProperty("slot").enumValueIndex = (int)newSoundSlot;
                    SetArray(so.FindProperty("clips"), sources);
                    break;
                case WeaponVfx:
                    so.FindProperty("slot").enumValueIndex = (int)newVfxSlot;
                    SetArray(so.FindProperty("prefabs"), sources);
                    break;
                case WeaponFinish:
                    SetArray(so.FindProperty("materials"), sources);
                    break;
            }

            so.ApplyModifiedPropertiesWithoutUndo();

            var librarySo = new SerializedObject(library);
            SerializedProperty entries = librarySo.FindProperty("entries");
            entries.arraySize++;
            entries.GetArrayElementAtIndex(entries.arraySize - 1).objectReferenceValue = entry;
            librarySo.ApplyModifiedProperties();

            AssetDatabase.SaveAssets();
            WeaponLibraries.Invalidate();
            newName = "";
            mode = Mode.Edit;
            Pick(entry);
        }

        private static void SetArray(SerializedProperty array, IReadOnlyList<Object> values)
        {
            array.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++)
                array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void AddUnlisted<TEntry>(WeaponLibrary<TEntry> library) where TEntry : Object
        {
            var listed = new HashSet<Object>(library.EntryObjects);
            var so = new SerializedObject(library);
            SerializedProperty entries = so.FindProperty("entries");
            foreach (string guid in AssetDatabase.FindAssets($"t:{typeof(TEntry).Name}"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<TEntry>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null || listed.Contains(asset))
                    continue;
                entries.arraySize++;
                entries.GetArrayElementAtIndex(entries.arraySize - 1).objectReferenceValue = asset;
            }

            so.ApplyModifiedProperties();
            WeaponLibraries.Invalidate();
        }

        private void RemoveAt(WeaponLibrary library, int index)
        {
            var so = new SerializedObject(library);
            SerializedProperty entries = so.FindProperty("entries");
            entries.GetArrayElementAtIndex(index).objectReferenceValue = null;
            entries.DeleteArrayElementAtIndex(index);
            so.ApplyModifiedProperties();
            WeaponLibraries.Invalidate();
            Pick(null);
        }

        // --- Profiles -----------------------------------------------------------------------------

        private void DrawProfilesTab()
        {
            switch (profileKind)
            {
                case ProfileKind.WeaponAudio:
                    DrawProfiles<WeaponAudioProfile>("WeaponAudio_", "Sounds a weapon type uses: fire, dry fire, reload.",
                        p => WeaponTypes().Count(a => a.AudioProfile == p));
                    break;
                case ProfileKind.WeaponVfx:
                    DrawProfiles<WeaponVfxProfile>("WeaponVfx_", "Effects a weapon type uses: muzzle flash, casing, tracer, impacts.",
                        p => WeaponTypes().Count(a => a.VfxProfile == p));
                    break;
                case ProfileKind.GrenadeAudio:
                    DrawProfiles<GrenadeAudioProfile>("GrenadeAudio_", "Sounds a grenade uses: ready, throw, fuse, bounce, stick, detonation.",
                        p => Grenades().Count(g => g.AudioProfile == p));
                    break;
                case ProfileKind.GrenadeVfx:
                    DrawProfiles<GrenadeVfxProfile>("GrenadeVfx_", "Effects a grenade uses: trail, blast, scorch, lingering - and its camera shake.",
                        p => Grenades().Count(g => g.VfxProfile == p));
                    break;
            }
        }

        private void DrawProfiles<T>(string prefix, string description, Func<T, int> userCount) where T : ScriptableObject
        {
            EditorGUILayout.LabelField(description, EditorStyles.wordWrappedMiniLabel);
            T[] profiles = WeaponLibraries.Profiles<T>();

            if (mode == Mode.Create)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"New {ObjectNames.NicifyVariableName(typeof(T).Name)}", EditorStyles.boldLabel);
                    newName = EditorGUILayout.TextField("Name", newName);
                    copyProfile = WeaponLibraries.Popup(new GUIContent("Start from", "Copy another profile's choices."), copyProfile as T, profiles, "(empty)");
                    EditorGUILayout.LabelField($"Goes in {WeaponLibraries.ProfilesFolder}/", EditorStyles.miniLabel);
                    using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(newName)))
                    {
                        if (GUILayout.Button("Create Profile"))
                        {
                            T profile = WeaponLibraries.CreateProfile(prefix, newName, copyProfile as T);
                            newName = "";
                            mode = Mode.Edit;
                            Pick(profile);
                        }
                    }
                }

                return;
            }

            using (var scroll = new EditorGUILayout.ScrollViewScope(_listScroll, GUILayout.MinHeight(80f), GUILayout.MaxHeight(220f)))
            {
                _listScroll = scroll.scrollPosition;
                if (profiles.Length == 0)
                    EditorGUILayout.LabelField("None yet - make one in Create.", EditorStyles.miniLabel);
                foreach (T profile in profiles)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool on = GUILayout.Toggle(_picked == profile, profile.name, EditorStyles.miniButton, GUILayout.MinWidth(140f));
                        if (on && _picked != profile)
                            Pick(profile);
                        GUILayout.Label($"used by {userCount(profile)}", EditorStyles.miniLabel, GUILayout.Width(110f));
                    }
                }
            }

            if (_picked == null && profiles.Length > 0)
                EditorGUILayout.LabelField("Pick one above to edit it here.", EditorStyles.miniLabel);
        }

        private static IEnumerable<WeaponArchetype> WeaponTypes() =>
            AssetDatabase.FindAssets("t:WeaponArchetype")
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeaponArchetype>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(a => a != null);

        private static IEnumerable<GrenadeArchetype> Grenades() =>
            AssetDatabase.FindAssets("t:GrenadeArchetype")
                .Select(guid => AssetDatabase.LoadAssetAtPath<GrenadeArchetype>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(g => g != null);

        // --- Picked entry -------------------------------------------------------------------------

        private void Pick(Object entry)
        {
            _picked = entry;
            if (_pickedEditor != null)
                DestroyImmediate(_pickedEditor);
            _pickedEditor = entry != null ? Editor.CreateEditor(entry) : null;
            Repaint();
        }

        private void DrawPicked()
        {
            if (_picked == null || _pickedEditor == null)
                return;

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(_picked.name, EditorStyles.boldLabel);
                if (GUILayout.Button("Ping", EditorStyles.miniButton, GUILayout.Width(50f)))
                    EditorGUIUtility.PingObject(_picked);
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(_inspectorScroll);
            _inspectorScroll = scroll.scrollPosition;
            _pickedEditor.OnInspectorGUI();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
