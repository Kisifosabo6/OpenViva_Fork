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
/// from Resources/Animations/shinobu/BUILD/blender_exports on Ragdoll, .viva,
/// and Steganograph (DollInstance) characters.
/// Toggle visibility with F8 (enabled via OpenViva > Dev > Animation Tester).
/// </summary>
public class CharacterAnimationOverlay : MonoBehaviour
{
    private const string CLIPS_RESOURCE_PATH = "Animations/shinobu/BUILD/blender_exports";

    private sealed class TargetEntry
    {
        public Animator animator;
        public string displayName;
    }

    [Header("Overlay Settings")]
    public bool showOverlay = true;
    public Key toggleKey = Key.F8;

    private AnimationClip[] _allClips = Array.Empty<AnimationClip>();
    private readonly List<AnimationClip> _filteredClips = new();
    private readonly List<TargetEntry> _characterTargets = new();
    private string _searchFilter = string.Empty;
    private bool _dropdownOpen = false;
    private bool _targetDropdownOpen = false;
    private Vector2 _scrollPos;
    private Vector2 _targetScrollPos;
    private int _selectedClipIndex = -1;

    private bool _isolateFace = false;
    private bool _freezeHead = false;
    private bool _isPaused = false;

    private Animator _targetAnimator;
    private BlendshapeTranslator _targetTranslator;
    private CharacterAI _targetAI;
    private bool _aiOverridesActive;
    private bool _savedHeadTracking;
    private bool _savedBlinking;
    private CharacterInteractable _lastSceneSelection;
    private AnimationClip _selectedClip;
    private string _activeClipName = "Default (Idle)";

    private PlayableGraph _playableGraph;
    private AnimationClipPlayable _clipPlayable;

    private GameObject _isolatedProxyRoot;
    private SkinnedMeshRenderer _isolatedProxyRenderer;
    private float _isolatedSampleTime;

    private Transform _headBone;
    private Transform _neckBone;
    private Quaternion _frozenHeadLocalRot;
    private Quaternion _frozenNeckLocalRot;
    private bool _hasFrozenPose;

    private void Awake()
    {
        LoadClips();
        RefreshCharacterList();
    }

    private void OnDestroy()
    {
        RestoreCharacterAIOverrides();
        DestroyPlayableGraph();
        if (_targetTranslator != null)
        {
            _targetTranslator.SetProxyOverride(null);
        }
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

        if (!showOverlay) return;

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
            if (canIsolateFace)
            {
                if (!_isPaused && _selectedClip.length > 0.001f)
                {
                    _isolatedSampleTime = (_isolatedSampleTime + Time.deltaTime) % _selectedClip.length;
                }
            }
            else if (_playableGraph.IsValid() && _selectedClip.length > 0.001f)
            {
                _isolatedSampleTime = (float)(_clipPlayable.GetTime() % _selectedClip.length);
            }

            _selectedClip.SampleAnimation(_isolatedProxyRoot, _isolatedSampleTime);
            _targetTranslator.SetProxyOverride(_isolatedProxyRenderer);
        }
        else if (_targetTranslator != null)
        {
            _targetTranslator.SetProxyOverride(null);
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
        _isolatedProxyRenderer = BlendshapeTranslator.CreateProxyRenderer(_isolatedProxyRoot.transform);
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
        AnimationClip[] loaded = Resources.LoadAll<AnimationClip>(CLIPS_RESOURCE_PATH);
        var list = new List<AnimationClip>(loaded.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < loaded.Length; i++)
        {
            AnimationClip clip = loaded[i];
            if (clip == null || clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(clip.name))
            {
                list.Add(clip);
            }
        }

        list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        _allClips = list.ToArray();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        _filteredClips.Clear();
        string q = _searchFilter?.Trim() ?? string.Empty;
        for (int i = 0; i < _allClips.Length; i++)
        {
            if (string.IsNullOrEmpty(q) || _allClips[i].name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _filteredClips.Add(_allClips[i]);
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
        if (_targetAI == null || _aiOverridesActive) return;
        _savedHeadTracking = _targetAI.enableHeadTracking;
        _savedBlinking = _targetAI.enableBlinking;
        _targetAI.enableHeadTracking = false;
        _targetAI.enableBlinking = false;
        _aiOverridesActive = true;
    }

    private void RestoreCharacterAIOverrides()
    {
        if (_targetAI != null && _aiOverridesActive)
        {
            _targetAI.enableHeadTracking = _savedHeadTracking;
            _targetAI.enableBlinking = _savedBlinking;
        }
        _aiOverridesActive = false;
    }

    public void SetTargetAnimator(Animator anim)
    {
        if (anim == null || anim == _targetAnimator) return;

        RestoreCharacterAIOverrides();
        DestroyPlayableGraph();
        if (_targetTranslator != null) _targetTranslator.SetProxyOverride(null);

        _targetAnimator = anim;
        _targetAI = anim.GetComponentInParent<CharacterAI>() ?? anim.GetComponentInChildren<CharacterAI>(true);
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
    }

    private void PlaySelectedClip(AnimationClip clip)
    {
        Animator anim = ResolveTargetAnimator();
        if (anim == null || clip == null) return;

        _selectedClip = clip;
        _isolatedSampleTime = 0f;
        _activeClipName = clip.name;
        ApplyCharacterAIOverrides();

        if (_isolateFace && _targetTranslator != null)
        {
            RestoreDefaultBodyClip(anim);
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
            _playableGraph.GetRootPlayable(0).SetSpeed(_isPaused ? 0d : 1d);
        }
    }

    private void RestoreDefaultBodyClip(Animator anim)
    {
        DestroyPlayableGraph();
        if (anim != null)
        {
            anim.speed = _isPaused ? 0f : 1f;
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

        if (_targetTranslator != null)
        {
            _targetTranslator.SetProxyOverride(null);
            _targetTranslator.ClearSourceWeights();
        }
        if (anim != null)
        {
            RestoreDefaultBodyClip(anim);
        }
    }

    private void OnGUI()
    {
        if (!showOverlay)
        {
            if (GUI.Button(new Rect(12, 12, 130, 26), $"Animations ({toggleKey})"))
            {
                showOverlay = true;
            }
            return;
        }

        float width = 390f;
        float height = (_dropdownOpen || _targetDropdownOpen) ? 520f : 255f;
        Rect panelRect = new Rect(12, 12, width, height);

        GUI.Box(panelRect, string.Empty);
        GUILayout.BeginArea(new Rect(panelRect.x + 8, panelRect.y + 6, panelRect.width - 16, panelRect.height - 12));

        GUILayout.BeginHorizontal();
        GUILayout.Label($"<b>Character Animations</b> ({_allClips.Length})", new GUIStyle(GUI.skin.label) { richText = true });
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

        string activeFace = _targetTranslator != null ? _targetTranslator.GetActiveSourceSummary() : "No Translator";
        GUILayout.Label($"Face Keys: {activeFace}");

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

        GUILayout.BeginHorizontal();
        string nextFilter = GUILayout.TextField(_searchFilter, GUILayout.ExpandWidth(true));
        if (nextFilter != _searchFilter)
        {
            _searchFilter = nextFilter;
            ApplyFilter();
            _dropdownOpen = true;
            _targetDropdownOpen = false;
        }
        if (GUILayout.Button(_dropdownOpen ? "▲ Close" : "▼ Select", GUILayout.Width(80)))
        {
            _dropdownOpen = !_dropdownOpen;
            if (_dropdownOpen) _targetDropdownOpen = false;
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
            if (_playableGraph.IsValid())
            {
                _playableGraph.GetRootPlayable(0).SetSpeed(_isPaused ? 0d : 1d);
            }
            else if (target != null)
            {
                target.speed = _isPaused ? 0f : 1f;
            }
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        if (_dropdownOpen)
        {
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUI.skin.box, GUILayout.ExpandHeight(true));
            for (int i = 0; i < _filteredClips.Count; i++)
            {
                AnimationClip clip = _filteredClips[i];
                bool isSelected = i == _selectedClipIndex || clip.name == _activeClipName;
                if (isSelected)
                {
                    GUI.backgroundColor = new Color(0.45f, 0.75f, 1f, 1f);
                }

                if (GUILayout.Button(clip.name, GUILayout.Height(22)))
                {
                    _selectedClipIndex = i;
                    PlaySelectedClip(clip);
                }

                GUI.backgroundColor = Color.white;
            }
            GUILayout.EndScrollView();
        }

        GUILayout.EndArea();
    }
}
