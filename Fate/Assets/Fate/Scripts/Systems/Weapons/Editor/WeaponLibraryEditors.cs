using System;
using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>The entries of every <see cref="WeaponLibrary"/> in the project, by entry type.</summary>
    internal static class WeaponLibraries
    {
        private static Dictionary<Type, List<Object>> s_entries;
        private static Dictionary<Type, Object[]> s_profiles;

        /// <summary>Where the audio and VFX profiles (weapon and grenade) are kept.</summary>
        public const string ProfilesFolder = "Assets/Fate/Assets/Weapons/Library/Profiles";

        [InitializeOnLoadMethod]
        private static void Init()
        {
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
        }

        public static void Invalidate()
        {
            s_entries = null;
            s_profiles = null;
        }

        /// <summary>Every listed entry of <paramref name="type"/>, by name.</summary>
        public static IReadOnlyList<Object> Entries(Type type)
        {
            s_entries ??= new Dictionary<Type, List<Object>>();
            if (s_entries.TryGetValue(type, out List<Object> found))
                return found;

            found = AssetDatabase.FindAssets("t:WeaponLibrary")
                .Select(guid => AssetDatabase.LoadAssetAtPath<WeaponLibrary>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(library => library != null && library.EntryType == type)
                .SelectMany(library => library.EntryObjects)
                .Distinct()
                .OrderBy(entry => entry.name)
                .ToList();
            s_entries[type] = found;
            return found;
        }

        public static IEnumerable<T> Entries<T>() where T : Object => Entries(typeof(T)).Cast<T>();

        /// <summary>
        /// Whether <paramref name="entry"/> is made for the slot named <paramref name="slotName"/>
        /// (a <see cref="WeaponEffectSet"/> field name). Anything fits a name that isn't a slot.
        /// </summary>
        public static bool Fits(Object entry, string slotName)
        {
            if (entry is WeaponSoundCue cue && Enum.TryParse(slotName, true, out WeaponSoundSlot sound))
                return cue.Slot == sound;
            if (entry is WeaponVfx vfx && Enum.TryParse(slotName, true, out WeaponVfxSlot effect))
                return vfx.Slot == effect;
            return true;
        }

        /// <summary>
        /// Every profile of type <typeparamref name="T"/> in the project (<see cref="WeaponAudioProfile"/>,
        /// <see cref="WeaponVfxProfile"/>, <see cref="GrenadeAudioProfile"/>, <see cref="GrenadeVfxProfile"/>), by name.
        /// </summary>
        public static T[] Profiles<T>() where T : ScriptableObject
        {
            s_profiles ??= new Dictionary<Type, Object[]>();
            if (!s_profiles.TryGetValue(typeof(T), out Object[] found))
            {
                found = AssetDatabase.FindAssets($"t:{typeof(T).Name}")
                    .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(p => p != null).OrderBy(p => p.name).Cast<Object>().ToArray();
                s_profiles[typeof(T)] = found;
            }

            return found.Cast<T>().ToArray();
        }

        /// <summary>
        /// A new profile asset in <see cref="ProfilesFolder"/>, named <paramref name="prefix"/> +
        /// <paramref name="name"/> (the prefix isn't doubled), as a copy of <paramref name="from"/> or empty.
        /// </summary>
        public static T CreateProfile<T>(string prefix, string name, T from) where T : ScriptableObject
        {
            EnsureFolder(ProfilesFolder);
            T profile = from != null ? Object.Instantiate(from) : ScriptableObject.CreateInstance<T>();
            string trimmed = name.Trim();
            string fileName = trimmed.StartsWith(prefix) ? trimmed : prefix + trimmed;
            AssetDatabase.CreateAsset(profile, AssetDatabase.GenerateUniqueAssetPath($"{ProfilesFolder}/{fileName}.asset"));
            AssetDatabase.SaveAssets();
            Invalidate();
            return profile;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = System.IO.Path.GetDirectoryName(path)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        /// <summary>
        /// One sound or effect slot of a gun or grenade type: a dropdown showing what it uses now.
        /// Picking the set's choice (or "set's") clears <paramref name="owner"/>'s change; anything
        /// else becomes its own (via <paramref name="setOwn"/>).
        /// </summary>
        public static void SlotPopup<T>(Object owner, string slotName, T own, T fromSet, List<T> options, Action<T> setOwn) where T : Object
        {
            bool changed = own != null;
            string setLabel = fromSet != null ? $"(set's: {fromSet.name})" : "(set's: none)";
            var label = new GUIContent(ObjectNames.NicifyVariableName(slotName) + (changed ? " *" : ""),
                changed ? "Changed for this one only (*). Pick the set's entry to undo." : "From the set.");

            T picked = Popup(label, own, options, setLabel);
            if (picked == own)
                return;

            Undo.RecordObject(owner, "Change sound or effect");
            setOwn(picked != null && picked == fromSet ? null : picked);
            EditorUtility.SetDirty(owner);
        }

        /// <summary>A dropdown of <paramref name="options"/> (plus a "none" choice) for layout GUI.</summary>
        public static T Popup<T>(GUIContent label, T value, IReadOnlyList<T> options, string none) where T : Object
        {
            var names = new List<string> { none };
            names.AddRange(options.Select(o => o.name));
            int index = value == null ? 0 : IndexOf(options, value) + 1;
            if (value != null && index == 0)
            {
                names.Add($"{value.name} (not in a library)");
                index = names.Count - 1;
            }

            int picked = EditorGUILayout.Popup(label, index, names.ToArray());
            if (picked == index)
                return value;
            return picked == 0 ? null : picked <= options.Count ? options[picked - 1] : value;
        }

        private static int IndexOf<T>(IReadOnlyList<T> list, T value) where T : Object
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                    return i;
            }

            return -1;
        }
    }

    /// <summary>
    /// The Audio or VFX section of a weapon type or grenade in the creator tools: which profile it
    /// uses (only profiles of the right kind are offered), each slot with what it uses now - pick
    /// another to change just that slot for this one - and the profile's own tuning numbers.
    /// </summary>
    internal static class ProfileSectionGUI
    {
        private static readonly HashSet<string> s_collapsed = new();

        /// <param name="title">"Audio" or "VFX".</param>
        /// <param name="owner">The weapon type or grenade.</param>
        /// <param name="profileField">Its serialized profile field, e.g. "audioProfile".</param>
        /// <param name="prefix">File name prefix for new profiles, e.g. "WeaponAudio_".</param>
        /// <param name="slots">The slots this kind of profile has.</param>
        /// <param name="slotOf">The slot a library entry is made for.</param>
        /// <param name="getFromProfile">A profile's choice for a slot.</param>
        /// <param name="setInProfile">Sets a profile's choice for a slot.</param>
        /// <param name="getOwn">The owner's own change for a slot (null = profile's).</param>
        /// <param name="setOwn">Sets the owner's own change for a slot.</param>
        /// <param name="clearOwn">Drops all the owner's changes in this section.</param>
        /// <param name="tuningFields">The profile's number settings shown under the slots.</param>
        /// <param name="what">"sound" or "effect", for labels.</param>
        public static void Draw<TProfile, TSlot, TEntry>(string title, Object owner, string profileField, string prefix,
            IReadOnlyList<TSlot> slots, Func<TEntry, TSlot> slotOf,
            Func<TProfile, TSlot, TEntry> getFromProfile, Action<TProfile, TSlot, TEntry> setInProfile,
            Func<TSlot, TEntry> getOwn, Action<TSlot, TEntry> setOwn, Action clearOwn,
            string[] tuningFields, string what)
            where TProfile : ScriptableObject where TEntry : Object
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);

                var so = new SerializedObject(owner);
                SerializedProperty profileProperty = so.FindProperty(profileField);
                var profile = profileProperty.objectReferenceValue as TProfile;
                string kind = ObjectNames.NicifyVariableName(typeof(TProfile).Name);
                TProfile picked = WeaponLibraries.Popup(new GUIContent("Profile", $"A shared {kind} from Weapons/Library/Profiles. Only {kind}s are listed."), profile, WeaponLibraries.Profiles<TProfile>(), "(none)");
                if (picked != profile)
                {
                    profileProperty.objectReferenceValue = picked;
                    so.ApplyModifiedProperties();
                    profile = picked;
                }

                int own = slots.Count(s => getOwn(s) != null);
                string key = $"{owner.GetInstanceID()}/{profileField}";
                bool show = !s_collapsed.Contains(key);
                bool newShow = EditorGUILayout.Foldout(show, own > 0 ? $"Each {what} ({own} changed for this one)" : $"Each {what}", true);
                if (newShow != show)
                {
                    if (newShow) s_collapsed.Remove(key); else s_collapsed.Add(key);
                }

                if (newShow)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        foreach (TSlot slot in slots)
                        {
                            TSlot s = slot;
                            WeaponLibraries.SlotPopup(owner, SlotLabel(slot.ToString()), getOwn(slot), profile != null ? getFromProfile(profile, slot) : null,
                                WeaponLibraries.Entries<TEntry>().Where(e => EqualityComparer<TSlot>.Default.Equals(slotOf(e), s)).ToList(),
                                value => setOwn(s, value));
                        }

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Space(EditorGUI.indentLevel * 15f);
                            using (new EditorGUI.DisabledScope(own == 0))
                            {
                                if (GUILayout.Button(new GUIContent("Reset To Profile", $"Drop this one's {what} changes; use the profile's choices."), EditorStyles.miniButtonLeft))
                                {
                                    Undo.RecordObject(owner, $"Reset {title}");
                                    clearOwn();
                                    EditorUtility.SetDirty(owner);
                                }
                            }

                            if (GUILayout.Button(new GUIContent($"Save As New {title} Profile", $"A new {kind} from what this one uses now (and the current profile's tuning), and switch to it."), EditorStyles.miniButtonRight))
                            {
                                SaveAsNew(owner, profileField, prefix, profile, slots, getFromProfile, setInProfile, getOwn, clearOwn);
                                GUIUtility.ExitGUI();
                            }
                        }
                    }
                }

                if (profile != null && tuningFields.Length > 0)
                {
                    EditorGUILayout.LabelField($"Profile tuning - shared by everything using {profile.name}", EditorStyles.miniBoldLabel);
                    var profileSo = new SerializedObject(profile);
                    foreach (string field in tuningFields)
                        EditorGUILayout.PropertyField(profileSo.FindProperty(field));
                    profileSo.ApplyModifiedProperties();
                }
            }
        }

        private static void SaveAsNew<TProfile, TSlot, TEntry>(Object owner, string profileField, string prefix, TProfile current, IReadOnlyList<TSlot> slots,
            Func<TProfile, TSlot, TEntry> getFromProfile, Action<TProfile, TSlot, TEntry> setInProfile, Func<TSlot, TEntry> getOwn, Action clearOwn)
            where TProfile : ScriptableObject where TEntry : Object
        {
            var resolved = slots.ToDictionary(s => s, s => getOwn(s) ?? (current != null ? getFromProfile(current, s) : null));
            TProfile profile = WeaponLibraries.CreateProfile(prefix, owner.name, current);
            foreach (TSlot slot in slots)
                setInProfile(profile, slot, resolved[slot]);
            EditorUtility.SetDirty(profile);

            var so = new SerializedObject(owner);
            so.FindProperty(profileField).objectReferenceValue = profile;
            so.ApplyModifiedProperties();
            Undo.RecordObject(owner, "Save as new profile");
            clearOwn();
            EditorUtility.SetDirty(owner);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(profile);
        }

        /// <summary>"GrenadeDetonation" reads as "Detonation" under a grenade.</summary>
        private static string SlotLabel(string slotName) => slotName.StartsWith("Grenade") ? slotName.Substring("Grenade".Length) : slotName;
    }

    /// <summary>
    /// Sound cue, VFX and finish fields pick from the libraries: a dropdown of the entries made for
    /// that slot, and a small object field to drop in something not listed yet.
    /// </summary>
    [CustomPropertyDrawer(typeof(WeaponSoundCue))]
    [CustomPropertyDrawer(typeof(WeaponVfx))]
    [CustomPropertyDrawer(typeof(WeaponFinish))]
    internal sealed class WeaponLibraryEntryDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            Type type = EntryType(fieldInfo.FieldType);
            if (property.propertyType != SerializedPropertyType.ObjectReference || type == null ||
                property.serializedObject.targetObject is WeaponLibrary)
            {
                EditorGUI.PropertyField(position, property, label);
                return;
            }

            List<Object> entries = WeaponLibraries.Entries(type).Where(e => WeaponLibraries.Fits(e, property.name)).ToList();
            Object current = property.objectReferenceValue;

            var names = new List<string> { NoneLabel(property) };
            names.AddRange(entries.Select(e => e.name));
            int index = current == null ? 0 : entries.IndexOf(current) + 1;
            if (current != null && index == 0)
            {
                names.Add($"{current.name} (not in a library)");
                index = names.Count - 1;
            }

            label = EditorGUI.BeginProperty(position, label, property);
            Rect field = EditorGUI.PrefixLabel(position, label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            const float objectWidth = 64f;
            var popupRect = new Rect(field.x, field.y, field.width - objectWidth - 2f, field.height);
            var objectRect = new Rect(field.xMax - objectWidth, field.y, objectWidth, field.height);

            int picked = EditorGUI.Popup(popupRect, index, names.ToArray());
            if (picked != index)
                property.objectReferenceValue = picked == 0 ? null : picked <= entries.Count ? entries[picked - 1] : current;
            EditorGUI.ObjectField(objectRect, property, type, GUIContent.none);

            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        private static Type EntryType(Type fieldType)
        {
            if (fieldType.IsArray)
                return fieldType.GetElementType();
            if (fieldType.IsGenericType && fieldType.GetGenericTypeDefinition() == typeof(List<>))
                return fieldType.GetGenericArguments()[0];
            return fieldType;
        }

        private static string NoneLabel(SerializedProperty property)
        {
            if (property.propertyPath.StartsWith("effectOverrides"))
                return "(profile's)";
            if (property.name == "finish")
                return property.serializedObject.targetObject is WeaponArchetype ? "(model's own)" : "(mesh's own)";
            return "(none)";
        }
    }

    /// <summary>Library inspector: the list, plus a button that lists every asset of its kind not yet in it.</summary>
    [CustomEditor(typeof(WeaponLibrary), true)]
    internal sealed class WeaponLibraryEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            if (EditorGUI.EndChangeCheck())
                WeaponLibraries.Invalidate();

            var library = (WeaponLibrary)target;
            string typeName = library.EntryType.Name;
            if (!GUILayout.Button(new GUIContent($"Add Every {typeName} Not Listed", $"Adds every {typeName} asset in the project that isn't in this library yet.")))
                return;

            var listed = new HashSet<Object>(library.EntryObjects);
            serializedObject.Update();
            SerializedProperty entries = serializedObject.FindProperty("entries");
            foreach (string guid in AssetDatabase.FindAssets($"t:{typeName}"))
            {
                Object asset = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guid), library.EntryType);
                if (asset == null || listed.Contains(asset))
                    continue;
                entries.arraySize++;
                entries.GetArrayElementAtIndex(entries.arraySize - 1).objectReferenceValue = asset;
            }

            serializedObject.ApplyModifiedProperties();
            WeaponLibraries.Invalidate();
        }
    }
}
