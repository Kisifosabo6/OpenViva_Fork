using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Translates canonical Doll/Default facial shape keys and expressions into
/// the target character's available blendshapes (Doll, VRoid Fcl_*, ARKit 52, or keyword fallback)
/// without modifying the underlying .viva model or its shape keys.
/// </summary>
public class BlendshapeTranslator : MonoBehaviour
{
    [Serializable]
    public struct TargetMapping
    {
        public string targetShapeKey;
        public float multiplier;

        public TargetMapping(string targetShapeKey, float multiplier = 1f)
        {
            this.targetShapeKey = targetShapeKey;
            this.multiplier = multiplier;
        }
    }

    [Header("Procedural Blinking")]
    public bool enableBlinking = true;
    public float minBlinkInterval = 2.5f;
    public float maxBlinkInterval = 5.5f;
    public float blinkCloseSpeed = 18f;
    public float blinkOpenSpeed = 12f;

    [Header("Debug")]
    public bool debugLogBlendshapes = false;

    private static readonly string[] CanonicalSourceKeys =
    {
        // 33 Canonical Doll / Default keys
        "jawDown", "platysma", "centerLip",
        "madEyebrow_r", "madEyebrow_l", "sadEyebrow_r", "sadEyebrow_l",
        "madEye_r", "madEye_l", "lowerEyelid_r", "lowerEyelid_l",
        "upperEyelid_r", "upperEyelid_l", "smile_r", "smile_l",
        "upperLip_r", "upperLip_l", "lowerLip_r", "lowerLip_l",
        "frown_r", "frown_l", "pupilShrink",
        "happyClosedEyelids", "happyClosedEyelid_l", "happyClosedEyelid_r",
        "cheek_l", "cheek_r", "puckerLips",
        "ANIM_EYE_RIGHT_l", "ANIM_EYE_RIGHT_r", "ANIM_EYE_UP_r", "ANIM_EYE_UP_l",
        "showBotTeeth",

        // 52 ARKit / NEB 2.0 keys (1:1 pass-through on NEB, downward fallback on Dolls/VRoid/VRC)
        "eyeBlinkLeft", "eyeLookDownLeft", "eyeLookInLeft", "eyeLookOutLeft", "eyeLookUpLeft",
        "eyeSquintLeft", "eyeWideLeft",
        "eyeBlinkRight", "eyeLookDownRight", "eyeLookInRight", "eyeLookOutRight", "eyeLookUpRight",
        "eyeSquintRight", "eyeWideRight",
        "jawForward", "jawLeft", "jawRight", "jawOpen",
        "mouthClose", "mouthFunnel", "mouthPucker", "mouthLeft", "mouthRight",
        "mouthSmileLeft", "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight",
        "mouthDimpleLeft", "mouthDimpleRight", "mouthStretchLeft", "mouthStretchRight",
        "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
        "mouthPressLeft", "mouthPressRight", "mouthLowerDownLeft", "mouthLowerDownRight",
        "mouthUpperUpLeft", "mouthUpperUpRight",
        "browDownLeft", "browDownRight", "browInnerUp", "browOuterUpLeft", "browOuterUpRight",
        "cheekPuff", "cheekSquintLeft", "cheekSquintRight",
        "noseSneerLeft", "noseSneerRight", "tongueOut",

        // NEB hybrid / VRoid Fcl_* keys used in native NEB .anim clips
        "Fcl_MTH_Large", "Fcl_MTH_Small", "Fcl_MTH_Sorrow", "Fcl_MTH_U",
        "Fcl_BRW_Angry_L", "Fcl_BRW_Angry_R", "Fcl_BRW_Sorrow",
        "Fcl_EYE_Angry L", "Fcl_EYE_Angry R", "Fcl_EYE_Joy",
        "eyeSquint_LowerUp_L", "eyeSquint_LowerUp_R", "Eye_Iris_Shrink"
    };

    private readonly List<(SkinnedMeshRenderer renderer, Dictionary<string, int> nameToIndex, int meshBlendShapeCount)> _renderers = new();
    private readonly Dictionary<string, float> _sourceWeights = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TargetMapping[]> _translationTable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(SkinnedMeshRenderer, int), float> _accumulatedWeights = new();

    private SkinnedMeshRenderer _proxyRenderer;
    private SkinnedMeshRenderer _faceProxyRenderer;
    private SkinnedMeshRenderer _proxyOverride;
    private SkinnedMeshRenderer _secondaryProxyOverride;
    private float _nextBlinkTime;
    private bool _isBlinking;
    private bool _blinkClosing;
    private float _blinkWeight;

    private void Awake()
    {
        InitializeRenderers();
        BuildTranslationTable();
        SetupAnimationProxy();
        _nextBlinkTime = Time.time + UnityEngine.Random.Range(minBlinkInterval, maxBlinkInterval);
    }

    /// <summary>
    /// Re-scans child SkinnedMeshRenderers and rebuilds the translation table.
    /// </summary>
    public void RefreshMappings()
    {
        InitializeRenderers();
        BuildTranslationTable();
        if (_renderers.Count == 0)
        {
            Debug.LogWarning($"[BlendshapeTranslator] RefreshMappings on '{name}': 0 SkinnedMeshRenderers with blendshapes found!");
        }
        else
        {
            var rNames = new List<string>(_renderers.Count);
            foreach (var r in _renderers)
            {
                rNames.Add($"{r.renderer.name}({r.meshBlendShapeCount})");
            }
            Debug.Log($"[BlendshapeTranslator] RefreshMappings on '{name}': renderers=[{string.Join(", ", rNames)}], mappedKeys={_translationTable.Count}");
        }
    }

    /// <summary>
    /// Sets a Doll/Default source shape key weight (0..100).
    /// </summary>
    public void SetSourceWeight(string sourceKey, float weight)
    {
        if (string.IsNullOrEmpty(sourceKey)) return;
        if (weight <= 0.001f)
        {
            _sourceWeights.Remove(sourceKey);
        }
        else
        {
            _sourceWeights[sourceKey] = Mathf.Clamp(weight, 0f, 100f);
        }
    }

    /// <summary>
    /// Clears all active source shape key weights.
    /// </summary>
    public void ClearSourceWeights()
    {
        _sourceWeights.Clear();
    }

    /// <summary>
    /// Convenience helper to set mouth openness (0..100) using the canonical jawDown key.
    /// </summary>
    public void SetMouthOpen(float weight)
    {
        SetSourceWeight("jawDown", weight);
    }

    /// <summary>
    /// Convenience helper to apply a high-level expression ("happy", "joy", "angry", "sorrow", "surprised", "fun", "neutral").
    /// </summary>
    public void SetExpression(string expressionName, float weight = 100f)
    {
        ClearSourceWeights();
        if (string.IsNullOrEmpty(expressionName) || expressionName.Equals("neutral", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        switch (expressionName.ToLowerInvariant())
        {
            case "happy":
            case "fun":
                SetSourceWeight("smile_l", weight);
                SetSourceWeight("smile_r", weight);
                break;
            case "joy":
                SetSourceWeight("smile_l", weight);
                SetSourceWeight("smile_r", weight);
                SetSourceWeight("happyClosedEyelid_l", weight);
                SetSourceWeight("happyClosedEyelid_r", weight);
                break;
            case "angry":
            case "mad":
                SetSourceWeight("madEyebrow_l", weight);
                SetSourceWeight("madEyebrow_r", weight);
                SetSourceWeight("madEye_l", weight);
                SetSourceWeight("madEye_r", weight);
                SetSourceWeight("frown_l", weight * 0.6f);
                SetSourceWeight("frown_r", weight * 0.6f);
                break;
            case "sorrow":
            case "sad":
                SetSourceWeight("sadEyebrow_l", weight);
                SetSourceWeight("sadEyebrow_r", weight);
                SetSourceWeight("frown_l", weight);
                SetSourceWeight("frown_r", weight);
                break;
            case "surprised":
                SetSourceWeight("pupilShrink", weight);
                SetSourceWeight("jawDown", weight * 0.45f);
                break;
        }
    }

    public void TriggerBlink()
    {
        _isBlinking = true;
        _blinkClosing = true;
    }

    public void SetProxyOverride(SkinnedMeshRenderer proxy)
    {
        _proxyOverride = proxy;
    }

    /// <summary>
    /// Sets a higher-priority secondary proxy (e.g. from the Face Animation Tester) whose non-zero
    /// shape keys override the primary proxy while letting unanimated keys mix through.
    /// </summary>
    public void SetSecondaryProxyOverride(SkinnedMeshRenderer proxy)
    {
        _secondaryProxyOverride = proxy;
    }

    private float GetCombinedProxyWeight(int canonicalIndex, SkinnedMeshRenderer baseProxy)
    {
        float w = baseProxy != null ? baseProxy.GetBlendShapeWeight(canonicalIndex) : 0f;
        if (_proxyOverride == null && _faceProxyRenderer != null)
        {
            float faceW = _faceProxyRenderer.GetBlendShapeWeight(canonicalIndex);
            if (Mathf.Abs(faceW) > Mathf.Abs(w)) w = faceW;
        }
        if (_secondaryProxyOverride != null)
        {
            float sec = _secondaryProxyOverride.GetBlendShapeWeight(canonicalIndex);
            if (Mathf.Abs(sec) > 0.01f) w = sec;
        }
        return w;
    }

    public string GetActiveSourceSummary()
    {
        SkinnedMeshRenderer activeProxy = _proxyOverride != null ? _proxyOverride : _proxyRenderer;
        var parts = new List<string>();
        if (activeProxy != null || _faceProxyRenderer != null || _secondaryProxyOverride != null)
        {
            for (int i = 0; i < CanonicalSourceKeys.Length; i++)
            {
                float w = GetCombinedProxyWeight(i, activeProxy);
                if (Mathf.Abs(w) > 0.5f) parts.Add($"{CanonicalSourceKeys[i]}:{w:F0}");
            }
        }
        foreach (var kvp in _sourceWeights)
        {
            if (Mathf.Abs(kvp.Value) > 0.5f) parts.Add($"{kvp.Key}:{kvp.Value:F0}");
        }
        return parts.Count > 0 ? string.Join(", ", parts) : "None";
    }

    private void LateUpdate()
    {
        if (HasRendererMeshChanged())
        {
            RefreshMappings();
        }
        if (_renderers.Count == 0) return;

        UpdateProceduralBlink();
        ApplyTranslatedWeights();
    }

    private bool HasRendererMeshChanged()
    {
        if (_renderers.Count == 0)
        {
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && smr != _proxyRenderer && smr != _faceProxyRenderer && smr.sharedMesh != null &&
                    smr.sharedMesh.blendShapeCount > 0 && smr.sharedMesh.name != "BlendshapeProxyMesh")
                {
                    return true;
                }
            }
            return false;
        }
        foreach (var entry in _renderers)
        {
            if (entry.renderer == null || entry.renderer.sharedMesh == null ||
                entry.renderer.sharedMesh.blendShapeCount != entry.meshBlendShapeCount)
            {
                return true;
            }
        }
        return false;
    }

    private void UpdateProceduralBlink()
    {
        if (!enableBlinking)
        {
            _blinkWeight = 0f;
            _isBlinking = false;
            return;
        }

        if (!_isBlinking && Time.time >= _nextBlinkTime)
        {
            _isBlinking = true;
            _blinkClosing = true;
        }

        if (_isBlinking)
        {
            if (_blinkClosing)
            {
                _blinkWeight = Mathf.MoveTowards(_blinkWeight, 100f, blinkCloseSpeed * 100f * Time.deltaTime);
                if (_blinkWeight >= 99.5f)
                {
                    _blinkWeight = 100f;
                    _blinkClosing = false;
                }
            }
            else
            {
                _blinkWeight = Mathf.MoveTowards(_blinkWeight, 0f, blinkOpenSpeed * 100f * Time.deltaTime);
                if (_blinkWeight <= 0.5f)
                {
                    _blinkWeight = 0f;
                    _isBlinking = false;
                    _nextBlinkTime = Time.time + UnityEngine.Random.Range(minBlinkInterval, maxBlinkInterval);
                }
            }
        }
    }

    private void ApplyTranslatedWeights()
    {
        _accumulatedWeights.Clear();

        // Accumulate translated source shape keys (explicit API + Animator-driven or isolated proxy)
        float happyL = GetActiveSourceWeight("happyClosedEyelids");
        happyL = Mathf.Max(happyL, GetActiveSourceWeight("happyClosedEyelid_l"));
        float happyR = GetActiveSourceWeight("happyClosedEyelids");
        happyR = Mathf.Max(happyR, GetActiveSourceWeight("happyClosedEyelid_r"));
        float happySuppressL = 1f - Mathf.Clamp01(happyL / 100f);
        float happySuppressR = 1f - Mathf.Clamp01(happyR / 100f);

        SkinnedMeshRenderer activeProxy = _proxyOverride != null ? _proxyOverride : _proxyRenderer;
        bool hasAnyProxy = activeProxy != null || _faceProxyRenderer != null || _secondaryProxyOverride != null;
        if (hasAnyProxy)
        {
            for (int i = 0; i < CanonicalSourceKeys.Length; i++)
            {
                string key = CanonicalSourceKeys[i];
                float proxyWeight = GetCombinedProxyWeight(i, activeProxy);
                if (Mathf.Abs(proxyWeight) <= 0.01f) continue;

                proxyWeight = ApplyEyelidSuppression(key, proxyWeight, happySuppressL, happySuppressR);
                if (Mathf.Abs(proxyWeight) > 0.01f && _translationTable.TryGetValue(key, out var proxyTargets))
                {
                    AccumulateTargets(proxyTargets, proxyWeight);
                }
            }
        }

        foreach (var kvp in _sourceWeights)
        {
            float w = ApplyEyelidSuppression(kvp.Key, kvp.Value, happySuppressL, happySuppressR);
            if (Mathf.Abs(w) > 0.01f && _translationTable.TryGetValue(kvp.Key, out var targets))
            {
                AccumulateTargets(targets, w);
            }
        }

        // Add procedural blink on top unless eyelids are already driven (explicitly or via proxy Animator)
        if (_blinkWeight > 0.01f)
        {
            bool drivenL = GetActiveSourceWeight("upperEyelid_l") >= 1f || GetActiveSourceWeight("eyeBlinkLeft") >= 1f;
            bool drivenR = GetActiveSourceWeight("upperEyelid_r") >= 1f || GetActiveSourceWeight("eyeBlinkRight") >= 1f;
            if (!drivenL && happyL < 1f && _translationTable.TryGetValue("upperEyelid_l", out var blinkL))
            {
                AccumulateTargets(blinkL, _blinkWeight);
            }
            if (!drivenR && happyR < 1f && _translationTable.TryGetValue("upperEyelid_r", out var blinkR))
            {
                AccumulateTargets(blinkR, _blinkWeight);
            }
        }

        // If this is a native NEB/ARKit character with no active proxy override or explicit source weights,
        // preserve Animator-driven blendshapes and only apply procedural blink when active.
        bool isNativeArkitDirectMode = _proxyOverride == null && _secondaryProxyOverride == null &&
                                       _faceProxyRenderer == null && _sourceWeights.Count == 0 &&
                                       HasShapeKey("jawOpen") && HasShapeKey("eyeBlinkLeft");

        // Apply all mapped blendshape indices (resetting unreferenced mapped indices to 0 when translating)
        foreach (var entry in _renderers)
        {
            if (isNativeArkitDirectMode)
            {
                foreach (var kvp in _accumulatedWeights)
                {
                    if (kvp.Key.Item1 == entry.renderer)
                    {
                        entry.renderer.SetBlendShapeWeight(kvp.Key.Item2, Mathf.Clamp(kvp.Value, -100f, 100f));
                    }
                }
                continue;
            }

            foreach (var mapped in _translationTable.Values)
            {
                for (int i = 0; i < mapped.Length; i++)
                {
                    if (entry.nameToIndex.TryGetValue(mapped[i].targetShapeKey, out int idx))
                    {
                        float val = _accumulatedWeights.TryGetValue((entry.renderer, idx), out float w) ? Mathf.Clamp(w, -100f, 100f) : 0f;
                        entry.renderer.SetBlendShapeWeight(idx, val);
                    }
                }
            }
        }
    }

    private float GetActiveSourceWeight(string key)
    {
        float w = 0f;
        if (_sourceWeights.TryGetValue(key, out float explicitW)) w = Mathf.Max(w, explicitW);
        SkinnedMeshRenderer activeProxy = _proxyOverride != null ? _proxyOverride : _proxyRenderer;
        if (activeProxy != null || _faceProxyRenderer != null || _secondaryProxyOverride != null)
        {
            int idx = Array.IndexOf(CanonicalSourceKeys, key);
            if (idx >= 0) w = Mathf.Max(w, GetCombinedProxyWeight(idx, activeProxy));
        }
        return w;
    }

    private static float ApplyEyelidSuppression(string key, float weight, float suppressL, float suppressR)
    {
        if (key.Equals("upperEyelid_l", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("lowerEyelid_l", StringComparison.OrdinalIgnoreCase))
        {
            return weight * suppressL;
        }
        if (key.Equals("upperEyelid_r", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("lowerEyelid_r", StringComparison.OrdinalIgnoreCase))
        {
            return weight * suppressR;
        }
        return weight;
    }

    private void AccumulateTargets(TargetMapping[] targets, float sourceWeight)
    {
        for (int i = 0; i < targets.Length; i++)
        {
            TargetMapping t = targets[i];
            foreach (var entry in _renderers)
            {
                if (entry.nameToIndex.TryGetValue(t.targetShapeKey, out int idx))
                {
                    var key = (entry.renderer, idx);
                    _accumulatedWeights.TryGetValue(key, out float current);
                    float candidate = sourceWeight * t.multiplier;
                    if (Mathf.Abs(candidate) > Mathf.Abs(current))
                    {
                        _accumulatedWeights[key] = candidate;
                    }
                }
            }
        }
    }

    private void InitializeRenderers()
    {
        _renderers.Clear();
        foreach (SkinnedMeshRenderer smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == _proxyRenderer || smr == _faceProxyRenderer) continue;
            if (smr.sharedMesh == null || smr.sharedMesh.blendShapeCount == 0) continue;
            if (smr.sharedMesh.name == "BlendshapeProxyMesh") continue;

            var dict = new Dictionary<string, int>(smr.sharedMesh.blendShapeCount, StringComparer.OrdinalIgnoreCase);
            var names = new List<string>(smr.sharedMesh.blendShapeCount);
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
            {
                string bsName = smr.sharedMesh.GetBlendShapeName(i);
                names.Add(bsName);
                if (!dict.ContainsKey(bsName))
                {
                    dict[bsName] = i;
                }
            }
            _renderers.Add((smr, dict, smr.sharedMesh.blendShapeCount));
            if (debugLogBlendshapes)
            {
                Debug.Log($"[BlendshapeTranslator] {smr.name} ({names.Count}): {string.Join(", ", names)}");
            }
        }
    }

    /// <summary>
    /// Creates hidden proxy SkinnedMeshRenderers ("body" for Doll clips, "Face" for NEB clips)
    /// under the Animator root so Unity's Animator writes blendshape curves to them for live translation.
    /// </summary>
    private void SetupAnimationProxy()
    {
        Animator anim = GetComponentInChildren<Animator>(true);
        Transform animRoot = anim != null ? anim.transform : transform;

        if ((!HasShapeKey("jawDown") || !HasShapeKey("upperEyelid_l")) && animRoot.Find("body") == null)
        {
            _proxyRenderer = CreateProxyRenderer(animRoot, "body");
        }

        if ((!HasShapeKey("jawOpen") || !HasShapeKey("eyeBlinkLeft")) && animRoot.Find("Face") == null)
        {
            _faceProxyRenderer = CreateProxyRenderer(animRoot, "Face");
        }
    }

    /// <summary>
    /// Creates a hidden SkinnedMeshRenderer with all canonical Doll + ARKit shape keys.
    /// </summary>
    public static SkinnedMeshRenderer CreateProxyRenderer(Transform parent, string objectName = "body")
    {
        GameObject proxyGo = new(objectName);
        proxyGo.transform.SetParent(parent, false);
        proxyGo.hideFlags = HideFlags.HideInHierarchy;

        Mesh proxyMesh = new() { name = "BlendshapeProxyMesh" };
        proxyMesh.vertices = new[] { Vector3.zero, Vector3.zero, Vector3.zero };
        proxyMesh.triangles = new[] { 0, 1, 2 };
        Vector3[] zeroDeltas = new Vector3[3];
        for (int i = 0; i < CanonicalSourceKeys.Length; i++)
        {
            proxyMesh.AddBlendShapeFrame(CanonicalSourceKeys[i], 100f, zeroDeltas, null, null);
        }

        SkinnedMeshRenderer smr = proxyGo.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = proxyMesh;
        smr.enabled = false;
        return smr;
    }

    private bool HasShapeKey(string name)
    {
        foreach (var entry in _renderers)
        {
            if (entry.nameToIndex.ContainsKey(name)) return true;
        }
        return false;
    }

    private string FindFirstShapeKey(params string[] candidates)
    {
        for (int i = 0; i < candidates.Length; i++)
        {
            if (HasShapeKey(candidates[i])) return candidates[i];
        }
        return null;
    }

    private string FindShapeKeyByKeyword(params string[] keywords)
    {
        foreach (var entry in _renderers)
        {
            foreach (var kvp in entry.nameToIndex)
            {
                string lower = kvp.Key.ToLowerInvariant();
                for (int i = 0; i < keywords.Length; i++)
                {
                    if (lower.Contains(keywords[i])) return kvp.Key;
                }
            }
        }
        return null;
    }

    private void RegisterFirstAvailable(string sourceKey, params TargetMapping[][] candidateGroups)
    {
        foreach (var group in candidateGroups)
        {
            bool allPresent = true;
            for (int i = 0; i < group.Length; i++)
            {
                if (!HasShapeKey(group[i].targetShapeKey))
                {
                    allPresent = false;
                    break;
                }
            }
            if (allPresent)
            {
                _translationTable[sourceKey] = group;
                return;
            }
        }
    }

    private void RegisterKeywordFallback(string sourceKey, float multiplier, params string[] keywords)
    {
        if (_translationTable.ContainsKey(sourceKey)) return;
        string match = FindShapeKeyByKeyword(keywords);
        if (match != null)
        {
            _translationTable[sourceKey] = new[] { new TargetMapping(match, multiplier) };
        }
    }

    private void BuildTranslationTable()
    {
        _translationTable.Clear();

        // Eyelids / Blinking
        RegisterFirstAvailable("upperEyelid_l",
            new[] { new TargetMapping("upperEyelid_l", 1f) },
            new[] { new TargetMapping("eyeBlinkLeft", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.5f) },
            new[] { new TargetMapping("blinkLeft", 1f) },
            new[] { new TargetMapping("Blink_L", 1f) },
            new[] { new TargetMapping("Wink_L", 1f) },
            new[] { new TargetMapping("blink", 0.5f) },
            new[] { new TargetMapping("vrc.blink", 0.5f) });

        RegisterFirstAvailable("upperEyelid_r",
            new[] { new TargetMapping("upperEyelid_r", 1f) },
            new[] { new TargetMapping("eyeBlinkRight", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.5f) },
            new[] { new TargetMapping("blinkRight", 1f) },
            new[] { new TargetMapping("Blink_R", 1f) },
            new[] { new TargetMapping("Wink_R", 1f) },
            new[] { new TargetMapping("blink", 0.5f) },
            new[] { new TargetMapping("vrc.blink", 0.5f) });

        RegisterFirstAvailable("lowerEyelid_l",
            new[] { new TargetMapping("lowerEyelid_l", 1f) },
            new[] { new TargetMapping("eyeSquintLeft", 0.35f) },
            new[] { new TargetMapping("Fcl_EYE_Close_L", 0.5f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.25f) });

        RegisterFirstAvailable("lowerEyelid_r",
            new[] { new TargetMapping("lowerEyelid_r", 1f) },
            new[] { new TargetMapping("eyeSquintRight", 0.35f) },
            new[] { new TargetMapping("Fcl_EYE_Close_R", 0.5f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.25f) });

        // Fallback keyword blink if none of the standard blink keys matched
        if (!_translationTable.ContainsKey("upperEyelid_l"))
        {
            string fallbackBlink = FindShapeKeyByKeyword("eyelid", "blink", "wink", "close");
            if (fallbackBlink != null)
            {
                _translationTable["upperEyelid_l"] = new[] { new TargetMapping(fallbackBlink, 0.5f) };
                _translationTable["upperEyelid_r"] = new[] { new TargetMapping(fallbackBlink, 0.5f) };
            }
        }

        // Happy eyes
        RegisterFirstAvailable("happyClosedEyelids",
            new[] { new TargetMapping("happyClosedEyelids", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Joy", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Joy_L", 1f), new TargetMapping("Fcl_EYE_Joy_R", 1f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 1f) },
            new[] { new TargetMapping("Joy", 1f) },
            new[] { new TargetMapping("Happy", 1f) },
            new[] { new TargetMapping("eyeBlinkLeft", 0.7f), new TargetMapping("eyeBlinkRight", 0.7f), new TargetMapping("cheekSquintLeft", 0.6f), new TargetMapping("cheekSquintRight", 0.6f) });

        RegisterFirstAvailable("happyClosedEyelid_l",
            new[] { new TargetMapping("happyClosedEyelid_l", 1f) },
            new[] { new TargetMapping("happyClosedEyelids", 0.5f) },
            new[] { new TargetMapping("Fcl_EYE_Joy_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Joy", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.5f) },
            new[] { new TargetMapping("Joy", 0.5f) },
            new[] { new TargetMapping("Happy", 0.5f) },
            new[] { new TargetMapping("eyeBlinkLeft", 0.7f), new TargetMapping("cheekSquintLeft", 0.6f) });

        RegisterFirstAvailable("happyClosedEyelid_r",
            new[] { new TargetMapping("happyClosedEyelid_r", 1f) },
            new[] { new TargetMapping("happyClosedEyelids", 0.5f) },
            new[] { new TargetMapping("Fcl_EYE_Joy_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Joy", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.5f) },
            new[] { new TargetMapping("Joy", 0.5f) },
            new[] { new TargetMapping("Happy", 0.5f) },
            new[] { new TargetMapping("eyeBlinkRight", 0.7f), new TargetMapping("cheekSquintRight", 0.6f) });

        // Angry / Sad eyes & brows
        RegisterFirstAvailable("madEye_l",
            new[] { new TargetMapping("madEye_l", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) },
            new[] { new TargetMapping("eyeSquintLeft", 0.8f) });

        RegisterFirstAvailable("madEye_r",
            new[] { new TargetMapping("madEye_r", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) },
            new[] { new TargetMapping("eyeSquintRight", 0.8f) });

        RegisterFirstAvailable("madEyebrow_l",
            new[] { new TargetMapping("madEyebrow_l", 1f) },
            new[] { new TargetMapping("browDownLeft", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry_L", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) });

        RegisterFirstAvailable("madEyebrow_r",
            new[] { new TargetMapping("madEyebrow_r", 1f) },
            new[] { new TargetMapping("browDownRight", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry_R", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) });

        RegisterFirstAvailable("sadEyebrow_l",
            new[] { new TargetMapping("sadEyebrow_l", 1f) },
            new[] { new TargetMapping("browInnerUp_L", 1f) },
            new[] { new TargetMapping("browInnerUp", 0.5f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow_L", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Sorrow", 0.5f) },
            new[] { new TargetMapping("Sorrow", 0.5f) },
            new[] { new TargetMapping("Sad", 0.5f) });

        RegisterFirstAvailable("sadEyebrow_r",
            new[] { new TargetMapping("sadEyebrow_r", 1f) },
            new[] { new TargetMapping("browInnerUp_R", 1f) },
            new[] { new TargetMapping("browInnerUp", 0.5f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow_R", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Sorrow", 0.5f) },
            new[] { new TargetMapping("Sorrow", 0.5f) },
            new[] { new TargetMapping("Sad", 0.5f) });

        // Mouth / Lips / Jaw
        RegisterFirstAvailable("jawDown",
            new[] { new TargetMapping("jawDown", 1f) },
            new[] { new TargetMapping("jawOpen", 1f) },
            new[] { new TargetMapping("Fcl_MTH_A", 1f) },
            new[] { new TargetMapping("aa", 1f) },
            new[] { new TargetMapping("A", 1f) },
            new[] { new TargetMapping("vrc.v_aa", 1f) },
            new[] { new TargetMapping("MouthOpen", 1f) });

        RegisterFirstAvailable("platysma",
            new[] { new TargetMapping("platysma", 1f) },
            new[] { new TargetMapping("jawOpen", 0.35f), new TargetMapping("mouthStretchLeft", 0.3f), new TargetMapping("mouthStretchRight", 0.3f) },
            new[] { new TargetMapping("Fcl_MTH_A", 0.35f) });

        RegisterFirstAvailable("smile_l",
            new[] { new TargetMapping("smile_l", 1f) },
            new[] { new TargetMapping("mouthSmileLeft", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Fun", 0.5f), new TargetMapping("Fcl_BRW_Fun", 0.25f) },
            new[] { new TargetMapping("Fcl_ALL_Fun", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Up", 0.5f) },
            new[] { new TargetMapping("happy", 0.5f) },
            new[] { new TargetMapping("smile", 0.5f) },
            new[] { new TargetMapping("Fun", 0.5f) });

        RegisterFirstAvailable("smile_r",
            new[] { new TargetMapping("smile_r", 1f) },
            new[] { new TargetMapping("mouthSmileRight", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Fun", 0.5f), new TargetMapping("Fcl_BRW_Fun", 0.25f) },
            new[] { new TargetMapping("Fcl_ALL_Fun", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Up", 0.5f) },
            new[] { new TargetMapping("happy", 0.5f) },
            new[] { new TargetMapping("smile", 0.5f) },
            new[] { new TargetMapping("Fun", 0.5f) });

        RegisterFirstAvailable("upperLip_l",
            new[] { new TargetMapping("upperLip_l", 1f) },
            new[] { new TargetMapping("mouthUpperUpLeft", 1f) });

        RegisterFirstAvailable("upperLip_r",
            new[] { new TargetMapping("upperLip_r", 1f) },
            new[] { new TargetMapping("mouthUpperUpRight", 1f) });

        RegisterFirstAvailable("lowerLip_l",
            new[] { new TargetMapping("lowerLip_l", 1f) },
            new[] { new TargetMapping("mouthLowerDownLeft", 1f) });

        RegisterFirstAvailable("lowerLip_r",
            new[] { new TargetMapping("lowerLip_r", 1f) },
            new[] { new TargetMapping("mouthLowerDownRight", 1f) });

        RegisterFirstAvailable("frown_l",
            new[] { new TargetMapping("frown_l", 1f) },
            new[] { new TargetMapping("mouthFrownLeft", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Down", 0.5f) },
            new[] { new TargetMapping("sad", 0.5f) },
            new[] { new TargetMapping("sorrow", 0.5f) });

        RegisterFirstAvailable("frown_r",
            new[] { new TargetMapping("frown_r", 1f) },
            new[] { new TargetMapping("mouthFrownRight", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Sorrow", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Down", 0.5f) },
            new[] { new TargetMapping("sad", 0.5f) },
            new[] { new TargetMapping("sorrow", 0.5f) });

        RegisterFirstAvailable("puckerLips",
            new[] { new TargetMapping("puckerLips", 1f) },
            new[] { new TargetMapping("mouthPucker", 1f) },
            new[] { new TargetMapping("Fcl_MTH_U", 0.85f), new TargetMapping("Fcl_MTH_Small", 0.25f) },
            new[] { new TargetMapping("Fcl_MTH_U", 0.85f) },
            new[] { new TargetMapping("ou", 1f) },
            new[] { new TargetMapping("U", 1f) },
            new[] { new TargetMapping("vrc.v_ou", 1f) });

        RegisterFirstAvailable("centerLip",
            new[] { new TargetMapping("centerLip", 1f) },
            new[] { new TargetMapping("mouthFunnel", 0.6f) },
            new[] { new TargetMapping("Fcl_MTH_O", 0.6f) },
            new[] { new TargetMapping("oh", 0.6f) },
            new[] { new TargetMapping("O", 0.6f) },
            new[] { new TargetMapping("vrc.v_oh", 0.6f) });

        RegisterFirstAvailable("cheek_l",
            new[] { new TargetMapping("cheek_l", 1f) },
            new[] { new TargetMapping("cheekPuff", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Joy", 0.35f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.35f) });

        RegisterFirstAvailable("cheek_r",
            new[] { new TargetMapping("cheek_r", 1f) },
            new[] { new TargetMapping("cheekPuff", 0.5f) },
            new[] { new TargetMapping("Fcl_MTH_Joy", 0.35f) },
            new[] { new TargetMapping("Fcl_ALL_Joy", 0.35f) });

        RegisterFirstAvailable("showBotTeeth",
            new[] { new TargetMapping("showBotTeeth", 1f) },
            new[] { new TargetMapping("mouthLowerDownLeft", 0.5f), new TargetMapping("mouthLowerDownRight", 0.5f) });

        RegisterFirstAvailable("pupilShrink",
            new[] { new TargetMapping("pupilShrink", 1f) },
            new[] { new TargetMapping("Eye_Iris_Shrink", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Surprised", 0.5f), new TargetMapping("Fcl_EYE_Spread", 0.3f) },
            new[] { new TargetMapping("Fcl_EYE_Surprised", 0.5f) },
            new[] { new TargetMapping("Fcl_ALL_Surprised", 0.5f) },
            new[] { new TargetMapping("Surprised", 0.5f) },
            new[] { new TargetMapping("Surprise", 0.5f) },
            new[] { new TargetMapping("eyeWideLeft", 0.5f), new TargetMapping("eyeWideRight", 0.5f) });

        // Eye Look
        RegisterFirstAvailable("ANIM_EYE_RIGHT_l",
            new[] { new TargetMapping("ANIM_EYE_RIGHT_l", 1f) },
            new[] { new TargetMapping("eyeLookInLeft", 1f) });

        RegisterFirstAvailable("ANIM_EYE_RIGHT_r",
            new[] { new TargetMapping("ANIM_EYE_RIGHT_r", 1f) },
            new[] { new TargetMapping("eyeLookOutRight", 1f) });

        RegisterFirstAvailable("ANIM_EYE_UP_l",
            new[] { new TargetMapping("ANIM_EYE_UP_l", 1f) },
            new[] { new TargetMapping("eyeLookUpLeft", 1f) });

        RegisterFirstAvailable("ANIM_EYE_UP_r",
            new[] { new TargetMapping("ANIM_EYE_UP_r", 1f) },
            new[] { new TargetMapping("eyeLookUpRight", 1f) });

        // Keyword fallbacks for non-NEB .viva / custom characters with minimal blendshapes
        RegisterKeywordFallback("jawDown", 1f, "jaw", "mouth_open", "mouthopen", "mth_a", "v_aa");
        RegisterKeywordFallback("smile_l", 0.5f, "smile", "joy", "happy", "fun", "grin");
        RegisterKeywordFallback("smile_r", 0.5f, "smile", "joy", "happy", "fun", "grin");
        RegisterKeywordFallback("happyClosedEyelid_l", 0.5f, "joy", "happy", "wink");
        RegisterKeywordFallback("happyClosedEyelid_r", 0.5f, "joy", "happy", "wink");
        RegisterKeywordFallback("madEye_l", 0.5f, "angry", "mad", "rage");
        RegisterKeywordFallback("madEye_r", 0.5f, "angry", "mad", "rage");
        RegisterKeywordFallback("madEyebrow_l", 0.5f, "angry", "mad");
        RegisterKeywordFallback("madEyebrow_r", 0.5f, "angry", "mad");
        RegisterKeywordFallback("sadEyebrow_l", 0.5f, "sorrow", "sad", "cry");
        RegisterKeywordFallback("sadEyebrow_r", 0.5f, "sorrow", "sad", "cry");
        RegisterKeywordFallback("frown_l", 0.5f, "frown", "sorrow", "sad");
        RegisterKeywordFallback("frown_r", 0.5f, "frown", "sorrow", "sad");
        RegisterKeywordFallback("puckerLips", 0.8f, "pucker", "kiss", "mth_u", "v_ou");
        RegisterKeywordFallback("centerLip", 0.6f, "funnel", "mth_o", "v_oh");
        RegisterKeywordFallback("pupilShrink", 0.5f, "surpris", "shock", "wide");

        BuildArkitTranslationTable();
    }

    private void BuildArkitTranslationTable()
    {
        // Direct 1:1 pass-through for NEB 2.0 / ARKit characters, with downward fallbacks to Doll, VRoid Fcl_*, VRM, and VRChat
        RegisterFirstAvailable("eyeBlinkLeft",
            new[] { new TargetMapping("eyeBlinkLeft", 1f) },
            new[] { new TargetMapping("upperEyelid_l", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.5f) },
            new[] { new TargetMapping("まばたき", 0.5f) },
            new[] { new TargetMapping("vrc.blink", 0.5f) });

        RegisterFirstAvailable("eyeBlinkRight",
            new[] { new TargetMapping("eyeBlinkRight", 1f) },
            new[] { new TargetMapping("upperEyelid_r", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Close", 0.5f) },
            new[] { new TargetMapping("まばたき", 0.5f) },
            new[] { new TargetMapping("vrc.blink", 0.5f) });

        RegisterFirstAvailable("eyeSquintLeft",
            new[] { new TargetMapping("eyeSquintLeft", 1f) },
            new[] { new TargetMapping("lowerEyelid_l", 0.8f) },
            new[] { new TargetMapping("Fcl_EYE_Close_L", 0.35f) });

        RegisterFirstAvailable("eyeSquintRight",
            new[] { new TargetMapping("eyeSquintRight", 1f) },
            new[] { new TargetMapping("lowerEyelid_r", 0.8f) },
            new[] { new TargetMapping("Fcl_EYE_Close_R", 0.35f) });

        RegisterFirstAvailable("eyeWideLeft",
            new[] { new TargetMapping("eyeWideLeft", 1f) },
            new[] { new TargetMapping("pupilShrink", 0.7f) },
            new[] { new TargetMapping("Fcl_EYE_Surprised", 0.5f) });

        RegisterFirstAvailable("eyeWideRight",
            new[] { new TargetMapping("eyeWideRight", 1f) },
            new[] { new TargetMapping("pupilShrink", 0.7f) },
            new[] { new TargetMapping("Fcl_EYE_Surprised", 0.5f) });

        RegisterFirstAvailable("eyeLookInLeft",
            new[] { new TargetMapping("eyeLookInLeft", 1f) },
            new[] { new TargetMapping("ANIM_EYE_RIGHT_l", 1f) });

        RegisterFirstAvailable("eyeLookOutRight",
            new[] { new TargetMapping("eyeLookOutRight", 1f) },
            new[] { new TargetMapping("ANIM_EYE_RIGHT_r", 1f) });

        RegisterFirstAvailable("eyeLookUpLeft",
            new[] { new TargetMapping("eyeLookUpLeft", 1f) },
            new[] { new TargetMapping("ANIM_EYE_UP_l", 1f) });

        RegisterFirstAvailable("eyeLookUpRight",
            new[] { new TargetMapping("eyeLookUpRight", 1f) },
            new[] { new TargetMapping("ANIM_EYE_UP_r", 1f) });

        RegisterFirstAvailable("jawOpen",
            new[] { new TargetMapping("jawOpen", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Surprised", 1f) },
            new[] { new TargetMapping("jawDown", 1f) },
            new[] { new TargetMapping("Fcl_MTH_A", 1f) },
            new[] { new TargetMapping("aa", 1f) },
            new[] { new TargetMapping("あ", 1f) },
            new[] { new TargetMapping("vrc.v_aa", 1f) });

        RegisterFirstAvailable("mouthFunnel",
            new[] { new TargetMapping("mouthFunnel", 1f) },
            new[] { new TargetMapping("centerLip", 1f) },
            new[] { new TargetMapping("Fcl_MTH_O", 1f) },
            new[] { new TargetMapping("oh", 1f) },
            new[] { new TargetMapping("お", 1f) },
            new[] { new TargetMapping("vrc.v_oh", 1f) });

        RegisterFirstAvailable("mouthPucker",
            new[] { new TargetMapping("mouthPucker", 1f) },
            new[] { new TargetMapping("puckerLips", 1f) },
            new[] { new TargetMapping("Fcl_MTH_U", 1f) },
            new[] { new TargetMapping("ou", 1f) },
            new[] { new TargetMapping("う", 1f) },
            new[] { new TargetMapping("vrc.v_ou", 1f) });

        RegisterFirstAvailable("mouthSmileLeft",
            new[] { new TargetMapping("mouthSmileLeft", 1f) },
            new[] { new TargetMapping("smile_l", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Fun", 0.5f) },
            new[] { new TargetMapping("Fun", 0.5f) });

        RegisterFirstAvailable("mouthSmileRight",
            new[] { new TargetMapping("mouthSmileRight", 1f) },
            new[] { new TargetMapping("smile_r", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Fun", 0.5f) },
            new[] { new TargetMapping("Fun", 0.5f) });

        RegisterFirstAvailable("mouthFrownLeft",
            new[] { new TargetMapping("mouthFrownLeft", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Angry", 1f) },
            new[] { new TargetMapping("frown_l", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Sorrow", 0.5f) },
            new[] { new TargetMapping("Sorrow", 0.5f) });

        RegisterFirstAvailable("mouthFrownRight",
            new[] { new TargetMapping("mouthFrownRight", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Angry", 1f) },
            new[] { new TargetMapping("frown_r", 1f) },
            new[] { new TargetMapping("Fcl_MTH_Sorrow", 0.5f) },
            new[] { new TargetMapping("Sorrow", 0.5f) });

        RegisterFirstAvailable("mouthUpperUpLeft",
            new[] { new TargetMapping("mouthUpperUpLeft", 1f) },
            new[] { new TargetMapping("upperLip_l", 1f) });

        RegisterFirstAvailable("mouthUpperUpRight",
            new[] { new TargetMapping("mouthUpperUpRight", 1f) },
            new[] { new TargetMapping("upperLip_r", 1f) });

        RegisterFirstAvailable("mouthLowerDownLeft",
            new[] { new TargetMapping("mouthLowerDownLeft", 1f) },
            new[] { new TargetMapping("lowerLip_l", 1f) });

        RegisterFirstAvailable("mouthLowerDownRight",
            new[] { new TargetMapping("mouthLowerDownRight", 1f) },
            new[] { new TargetMapping("lowerLip_r", 1f) });

        RegisterFirstAvailable("browDownLeft",
            new[] { new TargetMapping("browDownLeft", 1f) },
            new[] { new TargetMapping("madEyebrow_l", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) });

        RegisterFirstAvailable("browDownRight",
            new[] { new TargetMapping("browDownRight", 1f) },
            new[] { new TargetMapping("madEyebrow_r", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 0.5f) },
            new[] { new TargetMapping("Angry", 0.5f) });

        RegisterFirstAvailable("browInnerUp",
            new[] { new TargetMapping("browInnerUp", 1f) },
            new[] { new TargetMapping("sadEyebrow_l", 0.7f), new TargetMapping("sadEyebrow_r", 0.7f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow", 0.8f) },
            new[] { new TargetMapping("Sorrow", 0.7f) });

        RegisterFirstAvailable("browOuterUpLeft",
            new[] { new TargetMapping("browOuterUpLeft", 1f) },
            new[] { new TargetMapping("sadEyebrow_l", 0.5f) },
            new[] { new TargetMapping("Fcl_BRW_Surprised", 0.5f) });

        RegisterFirstAvailable("browOuterUpRight",
            new[] { new TargetMapping("browOuterUpRight", 1f) },
            new[] { new TargetMapping("sadEyebrow_r", 0.5f) },
            new[] { new TargetMapping("Fcl_BRW_Surprised", 0.5f) });

        RegisterFirstAvailable("cheekPuff",
            new[] { new TargetMapping("cheekPuff", 1f) },
            new[] { new TargetMapping("cheek_l", 0.8f), new TargetMapping("cheek_r", 0.8f) });

        RegisterFirstAvailable("cheekSquintLeft",
            new[] { new TargetMapping("cheekSquintLeft", 1f) },
            new[] { new TargetMapping("cheek_l", 0.6f) },
            new[] { new TargetMapping("happyClosedEyelid_l", 0.5f) });

        RegisterFirstAvailable("cheekSquintRight",
            new[] { new TargetMapping("cheekSquintRight", 1f) },
            new[] { new TargetMapping("cheek_r", 0.6f) },
            new[] { new TargetMapping("happyClosedEyelid_r", 0.5f) });

        // Remaining ARKit keys: register 1:1 pass-through when present on NEB 2.0 / ARKit meshes
        string[] directArkitRemainder =
        {
            "eyeLookDownLeft", "eyeLookOutLeft", "eyeLookDownRight", "eyeLookInRight",
            "jawForward", "jawLeft", "jawRight", "mouthClose", "mouthLeft", "mouthRight",
            "mouthDimpleLeft", "mouthDimpleRight", "mouthStretchLeft", "mouthStretchRight",
            "mouthRollLower", "mouthRollUpper", "mouthShrugLower", "mouthShrugUpper",
            "mouthPressLeft", "mouthPressRight", "noseSneerLeft", "noseSneerRight", "tongueOut"
        };
        for (int i = 0; i < directArkitRemainder.Length; i++)
        {
            string key = directArkitRemainder[i];
            if (HasShapeKey(key))
            {
                _translationTable[key] = new[] { new TargetMapping(key, 1f) };
            }
        }

        // NEB hybrid / VRoid Fcl_* keys used in native NEB .anim clips -> non-NEB & Doll fallbacks
        RegisterFirstAvailable("Fcl_MTH_Large",
            new[] { new TargetMapping("Fcl_MTH_Large", 1f) },
            new[] { new TargetMapping("platysma", 1f) },
            new[] { new TargetMapping("Fcl_MTH_A", 0.35f) });

        RegisterFirstAvailable("Fcl_MTH_Small",
            new[] { new TargetMapping("Fcl_MTH_Small", 1f) },
            new[] { new TargetMapping("centerLip", 1f) });

        RegisterFirstAvailable("Fcl_MTH_Sorrow",
            new[] { new TargetMapping("Fcl_MTH_Sorrow", 1f) },
            new[] { new TargetMapping("frown_l", 0.5f), new TargetMapping("frown_r", 0.5f) });

        RegisterFirstAvailable("Fcl_MTH_U",
            new[] { new TargetMapping("Fcl_MTH_U", 1f) },
            new[] { new TargetMapping("mouthPucker", 1f) },
            new[] { new TargetMapping("puckerLips", 1f) },
            new[] { new TargetMapping("ou", 1f) });

        RegisterFirstAvailable("Fcl_BRW_Angry_L",
            new[] { new TargetMapping("Fcl_BRW_Angry_L", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 1f), new TargetMapping("Fcl_EYE_Angry", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 1f) },
            new[] { new TargetMapping("madEyebrow_l", 1f) });

        RegisterFirstAvailable("Fcl_BRW_Angry_R",
            new[] { new TargetMapping("Fcl_BRW_Angry_R", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 1f), new TargetMapping("Fcl_EYE_Angry", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Angry", 1f) },
            new[] { new TargetMapping("madEyebrow_r", 1f) });

        RegisterFirstAvailable("Fcl_BRW_Sorrow",
            new[] { new TargetMapping("Fcl_BRW_Sorrow", 1f) },
            new[] { new TargetMapping("Fcl_BRW_Sorrow_L", 1f), new TargetMapping("Fcl_BRW_Sorrow_R", 1f) },
            new[] { new TargetMapping("sadEyebrow_l", 1f), new TargetMapping("sadEyebrow_r", 1f) });

        RegisterFirstAvailable("Fcl_EYE_Angry L",
            new[] { new TargetMapping("Fcl_EYE_Angry L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry", 1f) },
            new[] { new TargetMapping("madEye_l", 1f) });

        RegisterFirstAvailable("Fcl_EYE_Angry R",
            new[] { new TargetMapping("Fcl_EYE_Angry R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Angry", 1f) },
            new[] { new TargetMapping("madEye_r", 1f) });

        RegisterFirstAvailable("eyeSquint_LowerUp_L",
            new[] { new TargetMapping("eyeSquint_LowerUp_L", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Sorrow", 1f) },
            new[] { new TargetMapping("lowerEyelid_l", 1f) });

        RegisterFirstAvailable("eyeSquint_LowerUp_R",
            new[] { new TargetMapping("eyeSquint_LowerUp_R", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Sorrow", 1f) },
            new[] { new TargetMapping("lowerEyelid_r", 1f) });

        RegisterFirstAvailable("Eye_Iris_Shrink",
            new[] { new TargetMapping("Eye_Iris_Shrink", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Surprised", 1f) },
            new[] { new TargetMapping("pupilShrink", 1f) });

        RegisterFirstAvailable("Fcl_EYE_Joy",
            new[] { new TargetMapping("Fcl_EYE_Joy", 1f) },
            new[] { new TargetMapping("Fcl_EYE_Joy_L", 1f), new TargetMapping("Fcl_EYE_Joy_R", 1f) },
            new[] { new TargetMapping("happyClosedEyelids", 1f) });
    }
}
