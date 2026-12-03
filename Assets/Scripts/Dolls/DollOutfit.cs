using System;
using System.Collections.Generic;
using UnityEngine;

namespace Viva.Dolls
{
    /// <summary>
    /// Manages equipped ClothingPresets, custom texture overrides, and per-slot runtime
    /// mesh attachment on a DollInstance without tearing down untouched slots.
    /// </summary>
    [Serializable]
    public class DollOutfit
    {
        public class ClothingOverride
        {
            public Texture2D texture;
            public string cardFilename;

            public ClothingOverride(Texture2D texture, string cardFilename)
            {
                this.texture = texture;
                this.cardFilename = cardFilename;
            }
        }

        private readonly List<ClothingPreset> clothingPieces = new List<ClothingPreset>();
        public readonly Dictionary<ClothingPreset, ClothingOverride> clothingOverrides = new Dictionary<ClothingPreset, ClothingOverride>();
        private readonly Dictionary<ClothingPreset.WearType, List<GameObject>> spawnedBySlot = new Dictionary<ClothingPreset.WearType, List<GameObject>>();
        private readonly Dictionary<ClothingPreset.WearType, (ClothingPreset preset, ClothingOverride over)> appliedSlotState = new Dictionary<ClothingPreset.WearType, (ClothingPreset, ClothingOverride)>();

        private static readonly int MainTexProp = Shader.PropertyToID("_MainTex");
        private static readonly int BaseMapProp = Shader.PropertyToID("_BaseMap");

        public IReadOnlyList<ClothingPreset> ClothingPieces => clothingPieces;

        public static ClothingPreset FindPreset(IReadOnlyList<ClothingPreset> catalog, string pieceName)
        {
            if (catalog == null || string.IsNullOrEmpty(pieceName)) return null;
            string normalized = NormalizePieceName(pieceName);
            for (int i = 0; i < catalog.Count; i++)
            {
                var item = catalog[i];
                if (item != null &&
                    (string.Equals(item.clothingPieceName, pieceName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(item.name, pieceName, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(item.clothingPieceName, normalized, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(item.name, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    return item;
                }
            }
            return null;
        }

        private static string NormalizePieceName(string name)
        {
            string s = name.Trim();
            if (s.EndsWith(" 1", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 2);
            else if (s.Equals("shirt1", StringComparison.OrdinalIgnoreCase)) s = "shirt";
            else if (s.Equals("panty_v4", StringComparison.OrdinalIgnoreCase)) s = "panty";
            return s;
        }

        public static DollOutfit CreateDefault(IReadOnlyList<ClothingPreset> catalog, bool allowNude = false, bool includeSkirt = false)
        {
            var outfit = new DollOutfit();
            if (!allowNude)
            {
                var shirt = FindPreset(catalog, "shirt");
                var panty = FindPreset(catalog, "panty");
                var shoe = FindPreset(catalog, "shoe");
                if (shirt != null) outfit.AdditiveClothingPiece(shirt, null);
                if (panty != null) outfit.AdditiveClothingPiece(panty, null);
                if (shoe != null) outfit.AdditiveClothingPiece(shoe, null);
                if (includeSkirt)
                {
                    var skirt = FindPreset(catalog, "skirt");
                    if (skirt != null) outfit.AdditiveClothingPiece(skirt, null);
                }
            }
            return outfit;
        }

        public void AdditiveClothingPiece(ClothingPreset piece, ClothingOverride clothingOverride)
        {
            if (piece == null) return;
            clothingPieces.Add(piece);
            if (clothingOverride != null)
            {
                clothingOverrides[piece] = clothingOverride;
            }
        }

        public bool RemoveAllClothingPieces(ClothingPreset.WearType wearType)
        {
            bool removed = false;
            for (int i = clothingPieces.Count - 1; i >= 0; i--)
            {
                if (clothingPieces[i] != null && clothingPieces[i].wearType == wearType)
                {
                    clothingOverrides.Remove(clothingPieces[i]);
                    clothingPieces.RemoveAt(i);
                    removed = true;
                }
            }
            return removed;
        }

        public void WearClothingPiece(IReadOnlyList<ClothingPreset> catalog, ClothingPreset clothingPiece, ClothingOverride clothingOverride)
        {
            if (clothingPiece == null)
            {
                Debug.LogError("[DollOutfit] Cannot wear a null ClothingPreset.");
                return;
            }

            switch (clothingPiece.wearType)
            {
                case ClothingPreset.WearType.GROIN:
                    if (RemoveAllClothingPieces(ClothingPreset.WearType.FULL_BODY))
                    {
                        var defaultShirt = FindPreset(catalog, "shirt");
                        if (defaultShirt != null) WearClothingPiece(catalog, defaultShirt, null);
                    }
                    break;
                case ClothingPreset.WearType.TORSO:
                    if (RemoveAllClothingPieces(ClothingPreset.WearType.FULL_BODY))
                    {
                        var defaultPanty = FindPreset(catalog, "panty");
                        if (defaultPanty != null) WearClothingPiece(catalog, defaultPanty, null);
                    }
                    break;
                case ClothingPreset.WearType.FULL_BODY:
                    RemoveAllClothingPieces(ClothingPreset.WearType.GROIN);
                    RemoveAllClothingPieces(ClothingPreset.WearType.TORSO);
                    break;
            }

            bool replaced = false;
            for (int i = 0; i < clothingPieces.Count; i++)
            {
                ClothingPreset candidate = clothingPieces[i];
                if (candidate != null && candidate.wearType == clothingPiece.wearType)
                {
                    clothingPieces[i] = clothingPiece;
                    clothingOverrides.Remove(candidate);
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                clothingPieces.Add(clothingPiece);
            }

            if (clothingOverride != null)
            {
                clothingOverrides[clothingPiece] = clothingOverride;
            }
        }

        public void ClearSpawnedObjects()
        {
            foreach (var list in spawnedBySlot.Values)
            {
                DestroyObjectList(list);
            }
            spawnedBySlot.Clear();
            appliedSlotState.Clear();
        }

        private void ClearSlotObjects(ClothingPreset.WearType slot)
        {
            if (spawnedBySlot.TryGetValue(slot, out var list))
            {
                DestroyObjectList(list);
                spawnedBySlot.Remove(slot);
            }
            appliedSlotState.Remove(slot);
        }

        private static void DestroyObjectList(List<GameObject> list)
        {
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] != null) UnityEngine.Object.Destroy(list[i]);
            }
            list.Clear();
        }

        /// <summary>
        /// Incrementally syncs the doll's equipped clothing: builds and validates new/changed
        /// slots first before removing old slot objects, so a broken piece never leaves the doll nude.
        /// </summary>
        public void ApplyToDoll(DollInstance doll, Material fallbackClothingMaterial = null, bool forceRebuild = false)
        {
            if (doll == null) return;
            doll.AutoResolveReferences();

            if (doll.CurrentOutfit != null && doll.CurrentOutfit != this)
            {
                doll.CurrentOutfit.ClearSpawnedObjects();
                ClearBakedDefaultsForAll(doll);
            }
            if (forceRebuild)
            {
                ClearBakedDefaultsForAll(doll);
                ClearSpawnedObjects();
            }
            doll.CurrentOutfit = this;

            Dictionary<string, Transform> boneMap = BuildBoneMap(doll.bodyArmature);
            Transform rootBone = boneMap.TryGetValue("pelvis", out var pelvis) ? pelvis : doll.bodyArmature;

            // Remove spawned objects for slots no longer in clothingPieces
            var activeSlots = new HashSet<ClothingPreset.WearType>();
            for (int i = 0; i < clothingPieces.Count; i++)
            {
                if (clothingPieces[i] != null) activeSlots.Add(clothingPieces[i].wearType);
            }

            var slotsToClear = new List<ClothingPreset.WearType>();
            foreach (var slot in spawnedBySlot.Keys)
            {
                if (!activeSlots.Contains(slot)) slotsToClear.Add(slot);
            }
            foreach (var slot in slotsToClear)
            {
                ClearSlotObjects(slot);
            }
            if (!activeSlots.Contains(ClothingPreset.WearType.SKIRT))
            {
                ClearBakedDefaultsForSlot(doll, ClothingPreset.WearType.SKIRT);
            }

            for (int i = 0; i < clothingPieces.Count; i++)
            {
                ClothingPreset piece = clothingPieces[i];
                if (piece == null) continue;

                ClothingOverride over = clothingOverrides.TryGetValue(piece, out var o) ? o : null;

                // Skip slots whose runtime-spawned preset + override haven't changed
                if (spawnedBySlot.ContainsKey(piece.wearType) &&
                    appliedSlotState.TryGetValue(piece.wearType, out var prevState) &&
                    prevState.preset == piece &&
                    prevState.over == over)
                {
                    continue;
                }

                // If this slot has no runtime-spawned objects yet, has no custom card override,
                // and the baked default mesh already exists on the doll, keep it untouched.
                if (!forceRebuild &&
                    !spawnedBySlot.ContainsKey(piece.wearType) &&
                    over == null &&
                    IsDefaultPieceName(piece) &&
                    HasBakedDefaultForSlot(doll, piece.wearType))
                {
                    continue;
                }

                // Validate & build the new piece BEFORE destroying the existing slot
                if (!TryBuildPieceObjects(piece, over, doll, boneMap, rootBone, fallbackClothingMaterial, out var builtObjects, out var error))
                {
                    Debug.LogError($"[DollOutfit] Aborting swap for '{piece.clothingPieceName}' ({piece.wearType}) to keep existing clothes: {error}");
                    DestroyObjectList(builtObjects);
                    continue;
                }

                // Swap succeeded: now remove any baked default or previously spawned objects for this slot
                var exclude = new HashSet<GameObject>(builtObjects);
                ClearBakedDefaultsForSlot(doll, piece.wearType, exclude);
                ClearSlotObjects(piece.wearType);
                spawnedBySlot[piece.wearType] = builtObjects;
                appliedSlotState[piece.wearType] = (piece, over);

                string sourceInfo = over != null ? $"card='{over.cardFilename}'" : $"presetMat='{(piece.defaultMaterial != null ? piece.defaultMaterial.name : "fallback")}'";
                Debug.Log($"[DollOutfit] Placed piece '{piece.clothingPieceName}' (wearType={piece.wearType}, prefab='{piece.prefab.name}', {sourceInfo}) onto '{doll.name}'.");
            }
        }

        private static bool TryBuildPieceObjects(
            ClothingPreset piece,
            ClothingOverride over,
            DollInstance doll,
            Dictionary<string, Transform> boneMap,
            Transform rootBone,
            Material fallbackClothingMaterial,
            out List<GameObject> builtObjects,
            out string error)
        {
            builtObjects = new List<GameObject>();
            error = null;

            if (piece.prefab == null)
            {
                error = "ClothingPreset.prefab is null.";
                return false;
            }

            Material matToUse = BuildRuntimeMaterial(piece, over, fallbackClothingMaterial);
            GameObject instance = UnityEngine.Object.Instantiate(piece.prefab);
            instance.name = string.IsNullOrEmpty(piece.clothingPieceName) ? piece.name : piece.clothingPieceName;

            var smrs = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs.Length > 0)
            {
                int validMeshes = 0;
                foreach (var srcSMR in smrs)
                {
                    if (srcSMR == null || srcSMR.sharedMesh == null) continue;

                    GameObject partGo = new GameObject(srcSMR.name);
                    partGo.transform.SetParent(doll.transform, false);
                    partGo.transform.localPosition = srcSMR.transform.localPosition;
                    partGo.transform.localRotation = srcSMR.transform.localRotation;
                    partGo.transform.localScale = srcSMR.transform.localScale;

                    var newSMR = partGo.AddComponent<SkinnedMeshRenderer>();
                    newSMR.bones = MapBones(srcSMR.bones, boneMap, rootBone);
                    if (srcSMR.rootBone != null && boneMap.TryGetValue(srcSMR.rootBone.name, out var mappedRoot))
                    {
                        newSMR.rootBone = mappedRoot;
                    }
                    else
                    {
                        newSMR.rootBone = rootBone;
                    }

                    newSMR.sharedMesh = srcSMR.sharedMesh;
                    newSMR.updateWhenOffscreen = true;
                    newSMR.localBounds = srcSMR.sharedMesh.bounds;
                    newSMR.sharedMaterial = matToUse ?? srcSMR.sharedMaterial;

                    builtObjects.Add(partGo);
                    validMeshes++;
                }

                UnityEngine.Object.Destroy(instance);
                if (validMeshes == 0)
                {
                    error = $"Prefab '{piece.prefab.name}' has no valid SkinnedMeshRenderer mesh.";
                    return false;
                }
                return true;
            }

            var filters = instance.GetComponentsInChildren<MeshFilter>(true);
            bool hasValidFilter = false;
            foreach (var f in filters)
            {
                if (f != null && f.sharedMesh != null)
                {
                    hasValidFilter = true;
                    break;
                }
            }

            if (!hasValidFilter)
            {
                UnityEngine.Object.Destroy(instance);
                error = $"Prefab '{piece.prefab.name}' has no valid MeshFilter or SkinnedMeshRenderer mesh.";
                return false;
            }

            if (piece.wearType == ClothingPreset.WearType.FOOTWEAR && filters.Length >= 2 &&
                boneMap.TryGetValue("foot_r", out var footR) && boneMap.TryGetValue("foot_l", out var footL))
            {
                Transform fbxRight = filters[0].transform;
                Transform fbxLeft = filters[1].transform;
                if (fbxLeft.name.ToLowerInvariant().Contains("_r") || fbxRight.name.ToLowerInvariant().Contains("_l"))
                {
                    (fbxRight, fbxLeft) = (fbxLeft, fbxRight);
                }
                fbxRight.SetParent(footR, false);
                fbxLeft.SetParent(footL, false);
                fbxRight.localPosition = Vector3.zero;
                fbxRight.localRotation = Quaternion.identity;
                fbxRight.localScale = Vector3.one;
                fbxLeft.localPosition = Vector3.zero;
                fbxLeft.localRotation = Quaternion.identity;
                fbxLeft.localScale = Vector3.one;

                if (matToUse != null)
                {
                    if (fbxRight.TryGetComponent<MeshRenderer>(out var rMr)) rMr.sharedMaterial = matToUse;
                    if (fbxLeft.TryGetComponent<MeshRenderer>(out var lMr)) lMr.sharedMaterial = matToUse;
                }
                builtObjects.Add(fbxRight.gameObject);
                builtObjects.Add(fbxLeft.gameObject);
                UnityEngine.Object.Destroy(instance);
                return true;
            }

            Transform parent = ResolveStaticAttachParent(piece.wearType, doll, boneMap);
            instance.transform.SetParent(doll.transform, false);

            if (piece.wearType == ClothingPreset.WearType.SKIRT)
            {
                var mf = instance.GetComponentInChildren<MeshFilter>(true);
                if (mf != null && mf.sharedMesh != null)
                {
                    mf.transform.SetParent(parent, true);
                    if (matToUse != null && mf.TryGetComponent<MeshRenderer>(out var smr))
                    {
                        smr.sharedMaterial = matToUse;
                    }
                    builtObjects.Add(mf.gameObject);
                    if (mf.transform != instance.transform) UnityEngine.Object.Destroy(instance);
                    return true;
                }
            }

            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            if (matToUse != null)
            {
                foreach (var mr in instance.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = matToUse;
                }
            }
            builtObjects.Add(instance);
            return true;
        }

        private static bool IsDefaultPieceName(ClothingPreset piece)
        {
            string n = (string.IsNullOrEmpty(piece.clothingPieceName) ? piece.name : piece.clothingPieceName).ToLowerInvariant();
            return n == "shirt" || n == "panty" || n == "skirt" || n == "shoe";
        }

        private static bool HasBakedDefaultForSlot(DollInstance doll, ClothingPreset.WearType slot)
        {
            string[] names = GetBakedNamesForSlot(slot);
            if (names.Length == 0) return false;
            var renderers = doll.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                string lower = r.gameObject.name.ToLowerInvariant();
                for (int j = 0; j < names.Length; j++)
                {
                    if (lower == names[j]) return true;
                }
            }
            return false;
        }

        private static string[] GetBakedNamesForSlot(ClothingPreset.WearType slot)
        {
            switch (slot)
            {
                case ClothingPreset.WearType.TORSO: return new[] { "shirt" };
                case ClothingPreset.WearType.GROIN: return new[] { "panty" };
                case ClothingPreset.WearType.FULL_BODY: return new[] { "shirt", "panty" };
                case ClothingPreset.WearType.SKIRT: return new[] { "skirt" };
                case ClothingPreset.WearType.FOOTWEAR: return new[] { "shoe", "shoe_l", "shoe_r", "shoe1_l", "shoe1_r" };
                default: return Array.Empty<string>();
            }
        }

        private static void ClearBakedDefaultsForAll(DollInstance doll)
        {
            DestroyNamedChildren(doll, new[] { "shirt", "panty", "skirt", "shoe", "shoe_l", "shoe_r", "shoe1_l", "shoe1_r" }, null);
        }

        private static void ClearBakedDefaultsForSlot(DollInstance doll, ClothingPreset.WearType slot, HashSet<GameObject> exclude = null)
        {
            string[] names = GetBakedNamesForSlot(slot);
            if (names.Length > 0) DestroyNamedChildren(doll, names, exclude);
        }

        private static void DestroyNamedChildren(DollInstance doll, string[] targetNames, HashSet<GameObject> exclude)
        {
            var renderers = doll.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (exclude != null && exclude.Contains(r.gameObject)) continue;
                string lower = r.gameObject.name.ToLowerInvariant();
                for (int j = 0; j < targetNames.Length; j++)
                {
                    if (lower == targetNames[j])
                    {
                        UnityEngine.Object.Destroy(r.gameObject);
                        break;
                    }
                }
            }
        }

        private static Material BuildRuntimeMaterial(ClothingPreset piece, ClothingOverride over, Material fallback)
        {
            Material baseMat = piece.defaultMaterial != null ? piece.defaultMaterial : fallback;
            if (over == null || over.texture == null)
            {
                return baseMat;
            }

            Material mat = baseMat != null
                ? new Material(baseMat)
                : new Material(Shader.Find("lilToon") ?? Shader.Find("Universal Render Pipeline/Lit"));
            if (mat.HasProperty(MainTexProp)) mat.SetTexture(MainTexProp, over.texture);
            if (mat.HasProperty(BaseMapProp)) mat.SetTexture(BaseMapProp, over.texture);

            // Clothing cards encode transparent pixels as Alpha=0 (with B=255), so enable Cutout
            if (mat.shader != null && mat.shader.name.Contains("lilToon"))
            {
                Shader cutoutShader = Shader.Find("Hidden/lilToonCutout");
                if (cutoutShader != null) mat.shader = cutoutShader;
                if (mat.HasProperty("_TransparentMode")) mat.SetFloat("_TransparentMode", 1f);
                if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.5f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            else
            {
                if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.5f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            return mat;
        }

        private static Transform ResolveStaticAttachParent(ClothingPreset.WearType wearType, DollInstance doll, Dictionary<string, Transform> boneMap)
        {
            switch (wearType)
            {
                case ClothingPreset.WearType.HEAD_ACCESSORY:
                case ClothingPreset.WearType.FACEWEAR:
                    return doll.headBone != null ? doll.headBone : doll.transform;
                case ClothingPreset.WearType.SKIRT:
                    return boneMap.TryGetValue("spine1", out var spine1) ? spine1 : doll.transform;
                case ClothingPreset.WearType.FOOTWEAR:
                    return boneMap.TryGetValue("foot_l", out var footL) ? footL : doll.transform;
                default:
                    return boneMap.TryGetValue("spine1", out var s1) ? s1 : doll.transform;
            }
        }

        private static Dictionary<string, Transform> BuildBoneMap(Transform armature)
        {
            var map = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            if (armature == null) return map;
            foreach (Transform t in armature.GetComponentsInChildren<Transform>(true))
            {
                if (!map.ContainsKey(t.name))
                {
                    map.Add(t.name, t);
                }
            }
            return map;
        }

        private static Transform[] MapBones(Transform[] sourceBones, Dictionary<string, Transform> boneMap, Transform fallbackRoot)
        {
            if (sourceBones == null) return Array.Empty<Transform>();
            var mapped = new Transform[sourceBones.Length];
            for (int i = 0; i < sourceBones.Length; i++)
            {
                Transform src = sourceBones[i];
                if (src != null && boneMap.TryGetValue(src.name, out var target))
                {
                    mapped[i] = target;
                }
                else
                {
                    mapped[i] = fallbackRoot;
                }
            }
            return mapped;
        }
    }
}
