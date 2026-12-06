#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace OpenViva.Dev
{
    /// <summary>
    /// Converts Generic Doll .anim clips (ShinobuArmature/CharacterArmature + Doll 33-key blendshapes)
    /// into native NEB .viva .anim clips (Unity Humanoid muscle curves + ARKit 52 blendshapes on "Face").
    /// Leaves ExtractDollAnimations.cs and source Doll clips untouched.
    /// </summary>
    public static class ConvertDollAnimationsToNeb
    {
        private const string SourceFolder = "Assets/Materials/Dolls/Animations";
        private const string SourceFbxFolder = @"E:\code\openviva021\Assets\Resources\Animations\shinobu\BUILD\blender_exports";
        private const string SourceShinobuModelFbx = @"E:\code\openviva021\Assets\Resources\Models\shinobu.fbx";
        private const string TempFbxImportFolder = "Assets/_TempNebFbxImport";
        private const string TargetFolder = "Assets/Animations/Characters";
        private const string ArmaturePrefabPath = "Assets/Materials/Dolls/Models/default_armature.fbx";
        private const string DollAvatarPath = "Assets/Materials/Dolls/Pose/DollAvatar.asset";
        private const string TargetFaceMeshPath = "Face";

        private struct ArkitTarget
        {
            public string key;
            public float multiplier;
            public bool onNegative;

            public ArkitTarget(string key, float multiplier = 1f, bool onNegative = false)
            {
                this.key = key;
                this.multiplier = multiplier;
                this.onNegative = onNegative;
            }
        }

        private static readonly Dictionary<string, ArkitTarget[]> DollToArkitMap =
            new(StringComparer.OrdinalIgnoreCase)
            {
                // Eyelids / Blinking
                ["upperEyelid_l"] = new[] { new ArkitTarget("eyeBlinkLeft", 1f) },
                ["upperEyelid_r"] = new[] { new ArkitTarget("eyeBlinkRight", 1f) },

                // Happy eyes
                ["happyClosedEyelids"] = new[] { new ArkitTarget("Fcl_EYE_Joy", 1f) },
                ["happyClosedEyelid_l"] = new[] { new ArkitTarget("Fcl_EYE_Joy", 0.5f) },
                ["happyClosedEyelid_r"] = new[] { new ArkitTarget("Fcl_EYE_Joy", 0.5f) },

                // Lower eyelids
                ["lowerEyelid_l"] = new[] { new ArkitTarget("eyeSquint_LowerUp_L", 0.5f) },
                ["lowerEyelid_r"] = new[] { new ArkitTarget("eyeSquint_LowerUp_R", 0.5f) },

                // Angry / Sad eyes & brows
                ["madEye_l"] = new[]
                {
                    new ArkitTarget("Fcl_EYE_Angry L", 1f),
                    new ArkitTarget("eyeSquintLeft", 0.4f)
                },
                ["madEye_r"] = new[]
                {
                    new ArkitTarget("Fcl_EYE_Angry R", 1f),
                    new ArkitTarget("eyeSquintRight", 0.4f)
                },
                ["madEyebrow_l"] = new[] { new ArkitTarget("Fcl_BRW_Angry_L", 1f) },
                ["madEyebrow_r"] = new[] { new ArkitTarget("Fcl_BRW_Angry_R", 1f) },
                ["sadEyebrow_l"] = new[] { new ArkitTarget("Fcl_BRW_Sorrow", 1f) },
                ["sadEyebrow_r"] = new[] { new ArkitTarget("Fcl_BRW_Sorrow", 1f) },

                // Mouth / Lips / Jaw
                ["jawDown"] = new[] { new ArkitTarget("jawOpen", 0.7f) },
                ["platysma"] = new[] { new ArkitTarget("Fcl_MTH_Large", 0.6f) },
                ["smile_l"] = new[] { new ArkitTarget("mouthSmileLeft", 1f) },
                ["smile_r"] = new[] { new ArkitTarget("mouthSmileRight", 1f) },
                ["upperLip_l"] = new[]
                {
                    new ArkitTarget("mouthSmileLeft", 0.4f),
                    new ArkitTarget("mouthFrownLeft", 0.4f)
                },
                ["upperLip_r"] = new[]
                {
                    new ArkitTarget("mouthSmileRight", 0.4f),
                    new ArkitTarget("mouthFrownRight", 0.4f)
                },
                ["lowerLip_l"] = new[] { new ArkitTarget("mouthLowerDownLeft", 1f) },
                ["lowerLip_r"] = new[] { new ArkitTarget("mouthLowerDownRight", 1f) },
                ["frown_l"] = new[] { new ArkitTarget("mouthFrownLeft", 1f) },
                ["frown_r"] = new[] { new ArkitTarget("mouthFrownRight", 1f) },
                ["puckerLips"] = new[] { new ArkitTarget("Fcl_MTH_U", 1f) },
                ["centerLip"] = new[]
                {
                    new ArkitTarget("Fcl_MTH_Small", 0.3f),
                    new ArkitTarget("Fcl_MTH_Sorrow", 0.3f)
                },
                ["cheek_l"] = new[] { new ArkitTarget("cheekPuff", 1f) },
                ["cheek_r"] = new[] { new ArkitTarget("cheekPuff", 1f) },
                ["pupilShrink"] = new[] { new ArkitTarget("Eye_Iris_Shrink", 1f) },

                // Eye Look (positive and negative directions)
                ["ANIM_EYE_RIGHT_l"] = new[]
                {
                    new ArkitTarget("eyeLookInLeft", 1f, false),
                    new ArkitTarget("eyeLookOutLeft", 1f, true)
                },
                ["ANIM_EYE_RIGHT_r"] = new[]
                {
                    new ArkitTarget("eyeLookOutRight", 1f, false),
                    new ArkitTarget("eyeLookInRight", 1f, true)
                },
                ["ANIM_EYE_UP_l"] = new[]
                {
                    new ArkitTarget("eyeLookUpLeft", 1f, false),
                    new ArkitTarget("eyeLookDownLeft", 1f, true)
                },
                ["ANIM_EYE_UP_r"] = new[]
                {
                    new ArkitTarget("eyeLookUpRight", 1f, false),
                    new ArkitTarget("eyeLookDownRight", 1f, true)
                }
            };

        [MenuItem("OpenViva/Dev/Test Convert APOSE.fbx (openviva021) to NEB", false, 99)]
        public static void ConvertAposeFromFbx()
        {
            string aposePath = Path.Combine(SourceFbxFolder, "APOSE.fbx");
            if (!File.Exists(aposePath))
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] APOSE.fbx not found at {aposePath}");
                return;
            }
            ConvertFbxFiles(new[] { aposePath });
        }

        [MenuItem("OpenViva/Dev/Convert FBXs (openviva021) to NEB (.anim)", false, 100)]
        public static void ConvertAllFromFbx()
        {
            if (!Directory.Exists(SourceFbxFolder))
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Source FBX folder not found: {SourceFbxFolder}");
                return;
            }

            string[] fbxFiles = Directory.GetFiles(SourceFbxFolder, "*.fbx", SearchOption.TopDirectoryOnly);
            if (fbxFiles.Length == 0)
            {
                Debug.LogWarning($"[ConvertDollAnimationsToNeb] No .fbx files found in {SourceFbxFolder}");
                return;
            }

            ConvertFbxFiles(fbxFiles);
        }

        private static void ConvertFbxFiles(string[] fbxFiles)
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[ConvertDollAnimationsToNeb] Exit Play Mode before running FBX conversion.");
                return;
            }

            Avatar dollAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(DollAvatarPath);
            if (dollAvatar == null || !dollAvatar.isHuman)
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Missing or non-Humanoid Avatar at {DollAvatarPath}");
                return;
            }

            Directory.CreateDirectory(TargetFolder);
            Directory.CreateDirectory(TempFbxImportFolder);

            int converted = 0;
            int skipped = 0;

            try
            {
                for (int i = 0; i < fbxFiles.Length; i++)
                {
                    string srcFbx = fbxFiles[i];
                    string fileName = Path.GetFileName(srcFbx);

                    if (i % 5 == 0)
                    {
                        EditorUtility.DisplayProgressBar(
                            "Converting FBXs to NEB (.anim)",
                            $"Processing {i + 1}/{fbxFiles.Length}: {fileName}",
                            (float)i / fbxFiles.Length);
                    }

                    string tempAssetPath = $"{TempFbxImportFolder}/{fileName}";
                    File.Copy(srcFbx, tempAssetPath, true);

                    string srcMeta = srcFbx + ".meta";
                    if (File.Exists(srcMeta))
                    {
                        string metaText = File.ReadAllText(srcMeta);
                        string freshGuid = Guid.NewGuid().ToString("N");
                        metaText = System.Text.RegularExpressions.Regex.Replace(
                            metaText,
                            @"(?m)^guid:\s*[0-9a-fA-F]+",
                            "guid: " + freshGuid);
                        metaText = System.Text.RegularExpressions.Regex.Replace(
                            metaText,
                            @"(?m)^(\s*)avatarSetup:\s*\d+",
                            "${1}avatarSetup: 1");
                        metaText = System.Text.RegularExpressions.Regex.Replace(
                            metaText,
                            @"(?m)^(\s*)animationType:\s*\d+",
                            "${1}animationType: 3");
                        metaText = System.Text.RegularExpressions.Regex.Replace(
                            metaText,
                            @"(?m)^(\s*)lastHumanDescriptionAvatarSource:\s*\{[^}]*\}",
                            "${1}lastHumanDescriptionAvatarSource: {instanceID: 0}");
                        File.WriteAllText(tempAssetPath + ".meta", metaText);
                        AssetDatabase.ImportAsset(tempAssetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    }
                    else
                    {
                        AssetDatabase.ImportAsset(tempAssetPath, ImportAssetOptions.ForceSynchronousImport);
                        if (AssetImporter.GetAtPath(tempAssetPath) is ModelImporter importer)
                        {
                            importer.animationType = ModelImporterAnimationType.Human;
                            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                            importer.humanDescription = dollAvatar.humanDescription;
                            importer.globalScale = 3.75f;
                            importer.useFileScale = true;
                            importer.importBlendShapes = true;
                            importer.SaveAndReimport();
                        }
                    }

                    UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetRepresentationsAtPath(tempAssetPath);
                    bool foundClip = false;
                    foreach (UnityEngine.Object obj in subAssets)
                    {
                        if (obj is not AnimationClip srcClip) continue;
                        if (srcClip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;

                        foundClip = true;
                        if (!srcClip.isHumanMotion)
                        {
                            Debug.LogWarning($"[ConvertDollAnimationsToNeb] '{fileName}' clip '{srcClip.name}' did not import as Humanoid (isHumanMotion=false).");
                        }
                        AnimationClip nebClip = ConvertHumanoidClipWithArkitFace(srcClip);
                        string destPath = $"{TargetFolder}/{SanitizeFileName(srcClip.name)}.anim";
                        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath) != null)
                        {
                            AssetDatabase.DeleteAsset(destPath);
                        }
                        AssetDatabase.CreateAsset(nebClip, destPath);
                        converted++;
                    }

                    if (!foundClip) skipped++;

                    AssetDatabase.DeleteAsset(tempAssetPath);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (AssetDatabase.IsValidFolder(TempFbxImportFolder))
                {
                    AssetDatabase.DeleteAsset(TempFbxImportFolder);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[ConvertDollAnimationsToNeb] FBX conversion done! Converted {converted} clips to {TargetFolder} (skipped {skipped} FBXs with no clips).");
        }

        private static Avatar CreateTempShinobuAvatar(Avatar dollAvatar)
        {
            if (!File.Exists(SourceShinobuModelFbx))
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Source Shinobu FBX not found at {SourceShinobuModelFbx}");
                return null;
            }

            string srcMeta = SourceShinobuModelFbx + ".meta";
            string hostAssetPath = $"{TempFbxImportFolder}/_ShinobuAvatarHost.fbx";
            File.Copy(SourceShinobuModelFbx, hostAssetPath, true);

            if (File.Exists(srcMeta))
            {
                string metaText = File.ReadAllText(srcMeta);
                string freshGuid = Guid.NewGuid().ToString("N");
                metaText = System.Text.RegularExpressions.Regex.Replace(
                    metaText,
                    @"(?m)^guid:\s*[0-9a-fA-F]+",
                    "guid: " + freshGuid);
                File.WriteAllText(hostAssetPath + ".meta", metaText);
                AssetDatabase.ImportAsset(hostAssetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            else
            {
                AssetDatabase.ImportAsset(hostAssetPath, ImportAssetOptions.ForceSynchronousImport);
                if (AssetImporter.GetAtPath(hostAssetPath) is ModelImporter importer)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    HumanDescription desc = dollAvatar.humanDescription;
                    desc.skeleton = Array.Empty<SkeletonBone>();
                    importer.humanDescription = desc;
                    importer.globalScale = 3.75f;
                    importer.useFileScale = true;
                    importer.SaveAndReimport();
                }
            }

            Avatar avatar = AssetDatabase.LoadAssetAtPath<Avatar>(hostAssetPath);
            if (avatar == null || !avatar.isHuman)
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Temporary Shinobu Avatar at {hostAssetPath} failed to build as Humanoid.");
                return null;
            }
            return avatar;
        }

        private static AnimationClip ConvertHumanoidClipWithArkitFace(AnimationClip srcClip)
        {
            float fps = srcClip.frameRate > 0f ? srcClip.frameRate : 30f;
            float length = Mathf.Max(srcClip.length, 0.001f);
            int frameCount = Mathf.Max(2, Mathf.CeilToInt(length * fps) + 1);

            AnimationClip dstClip = new()
            {
                name = srcClip.name,
                frameRate = fps
            };

            // Copy all non-blendshape curves (Humanoid RootT, RootQ, muscles) directly from Unity's FBX import
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(srcClip))
            {
                if (binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                AnimationCurve curve = AnimationUtility.GetEditorCurve(srcClip, binding);
                if (curve != null)
                {
                    AnimationUtility.SetEditorCurve(dstClip, binding, curve);
                }
            }

            // Translate Doll blendshape curves -> ARKit 52 on "Face"
            TranslateBlendshapeCurves(srcClip, dstClip, fps, length, frameCount);

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(srcClip);
            AnimationUtility.SetAnimationClipSettings(dstClip, settings);

            return dstClip;
        }

        private static void EnsureAssetFolderExists(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || AssetDatabase.IsValidFolder(folderPath)) return;
            string normalized = folderPath.Replace('\\', '/').TrimEnd('/');
            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name;
        }

        [MenuItem("OpenViva/Dev/Convert Humanoid .anim Clips (Selestia) to NEB", false, 101)]
        public static void ConvertHumanoidAnimsOnly()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[ConvertDollAnimationsToNeb] Exit Play Mode before running conversion.");
                return;
            }
            if (!Directory.Exists(SourceFolder))
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Source folder not found: {SourceFolder}");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { SourceFolder });
            Directory.CreateDirectory(TargetFolder);

            int converted = 0;
            int skippedNonHuman = 0;

            try
            {
                AssetDatabase.StartAssetEditing();
                for (int i = 0; i < guids.Length; i++)
                {
                    string srcPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    AnimationClip srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcPath);
                    if (srcClip == null) continue;
                    if (!srcClip.isHumanMotion)
                    {
                        skippedNonHuman++;
                        continue;
                    }

                    AnimationClip nebClip = ConvertHumanoidClipWithArkitFace(srcClip);
                    string destPath = $"{TargetFolder}/{SanitizeFileName(srcClip.name)}.anim";
                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath) != null)
                    {
                        AssetDatabase.DeleteAsset(destPath);
                    }
                    AssetDatabase.CreateAsset(nebClip, destPath);
                    converted++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[ConvertDollAnimationsToNeb] Converted {converted} Humanoid .anim clips to {TargetFolder} (skipped {skippedNonHuman} Generic clips).");
        }

        [MenuItem("OpenViva/Dev/Convert Doll Animations to NEB (.anim)", false, 102)]
        public static void ConvertAll()
        {
            if (!Directory.Exists(SourceFolder))
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Source folder not found: {SourceFolder}");
                return;
            }

            string[] guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { SourceFolder });
            if (guids.Length == 0)
            {
                Debug.LogWarning($"[ConvertDollAnimationsToNeb] No AnimationClips found in {SourceFolder}");
                return;
            }

            if (!LoadRigAssets(out GameObject armatureAsset, out Avatar dollAvatar)) return;

            Directory.CreateDirectory(TargetFolder);

            GameObject tempRoot = null;
            HumanPoseHandler poseHandler = null;
            int converted = 0;
            int skipped = 0;

            try
            {
                tempRoot = UnityEngine.Object.Instantiate(armatureAsset);
                tempRoot.hideFlags = HideFlags.HideAndDontSave;
                tempRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                tempRoot.transform.localScale = Vector3.one;

                Transform armatureChild = FindArmatureChild(tempRoot.transform);
                string defaultArmatureName = armatureChild != null ? armatureChild.name : null;

                poseHandler = new HumanPoseHandler(dollAvatar, tempRoot.transform);

                AssetDatabase.StartAssetEditing();

                for (int i = 0; i < guids.Length; i++)
                {
                    string srcPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    AnimationClip srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcPath);
                    if (srcClip == null)
                    {
                        skipped++;
                        continue;
                    }

                    if (i % 15 == 0)
                    {
                        EditorUtility.DisplayProgressBar(
                            "Converting Doll Animations to NEB",
                            $"Processing {i + 1}/{guids.Length}: {srcClip.name}",
                            (float)i / guids.Length);
                    }

                    if (armatureChild != null)
                    {
                        string clipArmatureRoot = DetectClipArmatureRoot(srcClip);
                        armatureChild.name = !string.IsNullOrEmpty(clipArmatureRoot)
                            ? clipArmatureRoot
                            : defaultArmatureName;
                    }

                    string relPath = srcPath.StartsWith(SourceFolder + "/", StringComparison.OrdinalIgnoreCase)
                        ? srcPath.Substring(SourceFolder.Length + 1)
                        : Path.GetFileName(srcPath);
                    string relDir = Path.GetDirectoryName(relPath)?.Replace('\\', '/');
                    string destDir = string.IsNullOrEmpty(relDir) ? TargetFolder : $"{TargetFolder}/{relDir}";
                    EnsureAssetFolderExists(destDir);
                    string destPath = $"{destDir}/{SanitizeFileName(srcClip.name)}.anim";

                    AnimationClip nebClip = srcClip.isHumanMotion
                        ? ConvertHumanoidClipWithArkitFace(srcClip)
                        : BakeToNebClip(srcClip, tempRoot, poseHandler);

                    if (AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath) != null)
                    {
                        AssetDatabase.DeleteAsset(destPath);
                    }

                    AssetDatabase.CreateAsset(nebClip, destPath);
                    converted++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
                poseHandler?.Dispose();
                if (tempRoot != null) UnityEngine.Object.DestroyImmediate(tempRoot);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            Debug.Log($"[ConvertDollAnimationsToNeb] Done! Converted {converted} clips to {TargetFolder} (skipped {skipped}).");
        }

        [MenuItem("OpenViva/Dev/Convert Selected Doll Animation to NEB", false, 103)]
        public static void ConvertSelected()
        {
            AnimationClip srcClip = Selection.activeObject as AnimationClip;
            if (srcClip == null)
            {
                Debug.LogWarning("[ConvertDollAnimationsToNeb] Select an AnimationClip asset in the Project window first.");
                return;
            }

            if (!LoadRigAssets(out GameObject armatureAsset, out Avatar dollAvatar)) return;

            Directory.CreateDirectory(TargetFolder);

            GameObject tempRoot = null;
            HumanPoseHandler poseHandler = null;

            try
            {
                tempRoot = UnityEngine.Object.Instantiate(armatureAsset);
                tempRoot.hideFlags = HideFlags.HideAndDontSave;
                tempRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                tempRoot.transform.localScale = Vector3.one;

                Transform armatureChild = FindArmatureChild(tempRoot.transform);
                if (armatureChild != null)
                {
                    string clipArmatureRoot = DetectClipArmatureRoot(srcClip);
                    if (!string.IsNullOrEmpty(clipArmatureRoot)) armatureChild.name = clipArmatureRoot;
                }

                poseHandler = new HumanPoseHandler(dollAvatar, tempRoot.transform);
                AnimationClip nebClip = srcClip.isHumanMotion
                    ? ConvertHumanoidClipWithArkitFace(srcClip)
                    : BakeToNebClip(srcClip, tempRoot, poseHandler);

                string destPath = $"{TargetFolder}/{srcClip.name}.anim";
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath) != null)
                {
                    AssetDatabase.DeleteAsset(destPath);
                }

                AssetDatabase.CreateAsset(nebClip, destPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<AnimationClip>(destPath);
                Debug.Log($"[ConvertDollAnimationsToNeb] Converted '{srcClip.name}' -> {destPath}");
            }
            finally
            {
                poseHandler?.Dispose();
                if (tempRoot != null) UnityEngine.Object.DestroyImmediate(tempRoot);
            }
        }

        private static bool LoadRigAssets(out GameObject armatureAsset, out Avatar dollAvatar)
        {
            armatureAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ArmaturePrefabPath);
            dollAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(DollAvatarPath);

            if (armatureAsset == null)
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Missing armature FBX at {ArmaturePrefabPath}");
                return false;
            }
            if (dollAvatar == null || !dollAvatar.isHuman)
            {
                Debug.LogError($"[ConvertDollAnimationsToNeb] Missing or non-Humanoid Avatar at {DollAvatarPath}");
                return false;
            }
            return true;
        }

        private static Transform FindArmatureChild(Transform root)
        {
            foreach (Transform child in root)
            {
                if (child.name.IndexOf("armature", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child;
                }
            }
            return root.childCount > 0 ? root.GetChild(0) : null;
        }

        private static string DetectClipArmatureRoot(AnimationClip clip)
        {
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (string.IsNullOrEmpty(binding.path)) continue;
                int slash = binding.path.IndexOf('/');
                if (slash > 0)
                {
                    string rootSeg = binding.path.Substring(0, slash);
                    if (rootSeg.IndexOf("armature", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return rootSeg;
                    }
                }
            }
            return null;
        }

        private static AnimationClip BakeToNebClip(AnimationClip srcClip, GameObject rigRoot, HumanPoseHandler poseHandler)
        {
            float fps = srcClip.frameRate > 0f ? srcClip.frameRate : 30f;
            float length = Mathf.Max(srcClip.length, 0.001f);
            int frameCount = Mathf.Max(2, Mathf.CeilToInt(length * fps) + 1);

            AnimationClip dstClip = new()
            {
                name = srcClip.name,
                frameRate = fps
            };

            // 1. Bake Humanoid root + muscle curves
            int muscleCount = HumanTrait.MuscleCount;
            var rootTx = new AnimationCurve();
            var rootTy = new AnimationCurve();
            var rootTz = new AnimationCurve();
            var rootQx = new AnimationCurve();
            var rootQy = new AnimationCurve();
            var rootQz = new AnimationCurve();
            var rootQw = new AnimationCurve();

            var muscleCurves = new AnimationCurve[muscleCount];
            var muscleHasNonZero = new bool[muscleCount];
            for (int m = 0; m < muscleCount; m++)
            {
                muscleCurves[m] = new AnimationCurve();
            }

            HumanPose humanPose = new();
            for (int f = 0; f < frameCount; f++)
            {
                float t = (f == frameCount - 1) ? length : (f / fps);
                srcClip.SampleAnimation(rigRoot, t);
                poseHandler.GetHumanPose(ref humanPose);

                rootTx.AddKey(t, humanPose.bodyPosition.x);
                rootTy.AddKey(t, humanPose.bodyPosition.y);
                rootTz.AddKey(t, humanPose.bodyPosition.z);

                rootQx.AddKey(t, humanPose.bodyRotation.x);
                rootQy.AddKey(t, humanPose.bodyRotation.y);
                rootQz.AddKey(t, humanPose.bodyRotation.z);
                rootQw.AddKey(t, humanPose.bodyRotation.w);

                for (int m = 0; m < muscleCount; m++)
                {
                    float val = humanPose.muscles[m];
                    if (Mathf.Abs(val) > 0.0001f) muscleHasNonZero[m] = true;
                    muscleCurves[m].AddKey(t, val);
                }
            }

            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.x"), rootTx);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.y"), rootTy);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootT.z"), rootTz);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.x"), rootQx);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.y"), rootQy);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.z"), rootQz);
            AnimationUtility.SetEditorCurve(dstClip, EditorCurveBinding.FloatCurve("", typeof(Animator), "RootQ.w"), rootQw);

            for (int m = 0; m < muscleCount; m++)
            {
                if (!muscleHasNonZero[m]) continue;
                var binding = EditorCurveBinding.FloatCurve("", typeof(Animator), HumanTrait.MuscleName[m]);
                AnimationUtility.SetEditorCurve(dstClip, binding, muscleCurves[m]);
            }

            // 2. Translate Doll blendshape curves -> ARKit 52 on "Face"
            TranslateBlendshapeCurves(srcClip, dstClip, fps, length, frameCount);

            // 3. Copy clip settings (loopTime, etc.)
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(srcClip);
            AnimationUtility.SetAnimationClipSettings(dstClip, settings);

            return dstClip;
        }

        private static void TranslateBlendshapeCurves(
            AnimationClip srcClip,
            AnimationClip dstClip,
            float fps,
            float length,
            int frameCount)
        {
            var srcBlendCurves = new List<(string key, AnimationCurve curve)>();
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(srcClip))
            {
                if (!binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                string shapeKey = binding.propertyName.Substring("blendShape.".Length);
                AnimationCurve curve = AnimationUtility.GetEditorCurve(srcClip, binding);
                if (curve != null)
                {
                    srcBlendCurves.Add((shapeKey, curve));
                }
            }

            if (srcBlendCurves.Count == 0) return;

            var arkitCurves = new Dictionary<string, AnimationCurve>(StringComparer.Ordinal);
            var arkitNonZero = new Dictionary<string, bool>(StringComparer.Ordinal);
            var frameAccum = new Dictionary<string, float>(StringComparer.Ordinal);

            var frameRaw = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

            for (int f = 0; f < frameCount; f++)
            {
                float t = (f == frameCount - 1) ? length : (f / fps);
                frameAccum.Clear();
                frameRaw.Clear();

                for (int i = 0; i < srcBlendCurves.Count; i++)
                {
                    frameRaw[srcBlendCurves[i].key] = srcBlendCurves[i].curve.Evaluate(t);
                }

                float happyAll = frameRaw.TryGetValue("happyClosedEyelids", out float ha) ? ha : 0f;
                float happyL = Mathf.Max(happyAll, frameRaw.TryGetValue("happyClosedEyelid_l", out float hl) ? hl : 0f);
                float happyR = Mathf.Max(happyAll, frameRaw.TryGetValue("happyClosedEyelid_r", out float hr) ? hr : 0f);
                float suppressL = 1f - Mathf.Clamp01(happyL / 100f);
                float suppressR = 1f - Mathf.Clamp01(happyR / 100f);

                for (int i = 0; i < srcBlendCurves.Count; i++)
                {
                    (string srcKey, AnimationCurve curve) = srcBlendCurves[i];
                    float rawWeight = frameRaw[srcKey];
                    if (srcKey.Equals("upperEyelid_l", StringComparison.OrdinalIgnoreCase) ||
                        srcKey.Equals("lowerEyelid_l", StringComparison.OrdinalIgnoreCase))
                    {
                        rawWeight *= suppressL;
                    }
                    else if (srcKey.Equals("upperEyelid_r", StringComparison.OrdinalIgnoreCase) ||
                             srcKey.Equals("lowerEyelid_r", StringComparison.OrdinalIgnoreCase))
                    {
                        rawWeight *= suppressR;
                    }
                    if (Mathf.Abs(rawWeight) <= 0.001f) continue;

                    if (DollToArkitMap.TryGetValue(srcKey, out ArkitTarget[] targets))
                    {
                        for (int j = 0; j < targets.Length; j++)
                        {
                            ArkitTarget target = targets[j];
                            float signed = target.onNegative ? -rawWeight : rawWeight;
                            if (signed <= 0.001f) continue;

                            float weighted = Mathf.Clamp(signed * target.multiplier, 0f, 100f);
                            frameAccum.TryGetValue(target.key, out float existing);
                            if (weighted > existing)
                            {
                                frameAccum[target.key] = weighted;
                            }
                        }
                    }
                    else if (rawWeight > 0.001f)
                    {
                        // Pass through if already an ARKit key
                        float clamped = Mathf.Clamp(rawWeight, 0f, 100f);
                        frameAccum.TryGetValue(srcKey, out float existing);
                        if (clamped > existing)
                        {
                            frameAccum[srcKey] = clamped;
                        }
                    }
                }

                // Record keys for all ARKit targets seen so far
                foreach (var kvp in frameAccum)
                {
                    if (!arkitCurves.ContainsKey(kvp.Key))
                    {
                        var newCurve = new AnimationCurve();
                        // Backfill preceding frames with 0 so curves stay aligned
                        for (int prev = 0; prev < f; prev++)
                        {
                            float pt = (prev == frameCount - 1) ? length : (prev / fps);
                            newCurve.AddKey(pt, 0f);
                        }
                        arkitCurves[kvp.Key] = newCurve;
                        arkitNonZero[kvp.Key] = false;
                    }
                }

                foreach (var kvp in arkitCurves)
                {
                    float val = frameAccum.TryGetValue(kvp.Key, out float w) ? w : 0f;
                    if (val > 0.01f) arkitNonZero[kvp.Key] = true;
                    kvp.Value.AddKey(t, val);
                }
            }

            foreach (var kvp in arkitCurves)
            {
                if (!arkitNonZero[kvp.Key]) continue;
                var binding = EditorCurveBinding.FloatCurve(
                    TargetFaceMeshPath,
                    typeof(SkinnedMeshRenderer),
                    "blendShape." + kvp.Key);
                AnimationUtility.SetEditorCurve(dstClip, binding, kvp.Value);
            }

            // Explicitly key remaining mapped ARKit blendshapes at 0 so Animator state
            // transitions cleanly reset facial expressions instead of leaving prior keys stuck.
            foreach (ArkitTarget[] targets in DollToArkitMap.Values)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    string arkitKey = targets[i].key;
                    if (arkitNonZero.TryGetValue(arkitKey, out bool nonZero) && nonZero) continue;
                    arkitNonZero[arkitKey] = true; // prevent duplicate writes for shared targets

                    AnimationCurve zeroCurve = AnimationCurve.Constant(0f, length, 0f);
                    var binding = EditorCurveBinding.FloatCurve(
                        TargetFaceMeshPath,
                        typeof(SkinnedMeshRenderer),
                        "blendShape." + arkitKey);
                    AnimationUtility.SetEditorCurve(dstClip, binding, zeroCurve);
                }
            }
        }
    }
}
#endif
