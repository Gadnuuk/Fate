using System.IO;
using System.Text;
using Fate.Systems.Game;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Makes a new character pawn from an existing Fate pawn used as a template (by default
    /// FatePlayer_Character): copies it into a standalone prefab - not a variant, so later edits
    /// to the template don't leak in - with its own name, display name and starting weapons.
    /// Pawns saved under Resources/Pawns show up in the lobby's pawn picker (see PawnCatalog).
    ///
    /// Optionally swaps in a different Humanoid character model (e.g. a Synty character) - see
    /// <see cref="CharacterModelSwap"/>.
    /// </summary>
    public class CharacterPawnCreator : EditorWindow
    {
        private const string DefaultTemplatePath = "Assets/Fate/Assets/Resources/Pawns/Fate/FatePlayer_Character.prefab";
        private const string DefaultFolder = "Assets/Fate/Assets/Resources/Pawns/Fate";

        [SerializeField] private GameObject template;
        [SerializeField] private GameObject characterModel;
        [SerializeField] private string pawnName = "FatePlayer_New";
        [SerializeField] private string displayName = "New Character";
        [SerializeField] private bool listedInCatalog = true;
        [SerializeField] private string folder = DefaultFolder;
        [SerializeField] private WeaponArchetype[] startingWeapons = new WeaponArchetype[0];

        private SerializedObject _so;
        private GameObject _weaponsReadFrom;
        private Vector2 _scroll;

        [MenuItem("Fate/Tools/New Character Pawn", priority = 200)]
        private static void Open()
        {
            var window = GetWindow<CharacterPawnCreator>(true, "New Character Pawn");
            window.minSize = new Vector2(420f, 320f);
            if (window.template == null)
                window.template = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultTemplatePath);
            window.Show();
        }

        private void OnEnable() => _so = new SerializedObject(this);

        private void OnGUI()
        {
            _so.Update();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.HelpBox("Copies a Fate pawn into a new standalone prefab. Everything else (movement, rig, weapons layer tuning) is copied from the template and can be edited on the new prefab.", MessageType.Info);

            EditorGUILayout.PropertyField(_so.FindProperty(nameof(template)), new GUIContent("Template pawn"));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(characterModel)), new GUIContent("Character model", "Optional. A Humanoid character prefab (e.g. Synty) to replace the template's model. Leave empty to keep the template's."));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(pawnName)), new GUIContent("Prefab name"));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(displayName)), new GUIContent("Display name", "Shown in the lobby's pawn picker."));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(listedInCatalog)), new GUIContent("Listed in pawn picker"));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(folder)), new GUIContent("Folder", "Keep it under Resources/Pawns to appear in the pawn picker."));
            EditorGUILayout.PropertyField(_so.FindProperty(nameof(startingWeapons)), new GUIContent("Starting weapons", "Placeholder until the game design layer (loadouts, loot)."), true);

            _so.ApplyModifiedProperties();

            // Start from the template's weapons whenever a different template is picked.
            if (template != null && template != _weaponsReadFrom)
            {
                _weaponsReadFrom = template;
                var carrier = template.GetComponentInChildren<WeaponCarrier>(true);
                if (carrier != null)
                    startingWeapons = ReadStartingWeapons(carrier);
                Repaint();
            }

            string error = Validate();
            if (error != null)
                EditorGUILayout.HelpBox(error, MessageType.Warning);

            EditorGUILayout.EndScrollView();

            using (new EditorGUI.DisabledScope(error != null))
            {
                if (GUILayout.Button("Create Pawn", GUILayout.Height(28f)))
                    Create();
            }
        }

        private string TargetPath => $"{folder.TrimEnd('/')}/{pawnName}.prefab";

        private string Validate()
        {
            if (template == null)
                return "Pick a template pawn.";
            if (!PrefabUtility.IsPartOfPrefabAsset(template))
                return "The template must be a pawn prefab asset, not a scene object.";
            if (template.GetComponent<Pawn>() == null)
                return "The template needs a Pawn component on its root.";
            if (string.IsNullOrWhiteSpace(pawnName) || pawnName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Give the prefab a valid file name.";
            if (string.IsNullOrWhiteSpace(folder) || !folder.StartsWith("Assets"))
                return "The folder must be inside Assets.";
            if (AssetDatabase.GetAssetPath(template) == TargetPath)
                return "That's the template's own path - pick another name.";
            if (characterModel != null)
            {
                if (!PrefabUtility.IsPartOfPrefabAsset(characterModel))
                    return "The character model must be a prefab (or model) asset.";
                if (CharacterModelSwap.FindHumanoidAnimator(characterModel) == null)
                    return "The character model needs an Animator with a Humanoid avatar (set the model's Rig to Humanoid).";
            }
            return null;
        }

        private void Create()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(TargetPath) != null &&
                !EditorUtility.DisplayDialog("New Character Pawn", $"{TargetPath} already exists. Replace it?", "Replace", "Cancel"))
            {
                return;
            }

            EnsureFolder(folder.TrimEnd('/'));

            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = (GameObject)PrefabUtility.InstantiatePrefab(template, scene);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                root.name = pawnName;

                var log = new StringBuilder();
                if (characterModel != null && !CharacterModelSwap.Swap(root, characterModel, log))
                {
                    Debug.LogError($"{nameof(CharacterPawnCreator)}: couldn't swap in {characterModel.name} - nothing saved.\n{log}");
                    return;
                }

                var pawnSo = new SerializedObject(root.GetComponent<Pawn>());
                pawnSo.FindProperty("displayName").stringValue = displayName;
                pawnSo.FindProperty("listedInCatalog").boolValue = listedInCatalog;
                pawnSo.ApplyModifiedPropertiesWithoutUndo();

                var carrier = root.GetComponentInChildren<WeaponCarrier>(true);
                if (carrier != null)
                {
                    var carrierSo = new SerializedObject(carrier);
                    SerializedProperty weapons = carrierSo.FindProperty("startingWeapons");
                    weapons.arraySize = startingWeapons.Length;
                    for (int i = 0; i < startingWeapons.Length; i++)
                        weapons.GetArrayElementAtIndex(i).objectReferenceValue = startingWeapons[i];
                    carrierSo.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, TargetPath, out bool saved);
                if (!saved)
                {
                    Debug.LogError($"{nameof(CharacterPawnCreator)}: failed to save {TargetPath}.");
                    return;
                }

                Debug.Log($"{nameof(CharacterPawnCreator)}: created {TargetPath} from {template.name}" +
                          (characterModel != null ? $" with {characterModel.name}.\n{log}" : "."));
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(TargetPath));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static WeaponArchetype[] ReadStartingWeapons(WeaponCarrier carrier)
        {
            SerializedProperty weapons = new SerializedObject(carrier).FindProperty("startingWeapons");
            var result = new WeaponArchetype[weapons.arraySize];
            for (int i = 0; i < result.Length; i++)
                result[i] = weapons.GetArrayElementAtIndex(i).objectReferenceValue as WeaponArchetype;
            return result;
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
