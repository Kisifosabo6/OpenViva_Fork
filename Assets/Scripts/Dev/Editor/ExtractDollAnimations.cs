#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace OpenViva.Dev
{
    public static class ExtractDollAnimations
    {
        private const string SourceFolder = "Assets/Resources/Animations/Default/BUILD/blender_exports";
        private const string TargetFolder = "Assets/Materials/Dolls/Animations";

        [MenuItem("OpenViva/Dev/Extract Doll Animations (.anim)", false, 101)]
        public static void ExtractAll()
        {
            if (!Directory.Exists(SourceFolder))
            {
                Debug.LogError($"[ExtractDollAnimations] Source folder not found: {SourceFolder}");
                return;
            }

            Directory.CreateDirectory(TargetFolder);

            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { SourceFolder });
            if (guids.Length == 0)
            {
                Debug.LogWarning($"[ExtractDollAnimations] No FBX models found in {SourceFolder}");
                return;
            }

            int extracted = 0;
            int skipped = 0;

            try
            {
                AssetDatabase.StartAssetEditing();

                for (int i = 0; i < guids.Length; i++)
                {
                    string fbxPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (i % 25 == 0)
                    {
                        EditorUtility.DisplayProgressBar(
                            "Extracting Doll Animations",
                            $"Processing {i + 1}/{guids.Length}: {Path.GetFileName(fbxPath)}",
                            (float)i / guids.Length);
                    }

                    UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetRepresentationsAtPath(fbxPath);
                    bool foundClip = false;

                    foreach (UnityEngine.Object obj in subAssets)
                    {
                        if (obj is not AnimationClip srcClip) continue;
                        if (srcClip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;

                        foundClip = true;
                        string safeName = SanitizeFileName(srcClip.name);
                        string destPath = $"{TargetFolder}/{safeName}.anim";

                        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath) != null)
                        {
                            AssetDatabase.DeleteAsset(destPath);
                        }

                        AnimationClip copy = UnityEngine.Object.Instantiate(srcClip);
                        copy.name = srcClip.name;

                        AnimationClipSettings srcSettings = AnimationUtility.GetAnimationClipSettings(srcClip);
                        AnimationUtility.SetAnimationClipSettings(copy, srcSettings);

                        AssetDatabase.CreateAsset(copy, destPath);
                        extracted++;
                    }

                    if (!foundClip)
                    {
                        skipped++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[ExtractDollAnimations] Done! Extracted {extracted} .anim clips to {TargetFolder} (skipped {skipped} FBXs with no clips).");
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name;
        }
    }
}
#endif
