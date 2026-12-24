using System;
using System.Collections.Generic;
using System.Linq;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Fate.EditorTools
{
    /// <summary>
    /// Listing weapon types and grenades in their catalogs from the tools. The catalogs are made
    /// on first use at Resources/<see cref="WeaponCatalog.ResourcePath"/> and
    /// Resources/<see cref="GrenadeCatalog.ResourcePath"/>.
    /// </summary>
    internal static class WeaponCatalogs
    {
        private const string ResourcesRoot = "Assets/Fate/Assets/Resources";

        public static bool IsListed(WeaponArchetype archetype) => Listed(Catalog<WeaponCatalog>(WeaponCatalog.ResourcePath, false), "weapons", archetype);
        public static bool IsListed(GrenadeArchetype archetype) => Listed(Catalog<GrenadeCatalog>(GrenadeCatalog.ResourcePath, false), "grenades", archetype);

        public static void SetListed(WeaponArchetype archetype, bool listed) => SetListed(Catalog<WeaponCatalog>(WeaponCatalog.ResourcePath, true), "weapons", archetype, listed);
        public static void SetListed(GrenadeArchetype archetype, bool listed) => SetListed(Catalog<GrenadeCatalog>(GrenadeCatalog.ResourcePath, true), "grenades", archetype, listed);

        /// <summary>A "Listed in the catalog" toggle for layout GUI; changes the catalog when flipped.</summary>
        public static void Toggle(WeaponArchetype archetype)
        {
            bool listed = IsListed(archetype);
            bool picked = EditorGUILayout.Toggle(new GUIContent("In the game", "Listed in the Weapon Catalog: can be carried, synced over the network and handed out. Off for test guns."), listed);
            if (picked != listed)
                SetListed(archetype, picked);
        }

        public static void Toggle(GrenadeArchetype archetype)
        {
            bool listed = IsListed(archetype);
            bool picked = EditorGUILayout.Toggle(new GUIContent("In the game", "Listed in the Grenade Catalog: can be thrown over the network and handed out. Off for test grenades."), listed);
            if (picked != listed)
                SetListed(archetype, picked);
        }

        /// <summary>The catalog at Resources/<paramref name="resourcePath"/>; made there when missing and <paramref name="create"/>.</summary>
        private static T Catalog<T>(string resourcePath, bool create) where T : ScriptableObject
        {
            string path = $"{ResourcesRoot}/{resourcePath}.asset";
            var catalog = AssetDatabase.LoadAssetAtPath<T>(path);
            if (catalog != null || !create)
                return catalog;

            string folder = System.IO.Path.GetDirectoryName(path)!.Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(ResourcesRoot, System.IO.Path.GetFileName(folder));
            catalog = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(catalog, path);
            Debug.Log($"Made the {typeof(T).Name} at {path}.", catalog);
            return catalog;
        }

        private static bool Listed(ScriptableObject catalog, string field, Object entry)
        {
            if (catalog == null || entry == null)
                return false;
            SerializedProperty list = new SerializedObject(catalog).FindProperty(field);
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == entry)
                    return true;
            }

            return false;
        }

        private static void SetListed(ScriptableObject catalog, string field, Object entry, bool listed)
        {
            if (catalog == null || entry == null || Listed(catalog, field, entry) == listed)
                return;

            var so = new SerializedObject(catalog);
            SerializedProperty list = so.FindProperty(field);
            if (listed)
            {
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = entry;
            }
            else
            {
                for (int i = list.arraySize - 1; i >= 0; i--)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue != entry)
                        continue;
                    list.GetArrayElementAtIndex(i).objectReferenceValue = null; // DeleteArrayElementAtIndex only clears a set reference
                    list.DeleteArrayElementAtIndex(i);
                }
            }

            so.ApplyModifiedProperties(); // undoable
            AssetDatabase.SaveAssetIfDirty(catalog);
        }
    }

    /// <summary>Catalog inspector: the list, a warning for clashing ids, and what isn't listed yet.</summary>
    internal abstract class CatalogEditorBase : Editor
    {
        protected abstract string ListField { get; }
        protected abstract Type EntryType { get; }
        protected abstract string IdOf(Object entry);

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            SerializedProperty list = serializedObject.FindProperty(ListField);
            var listed = new List<Object>();
            for (int i = 0; i < list.arraySize; i++)
            {
                Object entry = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (entry != null)
                    listed.Add(entry);
            }

            foreach (IGrouping<string, Object> clash in listed.GroupBy(IdOf).Where(g => g.Count() > 1))
                EditorGUILayout.HelpBox($"Id '{clash.Key}' is used by {string.Join(", ", clash.Select(e => e.name))} - only the first is found.", MessageType.Warning);

            List<Object> unlisted = AssetDatabase.FindAssets($"t:{EntryType.Name}")
                .Select(guid => AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guid), EntryType))
                .Where(e => e != null && !listed.Contains(e))
                .OrderBy(e => e.name)
                .ToList();
            if (unlisted.Count == 0)
                return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Not in the game ({unlisted.Count})", EditorStyles.boldLabel);
            foreach (Object entry in unlisted)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField(entry, EntryType, false);
                    if (GUILayout.Button("Add", EditorStyles.miniButton, GUILayout.Width(40f)))
                        Add(list, entry);
                }
            }

            if (GUILayout.Button($"Add All {unlisted.Count}"))
            {
                foreach (Object entry in unlisted)
                    Add(list, entry);
            }
        }

        private void Add(SerializedProperty list, Object entry)
        {
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = entry;
            serializedObject.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(WeaponCatalog))]
    internal sealed class WeaponCatalogEditor : CatalogEditorBase
    {
        protected override string ListField => "weapons";
        protected override Type EntryType => typeof(WeaponArchetype);
        protected override string IdOf(Object entry) => ((WeaponArchetype)entry).Id;
    }

    [CustomEditor(typeof(GrenadeCatalog))]
    internal sealed class GrenadeCatalogEditor : CatalogEditorBase
    {
        protected override string ListField => "grenades";
        protected override Type EntryType => typeof(GrenadeArchetype);
        protected override string IdOf(Object entry) => ((GrenadeArchetype)entry).Id;
    }
}
