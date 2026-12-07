using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using Viva.Dolls;
using Viva.Interaction;

/// <summary>
/// Runtime OnGUI Voice Tester overlay adapted from OpenViva 0.2.1's CompanionVoiceLoopMenu.
/// Loads voice sets from Assets/Materials/Dolls/Voices/<voiceset> (with Resources/Voices fallback)
/// and lets you assign any voice set to any character in the scene.
/// Toggle visibility with F3 (enabled via OpenViva > Dev > Voice Tester).
/// </summary>
public class CharacterVoiceOverlay : MonoBehaviour
{
    private const string VOICES_ASSET_FOLDER = "Assets/Materials/Dolls/Voices";
    private const string VOICES_RESOURCE_FOLDER = "Voices";

    public enum IntonationMode
    {
        RandomDynamic,
        Rising,
        Falling,
        Arch,
        Scoop,
        Wavering,
        Flat
    }

    private sealed class TargetEntry
    {
        public GameObject root;
        public CharacterAI ai;
        public Viva.Characters.CharacterVoiceController voiceController;
        public AudioSource audioSource;
        public string displayName;
    }

    private sealed class VoiceSetData
    {
        public string name;
        public readonly List<string> clipNames = new();
        public readonly Dictionary<string, AudioClip> clips = new(StringComparer.OrdinalIgnoreCase);
    }

    [Serializable]
    private class VoiceItem
    {
        public string fileName;
        public bool isEnabled;

        public VoiceItem(string name, bool enabled = true)
        {
            fileName = name;
            isEnabled = enabled;
        }
    }

    [Serializable]
    private class VoicePreset
    {
        public string presetName = "Default";
        public string voiceSet = "";
        public float minInterval = 1.0f;
        public float maxInterval = 3.0f;
        public float minDuration = 1.0f;
        public float maxDuration = 1.0f;
        public float minPitch = 1.0f;
        public float maxPitch = 1.0f;
        public bool enableIntonation = true;
        public int intonationMode = 0;
        public float minCurveDepth = 0.40f;
        public float maxCurveDepth = 0.40f;
        public List<string> enabledVoices = new();
    }

    private static readonly string[] IntonationModeLabels =
    {
        "Random",
        "Rising ↗",
        "Falling ↘",
        "Arch ↗↘",
        "Scoop ↘↗",
        "Waver 〰",
        "Flat -"
    };

    private static readonly string[] CategoryNames =
    {
        "All",
        "Angry",
        "Headpat",
        "Whine/Cry",
        "Happy",
        "Kiss/Love",
        "Sigh/Startle",
        "Food/Eat",
        "Sleep/Rest",
        "Misc"
    };

    private static readonly Dictionary<string, AudioClip> s_stretchedCache = new();

    [Header("Overlay Settings")]
    public bool showOverlay = true;
    public Key toggleKey = Key.F3;

    [Header("Loop & Variation Settings")]
    public float minInterval = 1.0f;
    public float maxInterval = 3.0f;
    public float minDuration = 1.0f;
    public float maxDuration = 1.0f;
    public float minPitch = 1.0f;
    public float maxPitch = 1.0f;
    public bool enableIntonation = true;
    public IntonationMode intonationMode = IntonationMode.RandomDynamic;
    public float minCurveDepth = 0.40f;
    public float maxCurveDepth = 0.40f;

    private Rect _windowRect = new Rect(415, 12, 580, 680);
    private bool _isResizing;
    private Vector2 _resizeStartMouse;
    private Vector2 _resizeStartSize;
    private Vector2 _mainScrollPos;
    private Vector2 _voicesScrollPos;
    private Vector2 _targetScrollPos;
    private Vector2 _voiceSetScrollPos;
    private Vector2 _presetScrollPos;

    private bool _targetDropdownOpen;
    private bool _voiceSetDropdownOpen;
    private bool _showVariationRanges = true;
    private bool _showPresetsSection = false;
    private bool _showPresetList = false;

    private string _searchFilter = string.Empty;
    private int _selectedCategoryIndex = 0;

    private readonly List<TargetEntry> _characterTargets = new();
    private TargetEntry _selectedTarget;
    private CharacterInteractable _lastSceneSelection;

    private readonly List<VoiceSetData> _voiceSets = new();
    private readonly Dictionary<int, string> _characterVoiceSetMap = new();
    private string _selectedVoiceSetName = string.Empty;
    private string _syncedVoiceSetName = string.Empty;

    private readonly List<VoiceItem> _voiceItems = new();
    private readonly Dictionary<string, Dictionary<string, bool>> _perSetToggles = new(StringComparer.OrdinalIgnoreCase);

    private bool _isLoopRunning;
    private Coroutine _loopCoroutine;
    private Coroutine _intonationCoroutine;
    private string _loopStatusText = "Loop stopped";
    private string _currentlyPlayingVoiceName;

    private readonly List<string> _availablePresets = new();
    private int _selectedPresetIndex = 0;
    private string _presetNameInput = "My Preset";
    private string _presetFeedbackText = string.Empty;
    private float _presetFeedbackTimer = 0f;

    private void Awake()
    {
        ScanVoiceSets();
        RefreshCharacterList();
        RefreshPresetList();
        if (_availablePresets.Count > 0)
        {
            _presetNameInput = _availablePresets[0];
        }
    }

    private void OnDestroy()
    {
        StopVoiceLoop();
        if (_intonationCoroutine != null)
        {
            StopCoroutine(_intonationCoroutine);
            _intonationCoroutine = null;
        }
        ClearStretchedCache();
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current[toggleKey].wasPressedThisFrame)
        {
            showOverlay = !showOverlay;
        }
    }

    public void RefreshCharacterList()
    {
        _characterTargets.Clear();
        var seen = new HashSet<GameObject>();
        Animator[] animators = FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        for (int i = 0; i < animators.Length; i++)
        {
            Animator anim = animators[i];
            if (anim == null) continue;

            DollInstance doll = anim.GetComponentInParent<DollInstance>() ?? anim.GetComponentInChildren<DollInstance>(true);
            CharacterAI ai = anim.GetComponentInParent<CharacterAI>() ?? anim.GetComponentInChildren<CharacterAI>(true);
            CharacterInteractable interactable = anim.GetComponentInParent<CharacterInteractable>() ?? anim.GetComponentInChildren<CharacterInteractable>(true);
            RagdollController ragdoll = anim.GetComponentInParent<RagdollController>() ?? anim.GetComponentInChildren<RagdollController>(true);
            BlendshapeTranslator translator = anim.GetComponentInParent<BlendshapeTranslator>() ?? anim.GetComponentInChildren<BlendshapeTranslator>(true);

            if (doll == null && ai == null && interactable == null && ragdoll == null && translator == null)
                continue;

            if (ai != null && ai.isPreviewMode)
                continue;

            GameObject root = interactable != null ? interactable.gameObject
                            : ai != null ? ai.gameObject
                            : anim.transform.root.gameObject;

            if (!seen.Add(root)) continue;

            string tag = doll != null ? "Steganograph"
                       : ragdoll != null ? "Ragdoll"
                       : ".viva";

            string baseName = interactable != null && !string.IsNullOrEmpty(interactable.characterName)
                ? interactable.characterName
                : root.name;

            AudioSource source = ai != null && ai.voiceSource != null
                ? ai.voiceSource
                : root.GetComponentInChildren<AudioSource>(true);

            Viva.Characters.CharacterVoiceController vc = ai != null && ai.VoiceController != null
                ? ai.VoiceController
                : (root.GetComponent<Viva.Characters.CharacterVoiceController>() ?? root.GetComponentInChildren<Viva.Characters.CharacterVoiceController>(true));

            _characterTargets.Add(new TargetEntry
            {
                root = root,
                ai = ai,
                voiceController = vc,
                audioSource = source,
                displayName = $"[{tag}] {baseName}"
            });
        }

        _characterTargets.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase));

        if (_selectedTarget != null && _selectedTarget.root != null)
        {
            for (int i = 0; i < _characterTargets.Count; i++)
            {
                if (_characterTargets[i].root == _selectedTarget.root)
                {
                    _selectedTarget = _characterTargets[i];
                    break;
                }
            }
        }
    }

    private TargetEntry ResolveTarget()
    {
        CharacterInteractable currentSelection = CharacterSelectionManager.Instance != null
            ? CharacterSelectionManager.Instance.SelectedCharacter
            : null;

        if (currentSelection != null && currentSelection != _lastSceneSelection)
        {
            _lastSceneSelection = currentSelection;
            RefreshCharacterList();
            for (int i = 0; i < _characterTargets.Count; i++)
            {
                if (_characterTargets[i].root == currentSelection.gameObject ||
                    _characterTargets[i].root == currentSelection.transform.root.gameObject)
                {
                    SelectTarget(_characterTargets[i]);
                    return _selectedTarget;
                }
            }
        }
        else if (currentSelection == null)
        {
            _lastSceneSelection = null;
        }

        if (_selectedTarget != null && _selectedTarget.root != null && _selectedTarget.root.activeInHierarchy)
        {
            return _selectedTarget;
        }

        RefreshCharacterList();
        if (_characterTargets.Count > 0)
        {
            SelectTarget(_characterTargets[0]);
        }

        return _selectedTarget;
    }

    private void SelectTarget(TargetEntry entry)
    {
        if (entry == null) return;
        _selectedTarget = entry;

        int id = entry.root != null ? entry.root.GetInstanceID() : 0;
        string existingSet = entry.ai != null && !string.IsNullOrEmpty(entry.ai.voiceSetName)
            ? entry.ai.voiceSetName
            : (entry.voiceController != null ? entry.voiceController.ActiveVoiceSet : null);

        if (_characterVoiceSetMap.TryGetValue(id, out string rememberedSet) && FindVoiceSet(rememberedSet) != null)
        {
            SetActiveVoiceSet(rememberedSet);
        }
        else if (!string.IsNullOrEmpty(existingSet) && FindVoiceSet(existingSet) != null)
        {
            SetActiveVoiceSet(existingSet);
        }
        else if (_voiceSets.Count > 0)
        {
            string matched = FindBestMatchingVoiceSet(entry.displayName);
            SetActiveVoiceSet(matched ?? _voiceSets[0].name);
        }
    }

    private string FindBestMatchingVoiceSet(string characterDisplayName)
    {
        if (string.IsNullOrEmpty(characterDisplayName)) return null;
        for (int i = 0; i < _voiceSets.Count; i++)
        {
            if (characterDisplayName.IndexOf(_voiceSets[i].name, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return _voiceSets[i].name;
            }
        }
        return null;
    }

    private AudioSource EnsureAudioSource(TargetEntry target)
    {
        if (target == null || target.root == null) return null;
        if (target.audioSource != null) return target.audioSource;

        if (target.ai != null && target.ai.voiceSource != null)
        {
            target.audioSource = target.ai.voiceSource;
            return target.audioSource;
        }

        AudioSource existing = target.root.GetComponentInChildren<AudioSource>(true);
        if (existing != null)
        {
            target.audioSource = existing;
            return existing;
        }

        GameObject host = target.root;
        Animator anim = target.root.GetComponentInChildren<Animator>(true);
        if (anim != null && anim.isHuman)
        {
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            if (head != null) host = head.gameObject;
        }

        AudioSource created = host.AddComponent<AudioSource>();
        created.spatialBlend = 1.0f;
        created.minDistance = 1.0f;
        created.maxDistance = 25.0f;
        created.rolloffMode = AudioRolloffMode.Linear;
        created.playOnAwake = false;
        target.audioSource = created;
        return created;
    }

    public void ScanVoiceSets()
    {
        _voiceSets.Clear();

#if UNITY_EDITOR
        if (UnityEditor.AssetDatabase.IsValidFolder(VOICES_ASSET_FOLDER))
        {
            string[] subfolders = UnityEditor.AssetDatabase.GetSubFolders(VOICES_ASSET_FOLDER);
            for (int i = 0; i < subfolders.Length; i++)
            {
                string folderPath = subfolders[i];
                string setName = Path.GetFileName(folderPath);
                if (string.IsNullOrEmpty(setName)) continue;

                var setData = new VoiceSetData { name = setName };
                string[] guids = UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { folderPath });
                for (int g = 0; g < guids.Length; g++)
                {
                    string assetPath = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[g]);
                    AudioClip clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
                    if (clip == null) continue;
                    string clipName = Path.GetFileName(assetPath);
                    if (!setData.clips.ContainsKey(clipName))
                    {
                        setData.clips[clipName] = clip;
                        setData.clipNames.Add(clipName);
                    }
                }

                setData.clipNames.Sort(StringComparer.OrdinalIgnoreCase);
                _voiceSets.Add(setData);
            }
        }
#endif

        // Fallback to Resources/Voices/<voiceset> if Assets/Materials/Dolls/Voices has no sets yet
        if (_voiceSets.Count == 0)
        {
            string resourcesVoicesDir = Path.Combine(Application.dataPath, "Resources", VOICES_RESOURCE_FOLDER);
            if (Directory.Exists(resourcesVoicesDir))
            {
                string[] dirs = Directory.GetDirectories(resourcesVoicesDir);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string setName = Path.GetFileName(dirs[i]);
                    if (string.IsNullOrEmpty(setName)) continue;

                    AudioClip[] loaded = Resources.LoadAll<AudioClip>($"{VOICES_RESOURCE_FOLDER}/{setName}");
                    if (loaded == null || loaded.Length == 0) continue;

                    var setData = new VoiceSetData { name = setName };
                    for (int c = 0; c < loaded.Length; c++)
                    {
                        AudioClip clip = loaded[c];
                        if (clip == null) continue;
                        string clipName = clip.name + ".wav";
                        if (!setData.clips.ContainsKey(clipName))
                        {
                            setData.clips[clipName] = clip;
                            setData.clipNames.Add(clipName);
                        }
                    }

                    setData.clipNames.Sort(StringComparer.OrdinalIgnoreCase);
                    _voiceSets.Add(setData);
                }
            }
        }

        _voiceSets.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));

        if (_voiceSets.Count > 0)
        {
            if (FindVoiceSet(_selectedVoiceSetName) == null)
            {
                _selectedVoiceSetName = _voiceSets[0].name;
            }
            SyncVoiceList(_selectedVoiceSetName, force: true);
        }
        else
        {
            _selectedVoiceSetName = string.Empty;
            _syncedVoiceSetName = string.Empty;
            _voiceItems.Clear();
        }
    }

    private VoiceSetData FindVoiceSet(string setName)
    {
        if (string.IsNullOrEmpty(setName)) return null;
        for (int i = 0; i < _voiceSets.Count; i++)
        {
            if (string.Equals(_voiceSets[i].name, setName, StringComparison.OrdinalIgnoreCase))
            {
                return _voiceSets[i];
            }
        }
        return null;
    }

    private void SetActiveVoiceSet(string setName)
    {
        VoiceSetData set = FindVoiceSet(setName);
        if (set == null) return;

        _selectedVoiceSetName = set.name;
        if (_selectedTarget != null && _selectedTarget.root != null)
        {
            _characterVoiceSetMap[_selectedTarget.root.GetInstanceID()] = set.name;
        }
        if (_selectedTarget != null)
        {
            if (_selectedTarget.ai != null)
            {
                _selectedTarget.ai.SetVoiceSet(set.name);
            }
            else if (_selectedTarget.voiceController != null)
            {
                _selectedTarget.voiceController.SetVoiceSet(set.name);
            }
            else if (_selectedTarget.root != null)
            {
                var vc = _selectedTarget.root.AddComponent<Viva.Characters.CharacterVoiceController>();
                vc.Initialize(_selectedTarget.audioSource, _selectedTarget.root.GetComponentInChildren<Animator>(true), set.name);
                _selectedTarget.voiceController = vc;
            }
        }
        SyncVoiceList(set.name, force: true);
    }

    private void SyncVoiceList(string setName, bool force = false)
    {
        if (!force && string.Equals(_syncedVoiceSetName, setName, StringComparison.OrdinalIgnoreCase) && _voiceItems.Count > 0)
        {
            return;
        }

        // Save current toggles for previous set
        if (!string.IsNullOrEmpty(_syncedVoiceSetName) && _voiceItems.Count > 0)
        {
            if (!_perSetToggles.TryGetValue(_syncedVoiceSetName, out var prevMap))
            {
                prevMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                _perSetToggles[_syncedVoiceSetName] = prevMap;
            }
            for (int i = 0; i < _voiceItems.Count; i++)
            {
                prevMap[_voiceItems[i].fileName] = _voiceItems[i].isEnabled;
            }
        }

        _syncedVoiceSetName = setName;
        _voiceItems.Clear();

        VoiceSetData set = FindVoiceSet(setName);
        if (set == null) return;

        _perSetToggles.TryGetValue(set.name, out var savedToggles);
        for (int i = 0; i < set.clipNames.Count; i++)
        {
            string fname = set.clipNames[i];
            bool enabled = true;
            if (savedToggles != null && savedToggles.TryGetValue(fname, out bool wasEnabled))
            {
                enabled = wasEnabled;
            }
            _voiceItems.Add(new VoiceItem(fname, enabled));
        }
    }

    private AudioClip GetAudioClip(string fileName)
    {
        VoiceSetData set = FindVoiceSet(_selectedVoiceSetName);
        if (set == null || string.IsNullOrEmpty(fileName)) return null;
        set.clips.TryGetValue(fileName, out AudioClip clip);
        return clip;
    }

    public static void ClearStretchedCache()
    {
        foreach (var kvp in s_stretchedCache)
        {
            if (kvp.Value != null)
            {
                Destroy(kvp.Value);
            }
        }
        s_stretchedCache.Clear();
    }

    public static AudioClip TimeStretchClip(AudioClip originalClip, float durationMultiplier)
    {
        if (originalClip == null) return null;
        if (Mathf.Abs(durationMultiplier - 1.0f) < 0.02f || durationMultiplier <= 0.05f)
        {
            return originalClip;
        }

        if (s_stretchedCache.Count > 100)
        {
            ClearStretchedCache();
        }

        int roundedFactor = Mathf.RoundToInt(durationMultiplier * 100f);
        string cacheKey = originalClip.GetInstanceID() + "_" + roundedFactor;
        if (s_stretchedCache.TryGetValue(cacheKey, out AudioClip cached) && cached != null)
        {
            return cached;
        }

        int channels = originalClip.channels;
        int frequency = originalClip.frequency;
        int inSamples = originalClip.samples;
        if (inSamples < 512) return originalClip;

        float[] inData = new float[inSamples * channels];
        try
        {
            if (!originalClip.GetData(inData, 0)) return originalClip;
        }
        catch
        {
            return originalClip;
        }

        int outSamples = Mathf.Max(256, Mathf.RoundToInt(inSamples * durationMultiplier));
        float[] outData = new float[outSamples * channels];
        float[] normWeights = new float[outSamples];

        int grainSize = Mathf.Clamp(Mathf.RoundToInt(frequency * 0.035f), 512, 2048);
        if (grainSize >= inSamples) grainSize = inSamples / 2;
        if (grainSize < 128) return originalClip;

        int hopSynth = grainSize / 4;
        float hopAnal = hopSynth / durationMultiplier;
        int maxSearch = Mathf.Min(grainSize / 4, 128);

        float[] window = new float[grainSize];
        for (int i = 0; i < grainSize; i++)
        {
            window[i] = 0.5f * (1.0f - Mathf.Cos(2.0f * Mathf.PI * i / (grainSize - 1)));
        }

        int lastInPos = 0;
        int outPos = 0;
        int frameIndex = 0;

        while (outPos + grainSize <= outSamples)
        {
            int targetInPos = Mathf.RoundToInt(frameIndex * hopAnal);
            int bestInPos = targetInPos;

            if (frameIndex > 0)
            {
                int expectedInPos = lastInPos + hopSynth;
                int minCandidate = Mathf.Max(0, targetInPos - maxSearch);
                int maxCandidate = Mathf.Min(inSamples - grainSize, targetInPos + maxSearch);

                float bestCorr = float.MinValue;
                bestInPos = minCandidate;

                for (int cand = minCandidate; cand <= maxCandidate; cand += 2)
                {
                    float corr = 0f;
                    for (int j = 0; j < hopSynth; j += 4)
                    {
                        int refIdx = (expectedInPos + j) * channels;
                        int candIdx = (cand + j) * channels;
                        if (refIdx < inData.Length && candIdx < inData.Length)
                        {
                            corr += inData[refIdx] * inData[candIdx];
                        }
                    }
                    if (corr > bestCorr)
                    {
                        bestCorr = corr;
                        bestInPos = cand;
                    }
                }
            }

            bestInPos = Mathf.Clamp(bestInPos, 0, inSamples - grainSize);
            lastInPos = bestInPos;

            for (int i = 0; i < grainSize; i++)
            {
                int inIdx = (bestInPos + i) * channels;
                int oIdx = (outPos + i) * channels;
                float w = window[i];
                for (int ch = 0; ch < channels; ch++)
                {
                    outData[oIdx + ch] += inData[inIdx + ch] * w;
                }
                normWeights[outPos + i] += w;
            }

            outPos += hopSynth;
            frameIndex++;
        }

        for (int i = 0; i < outSamples; i++)
        {
            float w = normWeights[i];
            if (w > 0.0001f)
            {
                int idx = i * channels;
                for (int ch = 0; ch < channels; ch++)
                {
                    outData[idx + ch] /= w;
                }
            }
        }

        AudioClip stretchedClip = AudioClip.Create(
            $"{originalClip.name}_ts{roundedFactor}",
            outSamples,
            channels,
            frequency,
            false
        );
        stretchedClip.SetData(outData, 0);
        s_stretchedCache[cacheKey] = stretchedClip;
        return stretchedClip;
    }

    private AnimationCurve GenerateIntonationCurve(float depth, out string curveDescription)
    {
        if (!enableIntonation || intonationMode == IntonationMode.Flat || depth <= 0.01f)
        {
            curveDescription = "Flat (1.0x)";
            return null;
        }

        IntonationMode effectiveMode = intonationMode;
        if (effectiveMode == IntonationMode.RandomDynamic)
        {
            effectiveMode = (IntonationMode)UnityEngine.Random.Range(1, 6);
        }

        float d = Mathf.Clamp(depth, 0.05f, 1.0f) * 0.28f;
        AnimationCurve curve = new();

        switch (effectiveMode)
        {
            case IntonationMode.Rising:
                curveDescription = "Rising ↗";
                curve.AddKey(new Keyframe(0.0f, 1.0f - d * 0.35f, 0.0f, d * 0.6f));
                curve.AddKey(new Keyframe(0.45f, 1.0f, d * 0.5f, d * 0.9f));
                curve.AddKey(new Keyframe(1.0f, 1.0f + d, d * 1.4f, 0.0f));
                break;

            case IntonationMode.Falling:
                curveDescription = "Falling ↘";
                curve.AddKey(new Keyframe(0.0f, 1.0f + d * 0.5f, 0.0f, -d * 0.6f));
                curve.AddKey(new Keyframe(0.55f, 1.0f, -d * 0.7f, -d * 1.1f));
                curve.AddKey(new Keyframe(1.0f, 1.0f - d * 0.75f, -d * 1.3f, 0.0f));
                break;

            case IntonationMode.Arch:
                curveDescription = "Arch ↗↘";
                curve.AddKey(new Keyframe(0.0f, 1.0f - d * 0.2f, 0.0f, d * 1.8f));
                curve.AddKey(new Keyframe(0.40f, 1.0f + d * 0.9f, 0.0f, 0.0f));
                curve.AddKey(new Keyframe(1.0f, 1.0f - d * 0.3f, -d * 1.3f, 0.0f));
                break;

            case IntonationMode.Scoop:
                curveDescription = "Scoop ↘↗";
                curve.AddKey(new Keyframe(0.0f, 1.0f + d * 0.2f, 0.0f, -d * 1.8f));
                curve.AddKey(new Keyframe(0.35f, 1.0f - d * 0.75f, 0.0f, 0.0f));
                curve.AddKey(new Keyframe(1.0f, 1.0f + d * 0.7f, d * 1.8f, 0.0f));
                break;

            case IntonationMode.Wavering:
                curveDescription = "Waver 〰";
                curve.AddKey(new Keyframe(0.0f, 1.0f, 0.0f, d * 2.5f));
                curve.AddKey(new Keyframe(0.25f, 1.0f + d * 0.45f, 0.0f, 0.0f));
                curve.AddKey(new Keyframe(0.50f, 1.0f - d * 0.45f, 0.0f, 0.0f));
                curve.AddKey(new Keyframe(0.75f, 1.0f + d * 0.35f, 0.0f, 0.0f));
                curve.AddKey(new Keyframe(1.0f, 1.0f - d * 0.2f, -d * 0.8f, 0.0f));
                break;

            default:
                curveDescription = "Flat (1.0x)";
                return null;
        }

        return curve;
    }

    private void SpeakAudioClipOnTarget(AudioSource source, AudioClip clip, AnimationCurve intonationCurve, float basePitch)
    {
        if (source == null || clip == null) return;

        if (_intonationCoroutine != null)
        {
            StopCoroutine(_intonationCoroutine);
            _intonationCoroutine = null;
        }

        source.Stop();
        source.clip = clip;

        if (intonationCurve != null && intonationCurve.length > 0)
        {
            source.pitch = Mathf.Clamp(basePitch * intonationCurve.Evaluate(0.0f), 0.4f, 2.5f);
            source.Play();
            _intonationCoroutine = StartCoroutine(IntonationPitchRoutine(source, intonationCurve, basePitch));
        }
        else
        {
            source.pitch = Mathf.Clamp(basePitch, 0.4f, 2.5f);
            source.Play();
        }
    }

    private IEnumerator IntonationPitchRoutine(AudioSource source, AnimationCurve curve, float basePitch)
    {
        if (source == null || source.clip == null || source.clip.length <= 0.001f)
        {
            _intonationCoroutine = null;
            yield break;
        }

        float clipLength = source.clip.length;
        while (source != null && source.isPlaying)
        {
            float normalizedProgress = Mathf.Clamp01(source.time / clipLength);
            float curveMultiplier = curve.Evaluate(normalizedProgress);
            source.pitch = Mathf.Clamp(basePitch * curveMultiplier, 0.4f, 2.5f);
            yield return null;
        }

        if (source != null)
        {
            source.pitch = 1.0f;
        }
        _intonationCoroutine = null;
    }

    private void PlayVoiceLine(TargetEntry target, string fileName)
    {
        if (target == null || string.IsNullOrEmpty(fileName)) return;
        AudioSource source = EnsureAudioSource(target);
        AudioClip baseClip = GetAudioClip(fileName);
        if (source == null || baseClip == null) return;

        RollAndPlay(source, fileName, baseClip, out _);
    }

    private AudioClip RollAndPlay(AudioSource source, string fileName, AudioClip baseClip, out float chosenPitch)
    {
        float chosenDur = (minDuration >= maxDuration) ? minDuration : UnityEngine.Random.Range(minDuration, maxDuration);
        chosenDur = Mathf.Round(chosenDur * 20f) / 20f;

        chosenPitch = (minPitch >= maxPitch) ? minPitch : UnityEngine.Random.Range(minPitch, maxPitch);
        chosenPitch = Mathf.Round(chosenPitch * 50f) / 50f;

        float chosenDepth = (minCurveDepth >= maxCurveDepth) ? minCurveDepth : UnityEngine.Random.Range(minCurveDepth, maxCurveDepth);
        chosenDepth = Mathf.Round(chosenDepth * 100f) / 100f;

        AnimationCurve curve = GenerateIntonationCurve(chosenDepth, out string curveDesc);
        AudioClip finalClip = TimeStretchClip(baseClip, chosenDur);

        _currentlyPlayingVoiceName = fileName;
        _loopStatusText = $"Playing: {fileName} [{curveDesc} | Pitch: {chosenPitch:F2}x | Dur: {chosenDur:F2}x | Depth: {chosenDepth * 100f:F0}%]";

        SpeakAudioClipOnTarget(source, finalClip, curve, chosenPitch);
        return finalClip;
    }

    public void StartVoiceLoop()
    {
        if (_isLoopRunning) return;
        _isLoopRunning = true;
        if (_loopCoroutine != null) StopCoroutine(_loopCoroutine);
        _loopCoroutine = StartCoroutine(VoiceLoopRoutine());
    }

    public void StopVoiceLoop()
    {
        _isLoopRunning = false;
        if (_loopCoroutine != null)
        {
            StopCoroutine(_loopCoroutine);
            _loopCoroutine = null;
        }
        _currentlyPlayingVoiceName = null;
        _loopStatusText = "Loop stopped";
    }

    private List<VoiceItem> GetEnabledVoices()
    {
        var list = new List<VoiceItem>();
        for (int i = 0; i < _voiceItems.Count; i++)
        {
            if (_voiceItems[i].isEnabled) list.Add(_voiceItems[i]);
        }
        return list;
    }

    private IEnumerator VoiceLoopRoutine()
    {
        while (_isLoopRunning)
        {
            TargetEntry target = ResolveTarget();
            AudioSource source = target != null ? EnsureAudioSource(target) : null;
            if (target == null || source == null)
            {
                _loopStatusText = "Waiting for character...";
                yield return new WaitForSeconds(1.0f);
                continue;
            }

            while (_isLoopRunning && source != null && source.isPlaying)
            {
                _loopStatusText = "Character is speaking...";
                yield return null;
            }

            if (!_isLoopRunning) yield break;

            List<VoiceItem> candidates = GetEnabledVoices();
            if (candidates.Count == 0)
            {
                _loopStatusText = $"No voice lines enabled ({_selectedVoiceSetName})";
                yield return new WaitForSeconds(1.0f);
                continue;
            }

            VoiceItem chosen = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            AudioClip baseClip = GetAudioClip(chosen.fileName);
            if (baseClip == null)
            {
                yield return new WaitForSeconds(0.3f);
                continue;
            }

            AudioClip finalClip = RollAndPlay(source, chosen.fileName, baseClip, out float chosenPitch);
            float clipDuration = finalClip.length / Mathf.Max(0.2f, chosenPitch);
            float expectedEndTime = Time.time + clipDuration;

            yield return null;

            while (_isLoopRunning && source != null && (source.isPlaying || Time.time < expectedEndTime))
            {
                _currentlyPlayingVoiceName = chosen.fileName;
                float playRemaining = Mathf.Max(0.0f, expectedEndTime - Time.time);
                _loopStatusText = $"Playing: {chosen.fileName} ({playRemaining:F1}s left)";
                yield return null;
            }

            _currentlyPlayingVoiceName = null;
            if (!_isLoopRunning) yield break;

            float min = Mathf.Clamp(minInterval, 0.1f, 10.0f);
            float max = Mathf.Clamp(maxInterval, min, 10.0f);
            float waitDuration = UnityEngine.Random.Range(min, max);
            float nextVoiceTime = Time.time + waitDuration;

            while (_isLoopRunning && Time.time < nextVoiceTime)
            {
                float remaining = Mathf.Max(0.0f, nextVoiceTime - Time.time);
                _loopStatusText = $"Waiting: {remaining:F1}s until next voice ([{min:F1}s - {max:F1}s])";
                yield return null;
            }
        }

        _currentlyPlayingVoiceName = null;
        _loopStatusText = "Loop stopped";
    }

    private static bool MatchesCategory(string fileName, int catIndex)
    {
        if (catIndex == 0) return true;
        string lower = fileName.ToLowerInvariant();
        switch (catIndex)
        {
            case 1: return lower.Contains("angry") || lower.Contains("snap") || lower.Contains("grumble") || lower.Contains("pout");
            case 2: return lower.Contains("headpat") || lower.Contains("return");
            case 3: return lower.Contains("whine") || lower.Contains("whimper") || lower.Contains("scared") || lower.Contains("scream") || lower.Contains("trouble");
            case 4: return lower.Contains("giggle") || lower.Contains("laugh") || lower.Contains("happy") || lower.Contains("ecstatic") || lower.Contains("humming") || lower.Contains("peace") || lower.Contains("relief") || lower.Contains("win");
            case 5: return lower.Contains("kiss") || lower.Contains("embarrass") || lower.Contains("handhold");
            case 6: return lower.Contains("disappoint") || lower.Contains("sigh") || lower.Contains("startle");
            case 7: return lower.Contains("donut") || lower.Contains("eat") || lower.Contains("yummy") || lower.Contains("smell");
            case 8: return lower.Contains("sleep") || lower.Contains("snore") || lower.Contains("yawn") || lower.Contains("goodnight") || lower.Contains("goodmorning");
            case 9: return lower.Contains("confus") || lower.Contains("think") || lower.Contains("effort") || lower.Contains("refuse") || lower.Contains("rip") || lower.Contains("hose") || lower.Contains("lose") || lower.Contains("yaannoyed");
            default: return true;
        }
    }

    private string GetPresetsDirectory()
    {
        try
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Saves", "VoicePresets"));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            string fallback = Path.Combine(Application.persistentDataPath, "VoicePresets");
            if (!Directory.Exists(fallback)) Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    private void RefreshPresetList()
    {
        _availablePresets.Clear();
        try
        {
            string dir = GetPresetsDirectory();
            if (Directory.Exists(dir))
            {
                string[] files = Directory.GetFiles(dir, "*.json");
                for (int i = 0; i < files.Length; i++)
                {
                    _availablePresets.Add(Path.GetFileNameWithoutExtension(files[i]));
                }
                _availablePresets.Sort();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[CharacterVoiceOverlay] Error refreshing presets: " + ex.Message);
        }
    }

    private void SaveCurrentPreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            _presetFeedbackText = "Please enter a valid preset name!";
            _presetFeedbackTimer = Time.realtimeSinceStartup + 3.0f;
            return;
        }

        try
        {
            string cleanName = string.Join("_", name.Trim().Split(Path.GetInvalidFileNameChars()));
            if (cleanName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                cleanName = cleanName.Substring(0, cleanName.Length - 5);
            }

            var preset = new VoicePreset
            {
                presetName = cleanName,
                voiceSet = _selectedVoiceSetName,
                minInterval = minInterval,
                maxInterval = maxInterval,
                minDuration = minDuration,
                maxDuration = maxDuration,
                minPitch = minPitch,
                maxPitch = maxPitch,
                enableIntonation = enableIntonation,
                intonationMode = (int)intonationMode,
                minCurveDepth = minCurveDepth,
                maxCurveDepth = maxCurveDepth
            };

            for (int i = 0; i < _voiceItems.Count; i++)
            {
                if (_voiceItems[i].isEnabled) preset.enabledVoices.Add(_voiceItems[i].fileName);
            }

            string filePath = Path.Combine(GetPresetsDirectory(), cleanName + ".json");
            File.WriteAllText(filePath, JsonUtility.ToJson(preset, true));

            _presetFeedbackText = $"Preset '{cleanName}' saved ({preset.enabledVoices.Count} voices)!";
            _presetFeedbackTimer = Time.realtimeSinceStartup + 4.0f;

            RefreshPresetList();
            int idx = _availablePresets.IndexOf(cleanName);
            if (idx >= 0)
            {
                _selectedPresetIndex = idx;
                _presetNameInput = cleanName;
            }
        }
        catch (Exception ex)
        {
            _presetFeedbackText = "Error saving preset: " + ex.Message;
            _presetFeedbackTimer = Time.realtimeSinceStartup + 4.0f;
        }
    }

    private void LoadPresetByName(string presetName)
    {
        if (string.IsNullOrEmpty(presetName)) return;

        try
        {
            string path = Path.Combine(GetPresetsDirectory(), presetName + ".json");
            if (!File.Exists(path))
            {
                _presetFeedbackText = "Preset not found: " + presetName;
                _presetFeedbackTimer = Time.realtimeSinceStartup + 3.0f;
                return;
            }

            VoicePreset preset = JsonUtility.FromJson<VoicePreset>(File.ReadAllText(path));
            if (preset == null) return;

            if (!string.IsNullOrEmpty(preset.voiceSet) && FindVoiceSet(preset.voiceSet) != null)
            {
                SetActiveVoiceSet(preset.voiceSet);
            }

            minInterval = Mathf.Clamp(preset.minInterval, 0.1f, 10.0f);
            maxInterval = Mathf.Clamp(preset.maxInterval, minInterval, 10.0f);
            enableIntonation = preset.enableIntonation;
            intonationMode = (IntonationMode)Mathf.Clamp(preset.intonationMode, 0, IntonationModeLabels.Length - 1);
            minDuration = preset.minDuration > 0.01f ? Mathf.Clamp(preset.minDuration, 0.50f, 2.00f) : 1.0f;
            maxDuration = preset.maxDuration > 0.01f ? Mathf.Clamp(preset.maxDuration, minDuration, 2.00f) : minDuration;
            minPitch = preset.minPitch > 0.01f ? Mathf.Clamp(preset.minPitch, 0.60f, 1.40f) : 1.0f;
            maxPitch = preset.maxPitch > 0.01f ? Mathf.Clamp(preset.maxPitch, minPitch, 1.40f) : minPitch;
            minCurveDepth = preset.minCurveDepth > 0.001f ? Mathf.Clamp(preset.minCurveDepth, 0.05f, 1.0f) : 0.40f;
            maxCurveDepth = preset.maxCurveDepth > 0.001f ? Mathf.Clamp(preset.maxCurveDepth, minCurveDepth, 1.0f) : minCurveDepth;

            var enabledSet = new HashSet<string>(preset.enabledVoices ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            int matchedCount = 0;
            for (int i = 0; i < _voiceItems.Count; i++)
            {
                bool enable = enabledSet.Contains(_voiceItems[i].fileName);
                _voiceItems[i].isEnabled = enable;
                if (enable) matchedCount++;
            }

            _presetFeedbackText = $"Loaded '{preset.presetName}' ({matchedCount} active voices)";
            _presetFeedbackTimer = Time.realtimeSinceStartup + 4.0f;
        }
        catch (Exception ex)
        {
            _presetFeedbackText = "Error loading preset: " + ex.Message;
            _presetFeedbackTimer = Time.realtimeSinceStartup + 4.0f;
        }
    }

    private void DeletePreset(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        try
        {
            string path = Path.Combine(GetPresetsDirectory(), name + ".json");
            if (File.Exists(path))
            {
                File.Delete(path);
                _presetFeedbackText = $"Preset '{name}' deleted.";
                _presetFeedbackTimer = Time.realtimeSinceStartup + 3.0f;
                RefreshPresetList();
                _selectedPresetIndex = Mathf.Clamp(_selectedPresetIndex, 0, Mathf.Max(0, _availablePresets.Count - 1));
                _presetNameInput = _availablePresets.Count > 0 ? _availablePresets[_selectedPresetIndex] : "My Preset";
            }
        }
        catch (Exception ex)
        {
            _presetFeedbackText = "Error deleting preset: " + ex.Message;
            _presetFeedbackTimer = Time.realtimeSinceStartup + 3.0f;
        }
    }

    private void OnGUI()
    {
        if (!showOverlay)
        {
            if (GUI.Button(new Rect(288, 12, 110, 26), $"Voice ({toggleKey})"))
            {
                showOverlay = true;
            }
            return;
        }

        const float minW = 440f;
        const float minH = 340f;
        float maxW = Mathf.Max(minW, Screen.width - 20f);
        float maxH = Mathf.Max(minH, Screen.height - 20f);

        _windowRect.width = Mathf.Clamp(_windowRect.width, minW, maxW);
        _windowRect.height = Mathf.Clamp(_windowRect.height, minH, maxH);
        _windowRect.x = Mathf.Clamp(_windowRect.x, 10f, Mathf.Max(10f, Screen.width - _windowRect.width - 10f));
        _windowRect.y = Mathf.Clamp(_windowRect.y, 10f, Mathf.Max(10f, Screen.height - _windowRect.height - 10f));

        GUI.backgroundColor = new Color(0.12f, 0.14f, 0.22f, 0.98f);
        _windowRect = GUI.Window(98722, _windowRect, DrawWindowContent, $"Voice Tester ({toggleKey})");
        GUI.BringWindowToFront(98722);

        HandleWindowResize(minW, minH, maxW, maxH);
    }

    private void HandleWindowResize(float minW, float minH, float maxW, float maxH)
    {
        Event e = Event.current;
        if (e == null) return;

        Rect gripRect = new Rect(_windowRect.xMax - 18f, _windowRect.yMax - 18f, 18f, 18f);
        GUI.Label(gripRect, "◢", new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerRight, normal = { textColor = new Color(0.75f, 0.85f, 1f, 0.8f) } });

        if (e.type == EventType.MouseDown && e.button == 0 && gripRect.Contains(e.mousePosition))
        {
            _isResizing = true;
            _resizeStartMouse = e.mousePosition;
            _resizeStartSize = new Vector2(_windowRect.width, _windowRect.height);
            e.Use();
        }
        else if (_isResizing && e.type == EventType.MouseDrag)
        {
            Vector2 delta = e.mousePosition - _resizeStartMouse;
            _windowRect.width = Mathf.Clamp(_resizeStartSize.x + delta.x, minW, maxW);
            _windowRect.height = Mathf.Clamp(_resizeStartSize.y + delta.y, minH, maxH);
            e.Use();
        }
        else if (_isResizing && (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp))
        {
            _isResizing = false;
            e.Use();
        }
    }

    private void DrawRangeSliders(string title, ref float minVal, ref float maxVal, float rangeMin, float rangeMax, float step, string unit, float defaultMin, float defaultMax, bool isPercent = false)
    {
        GUILayout.BeginHorizontal();
        string valDisplay = isPercent
            ? (Mathf.Approximately(minVal, maxVal) ? $"{minVal * 100f:F0}% (Fixed)" : $"{minVal * 100f:F0}% ~ {maxVal * 100f:F0}% (Range)")
            : (Mathf.Approximately(minVal, maxVal) ? $"{minVal:F2}{unit} (Fixed)" : $"{minVal:F2}{unit} ~ {maxVal:F2}{unit} (Range)");

        GUILayout.Label($"<b>{title}:</b> {valDisplay}", new GUIStyle(GUI.skin.label) { richText = true }, GUILayout.ExpandWidth(true));
        if (GUILayout.Button("Reset", GUILayout.Width(45), GUILayout.Height(18)))
        {
            minVal = defaultMin;
            maxVal = defaultMax;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("  Min:", GUILayout.Width(35));
        if (GUILayout.Button("-", GUILayout.Width(22), GUILayout.Height(18)))
        {
            minVal = Mathf.Max(rangeMin, Mathf.Round((minVal - step) * 100f) / 100f);
            if (minVal > maxVal) maxVal = minVal;
        }
        float nMin = GUILayout.HorizontalSlider(minVal, rangeMin, rangeMax);
        if (!Mathf.Approximately(nMin, minVal))
        {
            minVal = Mathf.Round(nMin * 100f) / 100f;
            if (minVal > maxVal) maxVal = minVal;
        }
        if (GUILayout.Button("+", GUILayout.Width(22), GUILayout.Height(18)))
        {
            minVal = Mathf.Min(rangeMax, Mathf.Round((minVal + step) * 100f) / 100f);
            if (minVal > maxVal) maxVal = minVal;
        }
        GUILayout.Label(isPercent ? $"{minVal * 100f:F0}%" : $"{minVal:F2}{unit}", GUILayout.Width(45));
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("  Max:", GUILayout.Width(35));
        if (GUILayout.Button("-", GUILayout.Width(22), GUILayout.Height(18)))
        {
            maxVal = Mathf.Max(rangeMin, Mathf.Round((maxVal - step) * 100f) / 100f);
            if (maxVal < minVal) minVal = maxVal;
        }
        float nMax = GUILayout.HorizontalSlider(maxVal, rangeMin, rangeMax);
        if (!Mathf.Approximately(nMax, maxVal))
        {
            maxVal = Mathf.Round(nMax * 100f) / 100f;
            if (maxVal < minVal) minVal = maxVal;
        }
        if (GUILayout.Button("+", GUILayout.Width(22), GUILayout.Height(18)))
        {
            maxVal = Mathf.Min(rangeMax, Mathf.Round((maxVal + step) * 100f) / 100f);
            if (maxVal < minVal) minVal = maxVal;
        }
        GUILayout.Label(isPercent ? $"{maxVal * 100f:F0}%" : $"{maxVal:F2}{unit}", GUILayout.Width(45));
        GUILayout.EndHorizontal();
    }

    private void DrawWindowContent(int windowID)
    {
        TargetEntry target = ResolveTarget();
        var richLabel = new GUIStyle(GUI.skin.label) { richText = true };

        GUILayout.BeginVertical();

        // Header
        GUILayout.BeginHorizontal(GUI.skin.box);
        if (target != null)
        {
            GUI.color = Color.green;
            GUILayout.Label($"<b>Target: {target.displayName}</b> | Set: {(string.IsNullOrEmpty(_selectedVoiceSetName) ? "None" : _selectedVoiceSetName)} ({_voiceItems.Count} lines)", richLabel, GUILayout.Height(22));
            GUI.color = Color.white;
        }
        else
        {
            GUI.color = Color.yellow;
            GUILayout.Label("Target: No Character in Scene", GUILayout.Height(22));
            GUI.color = Color.white;
        }
        if (GUILayout.Button($"Hide ({toggleKey})", GUILayout.Width(75), GUILayout.Height(22)))
        {
            showOverlay = false;
        }
        GUILayout.EndHorizontal();

        _mainScrollPos = GUILayout.BeginScrollView(_mainScrollPos, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

        // 1. Character Selector
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Character:", GUILayout.Width(68));
        string targetLabel = target != null ? target.displayName : "None (spawn a character)";
        if (GUILayout.Button((_targetDropdownOpen ? "▲ " : "▼ ") + targetLabel, GUILayout.ExpandWidth(true)))
        {
            _targetDropdownOpen = !_targetDropdownOpen;
            if (_targetDropdownOpen)
            {
                _voiceSetDropdownOpen = false;
                RefreshCharacterList();
            }
        }
        if (GUILayout.Button("↻", GUILayout.Width(26)))
        {
            RefreshCharacterList();
        }
        GUILayout.EndHorizontal();

        if (_targetDropdownOpen)
        {
            _targetScrollPos = GUILayout.BeginScrollView(_targetScrollPos, GUI.skin.box, GUILayout.Height(110));
            if (_characterTargets.Count == 0)
            {
                GUILayout.Label("No characters found in scene.");
            }
            else
            {
                for (int i = 0; i < _characterTargets.Count; i++)
                {
                    TargetEntry entry = _characterTargets[i];
                    if (entry.root == null) continue;
                    bool isCurrent = entry == target;
                    if (isCurrent) GUI.backgroundColor = new Color(0.45f, 0.75f, 1f, 1f);
                    if (GUILayout.Button(entry.displayName, GUILayout.Height(22)))
                    {
                        SelectTarget(entry);
                        _targetDropdownOpen = false;
                    }
                    GUI.backgroundColor = Color.white;
                }
            }
            GUILayout.EndScrollView();
        }

        // 1b. Voice Set Selector (from Assets/Materials/Dolls/Voices/<name>)
        GUILayout.BeginHorizontal();
        GUILayout.Label("Voice Set:", GUILayout.Width(68));
        string setLabel = _voiceSets.Count > 0
            ? (string.IsNullOrEmpty(_selectedVoiceSetName) ? "(Select Voice Set)" : _selectedVoiceSetName)
            : $"None found in {VOICES_ASSET_FOLDER}";
        if (GUILayout.Button((_voiceSetDropdownOpen ? "▲ " : "▼ ") + setLabel, GUILayout.ExpandWidth(true)))
        {
            _voiceSetDropdownOpen = !_voiceSetDropdownOpen;
            if (_voiceSetDropdownOpen)
            {
                _targetDropdownOpen = false;
                ScanVoiceSets();
            }
        }
        if (GUILayout.Button("↻", GUILayout.Width(26)))
        {
            ScanVoiceSets();
        }
        GUILayout.EndHorizontal();

        if (_voiceSetDropdownOpen)
        {
            _voiceSetScrollPos = GUILayout.BeginScrollView(_voiceSetScrollPos, GUI.skin.box, GUILayout.Height(110));
            if (_voiceSets.Count == 0)
            {
                GUILayout.Label($"Add voice folders to {VOICES_ASSET_FOLDER}/<voiceset>");
            }
            else
            {
                for (int i = 0; i < _voiceSets.Count; i++)
                {
                    VoiceSetData set = _voiceSets[i];
                    bool isCurrent = string.Equals(set.name, _selectedVoiceSetName, StringComparison.OrdinalIgnoreCase);
                    if (isCurrent) GUI.backgroundColor = new Color(0.35f, 0.85f, 0.55f, 1f);
                    if (GUILayout.Button($"{set.name} ({set.clipNames.Count} clips)", GUILayout.Height(22)))
                    {
                        SetActiveVoiceSet(set.name);
                        _voiceSetDropdownOpen = false;
                    }
                    GUI.backgroundColor = Color.white;
                }
            }
            GUILayout.EndScrollView();
        }
        GUILayout.EndVertical();

        // 2. Loop Master Controls
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.BeginHorizontal();
        if (!_isLoopRunning)
        {
            GUI.backgroundColor = new Color(0.3f, 0.9f, 0.4f);
            if (GUILayout.Button("START VOICE LOOP", GUILayout.Height(30))) StartVoiceLoop();
            GUI.backgroundColor = Color.white;
        }
        else
        {
            GUI.backgroundColor = new Color(1.0f, 0.35f, 0.35f);
            if (GUILayout.Button("STOP VOICE LOOP", GUILayout.Height(30))) StopVoiceLoop();
            GUI.backgroundColor = Color.white;
        }
        GUILayout.EndHorizontal();

        GUI.color = _isLoopRunning ? new Color(0.4f, 1.0f, 0.6f) : Color.gray;
        GUILayout.Label("Status: " + _loopStatusText, GUILayout.Height(20));
        GUI.color = Color.white;
        GUILayout.EndVertical();

        // 3. Interval
        GUILayout.BeginVertical(GUI.skin.box);
        DrawRangeSliders("Loop Interval (Post-Sound Wait)", ref minInterval, ref maxInterval, 0.1f, 10.0f, 0.5f, "s", 1.0f, 3.0f);
        GUILayout.EndVertical();

        // 4. Variation Ranges
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button((_showVariationRanges ? "▼ " : "► ") + "<b>Sound Variation Ranges</b>", richLabel, GUILayout.Height(20), GUILayout.ExpandWidth(true)))
        {
            _showVariationRanges = !_showVariationRanges;
        }
        if (GUILayout.Button(_showVariationRanges ? "Fold ▲" : "Unfold ▼", GUILayout.Width(70), GUILayout.Height(20)))
        {
            _showVariationRanges = !_showVariationRanges;
        }
        GUILayout.EndHorizontal();

        if (_showVariationRanges)
        {
            DrawRangeSliders("Duration Variation (Stretch/Compress)", ref minDuration, ref maxDuration, 0.50f, 2.00f, 0.05f, "x", 1.0f, 1.0f);
            DrawRangeSliders("Base Pitch Variation", ref minPitch, ref maxPitch, 0.60f, 1.40f, 0.02f, "x", 1.0f, 1.0f);

            enableIntonation = GUILayout.Toggle(enableIntonation, " Enable Intonation Curve (Dynamic Tone)", GUILayout.Height(20));
            if (enableIntonation)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Curve:", GUILayout.Width(45));
                for (int m = 0; m < IntonationModeLabels.Length; m++)
                {
                    if ((int)intonationMode == m) GUI.backgroundColor = new Color(0.35f, 0.85f, 1.0f);
                    if (GUILayout.Button(IntonationModeLabels[m], GUILayout.Height(20)))
                    {
                        intonationMode = (IntonationMode)m;
                    }
                    GUI.backgroundColor = Color.white;
                }
                GUILayout.EndHorizontal();

                DrawRangeSliders("Curve Depth Variation", ref minCurveDepth, ref maxCurveDepth, 0.05f, 1.00f, 0.05f, "%", 0.40f, 0.40f, isPercent: true);
            }
        }
        GUILayout.EndVertical();

        // 5. Presets
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button((_showPresetsSection ? "▼ " : "► ") + "<b>Voice Presets</b>", richLabel, GUILayout.Height(20), GUILayout.ExpandWidth(true)))
        {
            _showPresetsSection = !_showPresetsSection;
        }
        if (GUILayout.Button(_showPresetsSection ? "Fold ▲" : "Unfold ▼", GUILayout.Width(70), GUILayout.Height(20)))
        {
            _showPresetsSection = !_showPresetsSection;
        }
        GUILayout.EndHorizontal();

        if (_showPresetsSection)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Preset:", GUILayout.Width(50));
            if (_availablePresets.Count > 0)
            {
                if (GUILayout.Button("◀", GUILayout.Width(25), GUILayout.Height(22)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex - 1 + _availablePresets.Count) % _availablePresets.Count;
                    _presetNameInput = _availablePresets[_selectedPresetIndex];
                }
                string currentPresetName = (_selectedPresetIndex >= 0 && _selectedPresetIndex < _availablePresets.Count)
                    ? _availablePresets[_selectedPresetIndex] : "(None)";
                GUI.backgroundColor = new Color(0.25f, 0.55f, 0.85f);
                if (GUILayout.Button(currentPresetName, GUI.skin.box, GUILayout.Height(22), GUILayout.ExpandWidth(true)))
                {
                    _showPresetList = !_showPresetList;
                }
                GUI.backgroundColor = Color.white;
                if (GUILayout.Button("▶", GUILayout.Width(25), GUILayout.Height(22)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex + 1) % _availablePresets.Count;
                    _presetNameInput = _availablePresets[_selectedPresetIndex];
                }
                GUI.backgroundColor = new Color(0.3f, 0.85f, 0.4f);
                if (GUILayout.Button("LOAD", GUILayout.Width(55), GUILayout.Height(22))) LoadPresetByName(_availablePresets[_selectedPresetIndex]);
                GUI.backgroundColor = Color.white;
                GUI.backgroundColor = new Color(1.0f, 0.75f, 0.3f);
                if (GUILayout.Button("Overwrite", GUILayout.Width(70), GUILayout.Height(22))) SaveCurrentPreset(_availablePresets[_selectedPresetIndex]);
                GUI.backgroundColor = Color.white;
                GUI.backgroundColor = new Color(1.0f, 0.4f, 0.4f);
                if (GUILayout.Button("Del", GUILayout.Width(35), GUILayout.Height(22))) DeletePreset(_availablePresets[_selectedPresetIndex]);
                GUI.backgroundColor = Color.white;
            }
            else
            {
                GUILayout.Label("(No presets saved yet)", GUILayout.ExpandWidth(true));
            }
            GUILayout.EndHorizontal();

            if (_showPresetList && _availablePresets.Count > 0)
            {
                _presetScrollPos = GUILayout.BeginScrollView(_presetScrollPos, GUI.skin.box, GUILayout.Height(80));
                for (int p = 0; p < _availablePresets.Count; p++)
                {
                    if (p == _selectedPresetIndex) GUI.backgroundColor = new Color(0.3f, 0.85f, 1.0f);
                    if (GUILayout.Button(_availablePresets[p], GUILayout.Height(20)))
                    {
                        _selectedPresetIndex = p;
                        _presetNameInput = _availablePresets[p];
                        LoadPresetByName(_availablePresets[p]);
                        _showPresetList = false;
                    }
                    GUI.backgroundColor = Color.white;
                }
                GUILayout.EndScrollView();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Save As:", GUILayout.Width(55));
            _presetNameInput = GUILayout.TextField(_presetNameInput, GUILayout.Height(20), GUILayout.ExpandWidth(true));
            GUI.backgroundColor = new Color(0.35f, 0.75f, 1.0f);
            if (GUILayout.Button("Save New Preset", GUILayout.Width(125), GUILayout.Height(20))) SaveCurrentPreset(_presetNameInput);
            GUI.backgroundColor = Color.white;
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_presetFeedbackText) && Time.realtimeSinceStartup < _presetFeedbackTimer)
            {
                GUI.color = new Color(0.4f, 1.0f, 0.8f);
                GUILayout.Label("✔ " + _presetFeedbackText, GUILayout.Height(18));
                GUI.color = Color.white;
            }
        }
        GUILayout.EndVertical();

        // 6. Categories & Selection
        GUILayout.BeginHorizontal();
        for (int c = 0; c < CategoryNames.Length; c++)
        {
            if (_selectedCategoryIndex == c) GUI.backgroundColor = new Color(0.35f, 0.8f, 1.0f);
            if (GUILayout.Button(CategoryNames[c], GUILayout.Height(20)))
            {
                _selectedCategoryIndex = c;
                _voicesScrollPos = Vector2.zero;
            }
            GUI.backgroundColor = Color.white;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Select All", GUILayout.Height(22)))
        {
            for (int i = 0; i < _voiceItems.Count; i++)
                if (MatchesCategory(_voiceItems[i].fileName, _selectedCategoryIndex)) _voiceItems[i].isEnabled = true;
        }
        if (GUILayout.Button("Deselect All", GUILayout.Height(22)))
        {
            for (int i = 0; i < _voiceItems.Count; i++)
                if (MatchesCategory(_voiceItems[i].fileName, _selectedCategoryIndex)) _voiceItems[i].isEnabled = false;
        }
        if (GUILayout.Button("Invert Selection", GUILayout.Height(22)))
        {
            for (int i = 0; i < _voiceItems.Count; i++)
                if (MatchesCategory(_voiceItems[i].fileName, _selectedCategoryIndex)) _voiceItems[i].isEnabled = !_voiceItems[i].isEnabled;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Search:", GUILayout.Width(50));
        _searchFilter = GUILayout.TextField(_searchFilter, GUILayout.Height(20));
        if (GUILayout.Button("Clear", GUILayout.Width(45), GUILayout.Height(20))) _searchFilter = string.Empty;
        GUILayout.EndHorizontal();

        int enabledCount = 0;
        int visibleCount = 0;
        string lowerFilter = _searchFilter.Trim().ToLowerInvariant();
        for (int i = 0; i < _voiceItems.Count; i++)
        {
            if (_voiceItems[i].isEnabled) enabledCount++;
            if (MatchesCategory(_voiceItems[i].fileName, _selectedCategoryIndex) &&
                (string.IsNullOrEmpty(lowerFilter) || _voiceItems[i].fileName.ToLowerInvariant().Contains(lowerFilter)))
            {
                visibleCount++;
            }
        }
        GUILayout.Label($"Voice Lines: {visibleCount} visible / {_voiceItems.Count} total | {enabledCount} enabled in loop", GUILayout.Height(18));

        _voicesScrollPos = GUILayout.BeginScrollView(_voicesScrollPos, GUI.skin.box, GUILayout.MinHeight(120), GUILayout.ExpandHeight(true));
        for (int i = 0; i < _voiceItems.Count; i++)
        {
            VoiceItem item = _voiceItems[i];
            if (!MatchesCategory(item.fileName, _selectedCategoryIndex)) continue;
            if (!string.IsNullOrEmpty(lowerFilter) && !item.fileName.ToLowerInvariant().Contains(lowerFilter)) continue;

            bool isPlayingThis = _currentlyPlayingVoiceName == item.fileName;
            if (isPlayingThis) GUI.backgroundColor = new Color(0.2f, 0.8f, 1.0f);

            GUILayout.BeginHorizontal(GUI.skin.box, GUILayout.Height(26));
            string displayName = " " + item.fileName + (isPlayingThis ? " [PLAYING]" : string.Empty);
            if (isPlayingThis) GUI.color = Color.cyan;
            item.isEnabled = GUILayout.Toggle(item.isEnabled, displayName, GUILayout.ExpandWidth(true), GUILayout.Height(22));
            GUI.color = Color.white;

            GUI.enabled = target != null;
            if (GUILayout.Button("Play", GUILayout.Width(55), GUILayout.Height(22)))
            {
                PlayVoiceLine(target, item.fileName);
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUI.backgroundColor = Color.white;
        }
        GUILayout.EndScrollView();

        GUILayout.EndScrollView();
        GUILayout.EndVertical();

        GUI.DragWindow(new Rect(0, 0, _windowRect.width - 90, 26));
    }
}
