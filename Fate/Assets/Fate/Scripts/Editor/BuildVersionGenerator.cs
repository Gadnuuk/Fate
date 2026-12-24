using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Fate.EditorTools
{
    /// <summary>
    /// Writes the git-derived version string (see Fate.Systems.Version.BuildVersion) to
    /// Assets/Fate/Assets/Resources/BuildVersion.txt. Format: "v{bundleVersion}.{commitCount} ({shortHash})",
    /// with "-dirty" appended to the hash when there are uncommitted changes.
    /// Regenerated on script reload, when entering play mode, and before each player build.
    /// </summary>
    [InitializeOnLoad]
    public class BuildVersionGenerator : IPreprocessBuildWithReport
    {
        private const string OutputPath = "Assets/Fate/Assets/Resources/BuildVersion.txt";

        public int callbackOrder => 0;

        static BuildVersionGenerator()
        {
            EditorApplication.delayCall += () => Generate();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                    Generate();
            };
        }

        public void OnPreprocessBuild(BuildReport report) => Generate();

        [MenuItem("Fate/Regenerate Build Version")]
        private static void GenerateFromMenu() => Debug.Log($"Build version: {Generate()}");

        public static string Generate()
        {
            string hash = RunGit("rev-parse --short=8 HEAD");
            string count = RunGit("rev-list --count HEAD");

            string version;
            if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(count))
            {
                version = $"v{PlayerSettings.bundleVersion}";
            }
            else
            {
                bool dirty = !string.IsNullOrEmpty(RunGit("status --porcelain --untracked-files=no"));
                version = $"v{PlayerSettings.bundleVersion}.{count} ({hash}{(dirty ? "-dirty" : "")})";
            }

            // Only touch the file when the text changes, so it doesn't trigger needless reimports.
            string existing = File.Exists(OutputPath) ? File.ReadAllText(OutputPath).Trim() : null;
            if (existing != version)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
                File.WriteAllText(OutputPath, version);
                AssetDatabase.ImportAsset(OutputPath);
            }

            return version;
        }

        private static string RunGit(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("git", args)
                {
                    WorkingDirectory = Path.GetDirectoryName(Application.dataPath),
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using Process process = Process.Start(psi);
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(5000);
                return process.ExitCode == 0 ? output.Trim() : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{nameof(BuildVersionGenerator)}: git unavailable ({e.Message}); falling back to bundleVersion.");
                return null;
            }
        }
    }
}
