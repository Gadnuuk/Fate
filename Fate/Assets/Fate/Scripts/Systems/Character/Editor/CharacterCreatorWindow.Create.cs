using System.IO;
using System.Text;
using Fate.Systems.Character;
using Fate.Systems.Game;
using Fate.Systems.Weapons;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Create tab: makes a new character pawn from an existing Fate pawn used as a template (by
    /// default FatePlayer_Base): copies it into a standalone prefab - not a variant, so later edits
    /// to the template don't leak in - with its own name, display name, starting weapons and
    /// (optionally) its own copy of the template's body profile. Pawns saved under Resources/Pawns
    /// show up in the lobby's pawn picker (see PawnCatalog).
    ///
    /// Optionally swaps in a different Humanoid character model (e.g. a Synty character) - see
    /// <see cref="CharacterModelSwap"/>. The new pawn then opens in the Edit tab.
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        private const string DefaultTemplatePath = "Assets/Fate/Assets/Resources/Pawns/Fate/FatePlayer_Base.prefab";
        private const string DefaultPawnFolder = "Assets/Fate/Assets/Resources/Pawns/Fate";

        [SerializeField] private GameObject template;
        [SerializeField] private GameObject characterModel;
        [SerializeField] private string pawnName = "FatePlayer_New";
        [SerializeField] private string displayName = "New Character";
        [SerializeField] private bool listedInCatalog = true;
        [SerializeField] private bool ownBodyProfile = true;
        [SerializeField] private string pawnFolder = DefaultPawnFolder;
        [SerializeField] private WeaponArchetype[] startingWeapons = new WeaponArchetype[0];

        private SerializedObject _createSo;
        private GameObject _weaponsReadFrom;

        private void DrawCreate()
        {
            if (template == null)
                template = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultTemplatePath);
            _createSo ??= new SerializedObject(this);
            _createSo.Update();

            EditorGUILayout.LabelField("Copies a Fate pawn into a new standalone prefab. Movement, rig and weapon tuning come from the template and can be changed in the Edit tab.", EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(template)), new GUIContent("Template pawn"));
            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(characterModel)), new GUIContent("Character model", "Optional. A Humanoid character prefab (e.g. Synty) to replace the template's model. Leave empty to keep the template's."));
            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(pawnName)), new GUIContent("Prefab name"));
            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(displayName)), new GUIContent("Display name", "Shown in the lobby's pawn picker."));
            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(listedInCatalog)), new GUIContent("Listed in pawn picker"));
            using (new EditorGUI.DisabledScope(characterModel != null))
            {
                EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(ownBodyProfile)), new GUIContent("Own body profile",
                    characterModel != null
                        ? "A new model gets a fresh body profile in the Edit tab (the template's is for the old body)."
                        : "Give the new pawn its own copy of the template's body profile, so tuning it doesn't change the template. Off = share the template's."));
            }

            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(pawnFolder)), new GUIContent("Folder", "Keep it under Resources/Pawns to appear in the pawn picker."));
            EditorGUILayout.PropertyField(_createSo.FindProperty(nameof(startingWeapons)), new GUIContent("Starting weapons", "Placeholder until the game design layer (loadouts, loot)."), true);

            _createSo.ApplyModifiedProperties();

            // Start from the template's weapons whenever a different template is picked.
            if (template != null && template != _weaponsReadFrom)
            {
                _weaponsReadFrom = template;
                var carrier = template.GetComponentInChildren<WeaponCarrier>(true);
                if (carrier != null)
                    startingWeapons = ReadStartingWeapons(carrier);
                Repaint();
            }

            EditorGUILayout.LabelField($"Goes in {TargetPath}", EditorStyles.miniLabel);
            string error = ValidateCreate();
            if (error != null)
                EditorGUILayout.HelpBox(error, MessageType.None);

            using (new EditorGUI.DisabledScope(error != null || Application.isPlaying))
            {
                if (GUILayout.Button("Create Pawn", GUILayout.Height(26f)))
                    CreatePawn();
            }
        }

        private string TargetPath => $"{pawnFolder.TrimEnd('/')}/{pawnName}.prefab";

        private string ValidateCreate()
        {
            if (Application.isPlaying)
                return "Stop Play mode to create a pawn.";
            if (template == null)
                return "Pick a template pawn.";
            if (!PrefabUtility.IsPartOfPrefabAsset(template))
                return "The template must be a pawn prefab asset, not a scene object.";
            if (template.GetComponent<Pawn>() == null)
                return "The template needs a Pawn component on its root.";
            if (string.IsNullOrWhiteSpace(pawnName) || pawnName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "Give the prefab a valid file name.";
            if (string.IsNullOrWhiteSpace(pawnFolder) || !pawnFolder.StartsWith("Assets"))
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

        private void CreatePawn()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(TargetPath) != null &&
                !EditorUtility.DisplayDialog("Character Creator", $"{TargetPath} already exists. Replace it?", "Replace", "Cancel"))
            {
                return;
            }

            EnsureFolder(pawnFolder.TrimEnd('/'));

            var scene = EditorSceneManager.NewPreviewScene();
            GameObject saved;
            var log = new StringBuilder();
            try
            {
                var root = (GameObject)PrefabUtility.InstantiatePrefab(template, scene);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                root.name = pawnName;

                if (characterModel != null && !CharacterModelSwap.Swap(root, characterModel, log))
                {
                    Debug.LogError($"Character Creator: couldn't swap in {characterModel.name} - nothing saved.\n{log}");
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

                if (characterModel == null && ownBodyProfile)
                    CopyBodyProfile(root, log);

                saved = PrefabUtility.SaveAsPrefabAsset(root, TargetPath, out bool ok);
                if (!ok)
                {
                    Debug.LogError($"Character Creator: failed to save {TargetPath}.");
                    return;
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }

            Debug.Log($"Character Creator: created {TargetPath} from {template.name}" +
                      (characterModel != null ? $" with {characterModel.name}." : ".") + (log.Length > 0 ? $"\n{log}" : ""), saved);

            // Straight on to tuning it.
            _pawnPrefabs = null;
            tab = Tab.Edit;
            AssetDatabase.OpenAsset(saved);
        }

        /// <summary>Gives <paramref name="root"/> its own copy of the template's body profile, next to the other profiles.</summary>
        private void CopyBodyProfile(GameObject root, StringBuilder log)
        {
            if (!root.TryGetComponent(out CharacterBodyProfileApplier applier) || applier.Profile == null)
                return;

            EnsureFolder(ProfilesFolder);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{ProfilesFolder}/{pawnName}_Body.asset");
            CharacterBodyProfile copy = Instantiate(applier.Profile);
            AssetDatabase.CreateAsset(copy, path);

            var so = new SerializedObject(applier);
            so.FindProperty("profile").objectReferenceValue = copy;
            so.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine($"  body profile: own copy at {path}");
        }

        private static WeaponArchetype[] ReadStartingWeapons(WeaponCarrier carrier)
        {
            SerializedProperty weapons = new SerializedObject(carrier).FindProperty("startingWeapons");
            var result = new WeaponArchetype[weapons.arraySize];
            for (int i = 0; i < result.Length; i++)
                result[i] = weapons.GetArrayElementAtIndex(i).objectReferenceValue as WeaponArchetype;
            return result;
        }
    }
}
