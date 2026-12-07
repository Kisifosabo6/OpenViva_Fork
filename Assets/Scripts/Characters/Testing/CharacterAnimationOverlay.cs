using FIMSpace.FProceduralAnimation;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;
using Viva.Dolls;
using Viva.Interaction;

/// <summary>
/// Lightweight, self-contained OnGUI overlay for previewing any AnimationClip
/// from Assets/Materials/Dolls/Animations (with Resources fallback) on Ragdoll, .viva,
/// and Steganograph (DollInstance) characters.
/// Toggle visibility with F8 (enabled via OpenViva > Dev > Animation Tester).
/// </summary>
public class CharacterAnimationOverlay : MonoBehaviour
{
    private const string NEB_CLIPS_ASSET_FOLDER = "Assets/Animations/Characters";
    private const string CLIPS_ASSET_FOLDER = "Assets/Materials/Dolls/Animations";
    private const string CLIPS_RESOURCE_PATH = "Animations/default/BUILD/blender_exports";

    private enum ClipSourceFilter
    {
        Both = 0,
        NebOnly = 1,
        DollOnly = 2
    }

    private sealed class TargetEntry
    {
        public Animator animator;
        public string displayName;
    }

    private sealed class ClipEntry
    {
        public AnimationClip clip;
        public string folder;
        public bool isNeb;
    }

    [Header("Overlay Settings")]
    public bool showOverlay = true;
    public bool isSecondaryFaceTester = false;
    public Key toggleKey = Key.F8;

    private ClipEntry[] _allClips = Array.Empty<ClipEntry>();
    private readonly List<ClipEntry> _filteredClips = new();
    private readonly List<string> _folderOptions = new();
    private readonly List<TargetEntry> _characterTargets = new();
    private ClipSourceFilter _clipSource = ClipSourceFilter.Both;
    private string _searchFilter = string.Empty;
    private int _selectedFolderIndex = 0; // 0 = All, 1 = Root Only (if subfolders exist), 2+ = Subfolder
    private bool _dropdownOpen = false;
    private bool _targetDropdownOpen = false;
    private bool _folderDropdownOpen = false;
    private Vector2 _scrollPos;
    private Vector2 _targetScrollPos;
    private Vector2 _folderScrollPos;
    private Vector2 _faceKeysScrollPos;
    private int _selectedClipIndex = -1;

    private bool _isolateFace = false;
    private bool _freezeHead = false;
    private bool _disableRagdollDuringPreview = true;
    private bool _isPaused = false;
    private float _playbackSpeed = 1f;

    private Animator _targetAnimator;
    private BlendshapeTranslator _targetTranslator;
    private CharacterAI _targetAI;
    private RagdollAnimator2 _targetRagdoll;
    private RagdollController _targetRagdollController;
    private bool _ragdollOverrideActive;
    private float _savedRagdollBlend;
    private bool _savedRagdollEnabled;
    private bool _aiOverridesActive;
    private bool _savedHeadTracking;
    private bool _savedBlinking;
    private bool _savedTranslatorBlinking;
    private bool _translatorOverrideActive;
    private CharacterInteractable _lastSceneSelection;
    private AnimationClip _selectedClip;
    private string _activeClipName = "Default (Idle)";

    private PlayableGraph _playableGraph;
    private AnimationClipPlayable _clipPlayable;

    private GameObject _isolatedProxyRoot;
    private SkinnedMeshRenderer _isolatedProxyRenderer;
    private SkinnedMeshRenderer _isolatedFaceProxyRenderer;
    private float _isolatedSampleTime;

    private Transform _headBone;
    private Transform _neckBone;
    private Quaternion _frozenHeadLocalRot;
    private Quaternion _frozenNeckLocalRot;
    private bool _hasFrozenPose;

    public void ConfigureAsSecondaryFaceTester()
    {
        isSecondaryFaceTester = true;
        toggleKey = Key.F9;
        _isolateFace = true;
    }

    private void ApplyTranslatorProxyOverride(SkinnedMeshRenderer proxy)
    {
        if (_targetTranslator == null) return;
        if (isSecondaryFaceTester)
        {
            _targetTranslator.SetSecondaryProxyOverride(proxy);
        }
        else
        {
            _targetTranslator.SetProxyOverride(proxy);
        }
    }

    private void Awake()
    {
        if (isSecondaryFaceTester)
        {
            _isolateFace = true;
            if (toggleKey == Key.F8) toggleKey = Key.F9;
        }
        LoadClips();
        RefreshCharacterList();
    }

    private void OnDestroy()
    {
        RestoreCharacterAIOverrides();
        DestroyPlayableGraph();
        ApplyTranslatorProxyOverride(null);
        if (_isolatedProxyRoot != null)
        {
            Destroy(_isolatedProxyRoot);
        }
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current[toggleKey].wasPressedThisFrame)
        {
            showOverlay = !showOverlay;
        }

        bool canIsolateFace = _isolateFace && _targetTranslator != null;
        if (!canIsolateFace && _playableGraph.IsValid() && _selectedClip != null && !_isPaused)
        {
            if (!_selectedClip.isLooping && _selectedClip.length > 0.001f && _clipPlayable.GetTime() >= _selectedClip.length)
            {
                _clipPlayable.SetTime(0d);
            }
        }

        if (_selectedClip != null && _targetTranslator != null)
        {
            EnsureIsolatedProxy();
            ResetIsolatedProxyWeights();
            if (canIsolateFace)
            {
                if (!_isPaused && _selectedClip.length > 0.001f)
                {
                    _isolatedSampleTime = (_isolatedSampleTime + Time.deltaTime * _playbackSpeed) % _selectedClip.length;
                }
            }
            else if (_playableGraph.IsValid() && _selectedClip.length > 0.001f)
            {
                _isolatedSampleTime = (float)(_clipPlayable.GetTime() % _selectedClip.length);
            }

            _selectedClip.SampleAnimation(_isolatedProxyRoot, _isolatedSampleTime);
            MergeFaceProxyIntoBodyProxy();
            ApplyTranslatorProxyOverride(_isolatedProxyRenderer);
        }
        else if (_targetTranslator != null)
        {
            ApplyTranslatorProxyOverride(null);
        }
    }

    private void LateUpdate()
    {
        if (_freezeHead && _targetAnimator != null && _targetAnimator.isHuman)
        {
            if (!_hasFrozenPose)
            {
                _headBone = _targetAnimator.GetBoneTransform(HumanBodyBones.Head);
                _neckBone = _targetAnimator.GetBoneTransform(HumanBodyBones.Neck);
                if (_headBone != null) _frozenHeadLocalRot = _headBone.localRotation;
                if (_neckBone != null) _frozenNeckLocalRot = _neckBone.localRotation;
                _hasFrozenPose = true;
            }
            if (_neckBone != null) _neckBone.localRotation = _frozenNeckLocalRot;
            if (_headBone != null) _headBone.localRotation = _frozenHeadLocalRot;
        }
        else
        {
            _hasFrozenPose = false;
        }
    }

    private void EnsureIsolatedProxy()
    {
        if (_isolatedProxyRoot != null) return;
        _isolatedProxyRoot = new GameObject("IsolatedFaceProxyRoot");
        _isolatedProxyRoot.hideFlags = HideFlags.HideAndDontSave;
        _isolatedProxyRenderer = BlendshapeTranslator.CreateProxyRenderer(_isolatedProxyRoot.transform, "body");
        _isolatedFaceProxyRenderer = BlendshapeTranslator.CreateProxyRenderer(_isolatedProxyRoot.transform, "Face");
    }

    private void MergeFaceProxyIntoBodyProxy()
    {
        if (_isolatedProxyRenderer == null || _isolatedFaceProxyRenderer == null) return;
        if (_isolatedProxyRenderer.sharedMesh == null || _isolatedFaceProxyRenderer.sharedMesh == null) return;

        int count = Mathf.Min(
            _isolatedProxyRenderer.sharedMesh.blendShapeCount,
            _isolatedFaceProxyRenderer.sharedMesh.blendShapeCount);

        for (int i = 0; i < count; i++)
        {
            float faceW = _isolatedFaceProxyRenderer.GetBlendShapeWeight(i);
            if (Mathf.Abs(faceW) > 0.01f)
            {
                float bodyW = _isolatedProxyRenderer.GetBlendShapeWeight(i);
                if (Mathf.Abs(faceW) > Mathf.Abs(bodyW))
                {
                    _isolatedProxyRenderer.SetBlendShapeWeight(i, faceW);
                }
            }
        }
    }

    private void ResetIsolatedProxyWeights()
    {
        if (_isolatedProxyRenderer != null && _isolatedProxyRenderer.sharedMesh != null)
        {
            int count = _isolatedProxyRenderer.sharedMesh.blendShapeCount;
            for (int i = 0; i < count; i++)
            {
                _isolatedProxyRenderer.SetBlendShapeWeight(i, 0f);
            }
        }
        if (_isolatedFaceProxyRenderer != null && _isolatedFaceProxyRenderer.sharedMesh != null)
        {
            int count = _isolatedFaceProxyRenderer.sharedMesh.blendShapeCount;
            for (int i = 0; i < count; i++)
            {
                _isolatedFaceProxyRenderer.SetBlendShapeWeight(i, 0f);
            }
        }
    }

    private void DestroyPlayableGraph()
    {
        if (_playableGraph.IsValid())
        {
            _playableGraph.Destroy();
        }
    }

    private void LoadClips()
    {
        var list = new List<ClipEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var subfolders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

#if UNITY_EDITOR
        LoadClipsFromEditorFolder(NEB_CLIPS_ASSET_FOLDER, true, list, seen, subfolders);
        int dollCountBefore = list.Count;
        LoadClipsFromEditorFolder(CLIPS_ASSET_FOLDER, false, list, seen, subfolders);
        bool loadedAnyDollClips = list.Count > dollCountBefore;
#else
        bool loadedAnyDollClips = false;
#endif

        if (!loadedAnyDollClips)
        {
            AnimationClip[] loaded = Resources.LoadAll<AnimationClip>(CLIPS_RESOURCE_PATH);
            for (int i = 0; i < loaded.Length; i++)
            {
                AnimationClip clip = loaded[i];
                if (clip == null || clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add("res:" + clip.name))
                {
                    list.Add(new ClipEntry { clip = clip, folder = string.Empty, isNeb = false });
                }
            }
        }

        _folderOptions.Clear();
        if (subfolders.Count > 0)
        {
            _folderOptions.Add("All Folders");
            _folderOptions.Add("Root Only");
            foreach (string sf in subfolders)
            {
                _folderOptions.Add(sf);
            }
        }
        if (_selectedFolderIndex >= _folderOptions.Count)
        {
            _selectedFolderIndex = 0;
        }

        list.Sort((a, b) =>
        {
            int cmp = string.Compare(a.clip.name, b.clip.name, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0) return cmp;
            return b.isNeb.CompareTo(a.isNeb); // NEB first when names match
        });
        _allClips = list.ToArray();
        ApplyFilter();
    }

#if UNITY_EDITOR
    private static void LoadClipsFromEditorFolder(
        string rootFolder,
        bool isNeb,
        List<ClipEntry> list,
        HashSet<string> seen,
        SortedSet<string> subfolders)
    {
        if (!UnityEditor.AssetDatabase.IsValidFolder(rootFolder)) return;

        string[] guids = UnityEditor.AssetDatabase.FindAssets("t:AnimationClip", new[] { rootFolder });
        string prefix = rootFolder.TrimEnd('/') + "/";
        for (int i = 0; i < guids.Length; i++)
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
            AnimationClip clip = UnityEditor.AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null || clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
            if (!seen.Add(path)) continue;

            string folder = string.Empty;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string rel = path.Substring(prefix.Length);
                int slash = rel.LastIndexOf('/');
                if (slash > 0)
                {
                    folder = rel.Substring(0, slash);
                    subfolders.Add(folder);
                }
            }
            list.Add(new ClipEntry { clip = clip, folder = folder, isNeb = isNeb });
        }
    }
#endif

    private void ApplyFilter()
    {
        _filteredClips.Clear();
        string q = _searchFilter?.Trim() ?? string.Empty;
        bool hasFolders = _folderOptions.Count > 0;
        string selectedFolder = (hasFolders && _selectedFolderIndex >= 2 && _selectedFolderIndex < _folderOptions.Count)
            ? _folderOptions[_selectedFolderIndex]
            : null;

        for (int i = 0; i < _allClips.Length; i++)
        {
            ClipEntry entry = _allClips[i];
            if (_clipSource == ClipSourceFilter.NebOnly && !entry.isNeb) continue;
            if (_clipSource == ClipSourceFilter.DollOnly && entry.isNeb) continue;

            if (hasFolders)
            {
                if (_selectedFolderIndex == 1 && !string.IsNullOrEmpty(entry.folder)) continue;
                if (selectedFolder != null && !string.Equals(entry.folder, selectedFolder, StringComparison.OrdinalIgnoreCase)) continue;
            }
            if (string.IsNullOrEmpty(q) || entry.clip.name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _filteredClips.Add(entry);
            }
        }
    }

    public void RefreshCharacterList()
    {
        _characterTargets.Clear();
        var seen = new HashSet<Animator>();
        Animator[] animators = FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

        for (int i = 0; i < animators.Length; i++)
        {
            Animator anim = animators[i];
            if (anim == null || !seen.Add(anim)) continue;

            DollInstance doll = anim.GetComponentInParent<DollInstance>() ?? anim.GetComponentInChildren<DollInstance>(true);
            CharacterAI ai = anim.GetComponentInParent<CharacterAI>() ?? anim.GetComponentInChildren<CharacterAI>(true);
            CharacterInteractable interactable = anim.GetComponentInParent<CharacterInteractable>() ?? anim.GetComponentInChildren<CharacterInteractable>(true);
            RagdollController ragdoll = anim.GetComponentInParent<RagdollController>() ?? anim.GetComponentInChildren<RagdollController>(true);
            BlendshapeTranslator translator = anim.GetComponentInParent<BlendshapeTranslator>() ?? anim.GetComponentInChildren<BlendshapeTranslator>(true);

            // Skip non-character animators (doors, props, UI, etc.)
            if (doll == null && ai == null && interactable == null && ragdoll == null && translator == null)
                continue;

            // Skip hidden mirror/viewport preview dolls
            if (ai != null && ai.isPreviewMode)
                continue;

            string tag = doll != null ? "Steganograph"
                       : ragdoll != null ? "Ragdoll"
                       : ".viva";

            string baseName = interactable != null && !string.IsNullOrEmpty(interactable.characterName)
                ? interactable.characterName
                : anim.transform.root.name;

            _characterTargets.Add(new TargetEntry
            {
                animator = anim,
                displayName = $"[{tag}] {baseName}"
            });
        }

        _characterTargets.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase));
    }

    private Animator ResolveTargetAnimator()
    {
        CharacterInteractable currentSelection = CharacterSelectionManager.Instance != null
            ? CharacterSelectionManager.Instance.SelectedCharacter
            : null;

        if (currentSelection != null && currentSelection != _lastSceneSelection)
        {
            _lastSceneSelection = currentSelection;
            Animator selAnim = currentSelection.GetComponentInChildren<Animator>(true);
            if (selAnim != null)
            {
                SetTargetAnimator(selAnim);
                return _targetAnimator;
            }
        }
        else if (currentSelection == null)
        {
            _lastSceneSelection = null;
        }

        if (_targetAnimator != null) return _targetAnimator;

        RefreshCharacterList();
        if (_characterTargets.Count > 0)
        {
            SetTargetAnimator(_characterTargets[0].animator);
        }

        return _targetAnimator;
    }

    private string GetTargetDisplayName(Animator target)
    {
        if (target == null) return "None (spawn a character)";
        for (int i = 0; i < _characterTargets.Count; i++)
        {
            if (_characterTargets[i].animator == target)
            {
                return _characterTargets[i].displayName;
            }
        }
        return target.transform.root.name;
    }

    private void ApplyCharacterAIOverrides()
    {
        if (_targetAI != null && !_aiOverridesActive)
        {
            _savedHeadTracking = _targetAI.enableHeadTracking;
            _savedBlinking = _targetAI.enableBlinking;
            _targetAI.enableHeadTracking = false;
            _targetAI.enableBlinking = false;
            _aiOverridesActive = true;
        }
        if (_targetTranslator != null && !_translatorOverrideActive)
        {
            _savedTranslatorBlinking = _targetTranslator.enableBlinking;
            _targetTranslator.enableBlinking = false;
            _translatorOverrideActive = true;
        }
        if (_disableRagdollDuringPreview && !_isolateFace && _targetRagdoll != null && !_ragdollOverrideActive)
        {
            _savedRagdollBlend = _targetRagdoll.RagdollBlend;
            _savedRagdollEnabled = _targetRagdoll.enabled;
            if (_targetRagdollController != null) _targetRagdollController.liveBlend = 0f;
            _targetRagdoll.RagdollBlend = 0f;
            _targetRagdoll.enabled = false;
            _ragdollOverrideActive = true;
        }
    }

    private void RestoreCharacterAIOverrides()
    {
        if (_targetAI != null && _aiOverridesActive)
        {
            _targetAI.enableHeadTracking = _savedHeadTracking;
            _targetAI.enableBlinking = _savedBlinking;
        }
        _aiOverridesActive = false;

        if (_targetTranslator != null && _translatorOverrideActive)
        {
            _targetTranslator.enableBlinking = _savedTranslatorBlinking;
        }
        _translatorOverrideActive = false;

        if (_targetRagdoll != null && _ragdollOverrideActive)
        {
            if (_targetRagdollController != null) _targetRagdollController.liveBlend = _savedRagdollBlend;
            _targetRagdoll.RagdollBlend = _savedRagdollBlend;
            _targetRagdoll.enabled = _savedRagdollEnabled;
        }
        _ragdollOverrideActive = false;
    }

    public void SetTargetAnimator(Animator anim)
    {
        if (anim == null || anim == _targetAnimator) return;

        RestoreCharacterAIOverrides();
        DestroyPlayableGraph();
        ApplyTranslatorProxyOverride(null);

        _targetAnimator = anim;
        _targetAI = anim.GetComponentInParent<CharacterAI>() ?? anim.GetComponentInChildren<CharacterAI>(true);
        _targetRagdoll = anim.GetComponentInParent<RagdollAnimator2>() ?? anim.GetComponentInChildren<RagdollAnimator2>(true);
        _targetRagdollController = anim.GetComponentInParent<RagdollController>() ?? anim.GetComponentInChildren<RagdollController>(true);
        _targetTranslator = anim.GetComponentInParent<BlendshapeTranslator>() ?? anim.GetComponentInChildren<BlendshapeTranslator>(true);
        if (_targetTranslator == null)
        {
            GameObject host = _targetAI != null ? _targetAI.gameObject : anim.transform.root.gameObject;
            _targetTranslator = host.AddComponent<BlendshapeTranslator>();
        }
        _targetTranslator.RefreshMappings();

        _hasFrozenPose = false;
        _selectedClip = null;
        _selectedClipIndex = -1;
        _isPaused = false;
        _activeClipName = "Default (Idle)";
        ResetIsolatedProxyWeights();
    }

    private void PlaySelectedClip(AnimationClip clip)
    {
        Animator anim = ResolveTargetAnimator();
        if (anim == null || clip == null) return;

        _selectedClip = clip;
        _isolatedSampleTime = 0f;
        _activeClipName = clip.name;
        ResetIsolatedProxyWeights();
        if (_targetTranslator != null)
        {
            _targetTranslator.RefreshMappings();
            _targetTranslator.ClearSourceWeights();
        }
        ApplyCharacterAIOverrides();

        if (_isolateFace && _targetTranslator != null)
        {
            if (!isSecondaryFaceTester)
            {
                RestoreDefaultBodyClip(anim);
            }
            return;
        }

        ApplyFullBodyClip(anim, clip);
    }

    private void ApplyFullBodyClip(Animator anim, AnimationClip clip)
    {
        if (anim == null || clip == null) return;

        DestroyPlayableGraph();
        _clipPlayable = AnimationPlayableUtilities.PlayClip(anim, clip, out _playableGraph);
        if (_playableGraph.IsValid())
        {
            _playableGraph.GetRootPlayable(0).SetSpeed(_isPaused ? 0d : _playbackSpeed);
        }
    }

    private void RestoreDefaultBodyClip(Animator anim)
    {
        DestroyPlayableGraph();
        if (anim != null)
        {
            anim.speed = _isPaused ? 0f : _playbackSpeed;
        }
    }

    private void ApplyPlaybackSpeed()
    {
        float effective = _isPaused ? 0f : _playbackSpeed;
        if (_playableGraph.IsValid())
        {
            _playableGraph.GetRootPlayable(0).SetSpeed(effective);
        }
        else if (_targetAnimator != null && !(isSecondaryFaceTester && _isolateFace))
        {
            _targetAnimator.speed = effective;
        }
    }

    private void ResetToDefault()
    {
        Animator anim = ResolveTargetAnimator();
        RestoreCharacterAIOverrides();
        _selectedClip = null;
        _selectedClipIndex = -1;
        _isPaused = false;
        _activeClipName = "Default (Idle)";
        ResetIsolatedProxyWeights();

        if (_targetTranslator != null)
        {
            ApplyTranslatorProxyOverride(null);
            _targetTranslator.ClearSourceWeights();
        }
        if (anim != null && !(isSecondaryFaceTester && _isolateFace))
        {
            RestoreDefaultBodyClip(anim);
        }
    }

    private void OnGUI()
    {
        if (!showOverlay)
        {
            Rect btnRect = isSecondaryFaceTester
                ? new Rect(148, 12, 135, 26)
                : new Rect(12, 12, 130, 26);
            string btnText = isSecondaryFaceTester
                ? $"Face Anim ({toggleKey})"
                : $"Animations ({toggleKey})";
            if (GUI.Button(btnRect, btnText))
            {
                showOverlay = true;
            }
            return;
        }

        float width = 390f;
        float baseHeight = _folderOptions.Count > 0 ? 400f : 372f;
        float height = (_dropdownOpen || _targetDropdownOpen || _folderDropdownOpen) ? 638f : baseHeight;
        float panelX = isSecondaryFaceTester
            ? Mathf.Max(12f, Mathf.Min(410f, Screen.width - width - 12f))
            : 12f;
        Rect panelRect = new Rect(panelX, 12, width, height);

        GUI.Box(panelRect, string.Empty);
        GUILayout.BeginArea(new Rect(panelRect.x + 8, panelRect.y + 6, panelRect.width - 16, panelRect.height - 12));

        GUILayout.BeginHorizontal();
        string headerTitle = isSecondaryFaceTester
            ? $"<b>Face Animations (Priority 2)</b> ({_allClips.Length})"
            : $"<b>Character Animations</b> ({_allClips.Length})";
        GUILayout.Label(headerTitle, new GUIStyle(GUI.skin.label) { richText = true });
        if (GUILayout.Button($"Hide ({toggleKey})", GUILayout.Width(75)))
        {
            showOverlay = false;
        }
        GUILayout.EndHorizontal();

        Animator target = ResolveTargetAnimator();
        string targetLabel = GetTargetDisplayName(target);

        GUILayout.BeginHorizontal();
        GUILayout.Label("Target:", GUILayout.Width(48));
        if (GUILayout.Button((_targetDropdownOpen ? "▲ " : "▼ ") + targetLabel, GUILayout.ExpandWidth(true)))
        {
            _targetDropdownOpen = !_targetDropdownOpen;
            if (_targetDropdownOpen)
            {
                _dropdownOpen = false;
                _folderDropdownOpen = false;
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
            _targetScrollPos = GUILayout.BeginScrollView(_targetScrollPos, GUI.skin.box, GUILayout.Height(140));
            if (_characterTargets.Count == 0)
            {
                GUILayout.Label("No characters found in scene.");
            }
            else
            {
                for (int i = 0; i < _characterTargets.Count; i++)
                {
                    TargetEntry entry = _characterTargets[i];
                    if (entry.animator == null) continue;
                    bool isCurrent = entry.animator == target;
                    if (isCurrent) GUI.backgroundColor = new Color(0.45f, 0.75f, 1f, 1f);

                    if (GUILayout.Button(entry.displayName, GUILayout.Height(22)))
                    {
                        SetTargetAnimator(entry.animator);
                        _targetDropdownOpen = false;
                    }

                    GUI.backgroundColor = Color.white;
                }
            }
            GUILayout.EndScrollView();
        }

        GUILayout.BeginHorizontal();
        GUILayout.Label("Source:", GUILayout.Width(48));
        ClipSourceFilter nextSource = (ClipSourceFilter)GUILayout.Toolbar(
            (int)_clipSource,
            new[] { "Both", "NEB (.viva)", "Doll" });
        if (nextSource != _clipSource)
        {
            _clipSource = nextSource;
            _selectedClipIndex = -1;
            ApplyFilter();
        }
        if (GUILayout.Button("↻", GUILayout.Width(26)))
        {
            LoadClips();
        }
        GUILayout.EndHorizontal();

        GUILayout.Label($"Clip: {_activeClipName}");

        bool hasTranslator = _targetTranslator != null;
        GUI.enabled = hasTranslator;
        string isolateLabel = hasTranslator
            ? " Isolate Face Only (Keep Standing Still)"
            : " Isolate Face Only (No BlendshapeTranslator)";
        bool nextIsolate = GUILayout.Toggle(_isolateFace, isolateLabel);
        GUI.enabled = true;
        if (nextIsolate != _isolateFace && hasTranslator)
        {
            _isolateFace = nextIsolate;
            if (_selectedClip != null && target != null)
            {
                if (_isolateFace) RestoreDefaultBodyClip(target);
                else ApplyFullBodyClip(target, _selectedClip);
            }
        }

        _freezeHead = GUILayout.Toggle(_freezeHead, " Freeze Head & Neck Rotation");

        bool nextDisableRagdoll = GUILayout.Toggle(_disableRagdollDuringPreview, " Disable Ragdoll During Full-Body Preview");
        if (nextDisableRagdoll != _disableRagdollDuringPreview)
        {
            _disableRagdollDuringPreview = nextDisableRagdoll;
            if (_targetRagdoll != null)
            {
                if (_disableRagdollDuringPreview && _selectedClip != null && !_isolateFace && !_ragdollOverrideActive)
                {
                    _savedRagdollBlend = _targetRagdoll.RagdollBlend;
                    _savedRagdollEnabled = _targetRagdoll.enabled;
                    if (_targetRagdollController != null) _targetRagdollController.liveBlend = 0f;
                    _targetRagdoll.RagdollBlend = 0f;
                    _targetRagdoll.enabled = false;
                    _ragdollOverrideActive = true;
                }
                else if (!_disableRagdollDuringPreview && _ragdollOverrideActive)
                {
                    if (_targetRagdollController != null) _targetRagdollController.liveBlend = _savedRagdollBlend;
                    _targetRagdoll.RagdollBlend = _savedRagdollBlend;
                    _targetRagdoll.enabled = _savedRagdollEnabled;
                    _ragdollOverrideActive = false;
                }
            }
        }

        string activeFace = _targetTranslator != null ? _targetTranslator.GetActiveSourceSummary() : "No Translator";
        _faceKeysScrollPos = GUILayout.BeginScrollView(_faceKeysScrollPos, GUI.skin.box, GUILayout.Height(46));
        GUILayout.Label($"Face Keys: {activeFace}", new GUIStyle(GUI.skin.label) { wordWrap = true });
        GUILayout.EndScrollView();

        GUILayout.BeginHorizontal();
        GUI.enabled = _targetTranslator != null;
        if (GUILayout.Button("Blink")) _targetTranslator.TriggerBlink();
        if (GUILayout.Button("Joy")) _targetTranslator.SetExpression("joy", 100f);
        if (GUILayout.Button("Angry")) _targetTranslator.SetExpression("angry", 100f);
        if (GUILayout.Button("Sad")) _targetTranslator.SetExpression("sorrow", 100f);
        if (GUILayout.Button("Mouth")) _targetTranslator.SetMouthOpen(100f);
        if (GUILayout.Button("Clear")) _targetTranslator.ClearSourceWeights();
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        if (_folderOptions.Count > 0)
        {
            string folderLabel = _folderOptions[_selectedFolderIndex];
            GUILayout.BeginHorizontal();
            GUILayout.Label("Folder:", GUILayout.Width(48));
            if (GUILayout.Button((_folderDropdownOpen ? "▲ " : "▼ ") + folderLabel, GUILayout.ExpandWidth(true)))
            {
                _folderDropdownOpen = !_folderDropdownOpen;
                if (_folderDropdownOpen)
                {
                    _dropdownOpen = false;
                    _targetDropdownOpen = false;
                }
            }
            GUILayout.EndHorizontal();

            if (_folderDropdownOpen)
            {
                _folderScrollPos = GUILayout.BeginScrollView(_folderScrollPos, GUI.skin.box, GUILayout.Height(110));
                for (int i = 0; i < _folderOptions.Count; i++)
                {
                    bool isCurrentFolder = i == _selectedFolderIndex;
                    if (isCurrentFolder) GUI.backgroundColor = new Color(0.45f, 0.75f, 1f, 1f);
                    if (GUILayout.Button(_folderOptions[i], GUILayout.Height(22)))
                    {
                        _selectedFolderIndex = i;
                        _selectedClipIndex = -1;
                        ApplyFilter();
                        _folderDropdownOpen = false;
                        _dropdownOpen = true;
                    }
                    GUI.backgroundColor = Color.white;
                }
                GUILayout.EndScrollView();
            }
        }

        GUILayout.BeginHorizontal();
        string nextFilter = GUILayout.TextField(_searchFilter, GUILayout.ExpandWidth(true));
        if (nextFilter != _searchFilter)
        {
            _searchFilter = nextFilter;
            ApplyFilter();
            _dropdownOpen = true;
            _targetDropdownOpen = false;
            _folderDropdownOpen = false;
        }
        if (GUILayout.Button(_dropdownOpen ? "▲ Close" : "▼ Select", GUILayout.Width(80)))
        {
            _dropdownOpen = !_dropdownOpen;
            if (_dropdownOpen)
            {
                _targetDropdownOpen = false;
                _folderDropdownOpen = false;
            }
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUI.enabled = target != null;
        if (GUILayout.Button("Reset Idle"))
        {
            ResetToDefault();
        }
        if (GUILayout.Button(_isPaused ? "Resume" : "Pause"))
        {
            _isPaused = !_isPaused;
            ApplyPlaybackSpeed();
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label($"Speed: {_playbackSpeed:0.00}x", GUILayout.Width(86));
        float nextSpeed = GUILayout.HorizontalSlider(_playbackSpeed, 0.1f, 4.0f);
        if (Mathf.Abs(nextSpeed - _playbackSpeed) > 0.001f)
        {
            _playbackSpeed = Mathf.Round(nextSpeed * 20f) / 20f;
            ApplyPlaybackSpeed();
        }
        if (GUILayout.Button("1x", GUILayout.Width(28))) { _playbackSpeed = 1f; ApplyPlaybackSpeed(); }
        if (GUILayout.Button("2x", GUILayout.Width(28))) { _playbackSpeed = 2f; ApplyPlaybackSpeed(); }
        if (GUILayout.Button("3x", GUILayout.Width(28))) { _playbackSpeed = 3f; ApplyPlaybackSpeed(); }
        GUILayout.EndHorizontal();

        if (_dropdownOpen)
        {
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUI.skin.box, GUILayout.ExpandHeight(true));
            for (int i = 0; i < _filteredClips.Count; i++)
            {
                ClipEntry entry = _filteredClips[i];
                AnimationClip clip = entry.clip;
                bool isSelected = i == _selectedClipIndex || clip == _selectedClip;
                if (isSelected)
                {
                    GUI.backgroundColor = new Color(0.45f, 0.75f, 1f, 1f);
                }

                string label = _clipSource == ClipSourceFilter.Both
                    ? $"[{(entry.isNeb ? "NEB" : "Doll")}] {clip.name}"
                    : clip.name;

                if (GUILayout.Button(label, GUILayout.Height(22)))
                {
                    _selectedClipIndex = i;
                    _activeClipName = label;
                    PlaySelectedClip(clip);
                    _activeClipName = label;
                }

                GUI.backgroundColor = Color.white;
            }
            GUILayout.EndScrollView();
        }

        GUILayout.EndArea();
    }
}
