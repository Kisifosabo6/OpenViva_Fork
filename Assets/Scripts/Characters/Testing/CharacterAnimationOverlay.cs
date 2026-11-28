using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Viva.Interaction;

/// <summary>
/// Lightweight, self-contained OnGUI overlay for previewing any AnimationClip
/// from Resources/Animations/shinobu/BUILD/blender_exports on spawned characters.
/// Supports isolating facial blendshape curves while keeping the body standing still
/// and freezing the head/neck bones for easy inspection. Toggle visibility with F8.
/// </summary>
public class CharacterAnimationOverlay : MonoBehaviour
{
    private const string CLIPS_RESOURCE_PATH = "Animations/shinobu/BUILD/blender_exports";
    private const string BASE_CLIP_NAME = "stand_happy_idle_loop";

    [Header("Overlay Settings")]
    public bool showOverlay = true;
    public Key toggleKey = Key.F8;

    private AnimationClip[] _allClips = Array.Empty<AnimationClip>();
    private readonly List<AnimationClip> _filteredClips = new();
    private string _searchFilter = string.Empty;
    private bool _dropdownOpen = false;
    private Vector2 _scrollPos;
    private int _selectedClipIndex = -1;

    private bool _isolateFace = true;
    private bool _freezeHead = false;
    private bool _isPaused = false;

    private Animator _targetAnimator;
    private BlendshapeTranslator _targetTranslator;
    private RuntimeAnimatorController _originalController;
    private AnimatorOverrideController _overrideController;
    private AnimationClip _selectedClip;
    private string _activeClipName = "Default (Standing)";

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
    }

    private void OnDestroy()
    {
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

        if (_isolateFace && _selectedClip != null && _targetTranslator != null)
        {
            EnsureIsolatedProxy();
            if (!_isPaused && _selectedClip.length > 0.001f)
            {
                _isolatedSampleTime = (_isolatedSampleTime + Time.deltaTime) % _selectedClip.length;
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

    private Animator ResolveTargetAnimator()
    {
        if (CharacterSelectionManager.Instance != null && CharacterSelectionManager.Instance.SelectedCharacter != null)
        {
            Animator selAnim = CharacterSelectionManager.Instance.SelectedCharacter.GetComponentInChildren<Animator>(true);
            if (selAnim != null)
            {
                SetTargetAnimator(selAnim);
                return _targetAnimator;
            }
        }

        if (_targetAnimator != null) return _targetAnimator;

        BlendshapeTranslator translator = FindFirstObjectByType<BlendshapeTranslator>();
        if (translator != null)
        {
            Animator anim = translator.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                SetTargetAnimator(anim);
            }
        }

        return _targetAnimator;
    }

    public void SetTargetAnimator(Animator anim)
    {
        if (anim == null || anim == _targetAnimator) return;
        if (_targetTranslator != null) _targetTranslator.SetProxyOverride(null);

        _targetAnimator = anim;
        _targetTranslator = anim.GetComponentInParent<BlendshapeTranslator>() ?? anim.GetComponentInChildren<BlendshapeTranslator>(true);
        _originalController = anim.runtimeAnimatorController;
        _overrideController = null;
        _hasFrozenPose = false;
        _activeClipName = "Default (Standing)";
    }

    private void PlaySelectedClip(AnimationClip clip)
    {
        Animator anim = ResolveTargetAnimator();
        if (anim == null || clip == null) return;

        _selectedClip = clip;
        _isolatedSampleTime = 0f;
        _activeClipName = clip.name;

        if (_isolateFace)
        {
            RestoreDefaultBodyClip(anim);
            return;
        }

        ApplyFullBodyClip(anim, clip);
    }

    private void ApplyFullBodyClip(Animator anim, AnimationClip clip)
    {
        if (_originalController == null)
        {
            _originalController = anim.runtimeAnimatorController;
        }
        if (_originalController == null) return;

        if (_overrideController == null || _overrideController.runtimeAnimatorController != _originalController)
        {
            _overrideController = new AnimatorOverrideController(_originalController);
        }

        _overrideController[BASE_CLIP_NAME] = clip;
        anim.runtimeAnimatorController = _overrideController;
        anim.speed = _isPaused ? 0f : 1f;
        anim.Play("Standing", 0, 0f);
    }

    private void RestoreDefaultBodyClip(Animator anim)
    {
        if (anim != null && _originalController != null)
        {
            anim.runtimeAnimatorController = _originalController;
            anim.speed = _isPaused ? 0f : 1f;
            anim.Play("Standing", 0, 0f);
        }
    }

    private void ResetToDefault()
    {
        Animator anim = ResolveTargetAnimator();
        _selectedClip = null;
        _selectedClipIndex = -1;
        _isPaused = false;
        _activeClipName = "Default (Standing)";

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

        float width = 370f;
        float height = _dropdownOpen ? 500f : 230f;
        Rect panelRect = new Rect(12, 12, width, height);

        GUI.Box(panelRect, string.Empty);
        GUILayout.BeginArea(new Rect(panelRect.x + 8, panelRect.y + 6, panelRect.width - 16, panelRect.height - 12));

        GUILayout.BeginHorizontal();
        GUILayout.Label($"<b>Character Animations</b> ({_allClips.Length})", new GUIStyle(GUI.skin.label) { richText = true });
        if (GUILayout.Button("Hide (F8)", GUILayout.Width(75)))
        {
            showOverlay = false;
        }
        GUILayout.EndHorizontal();

        Animator target = ResolveTargetAnimator();
        string targetName = target != null ? target.transform.root.name : "None (spawn a character)";
        GUILayout.Label($"Target: {targetName} | Clip: {_activeClipName}");

        bool nextIsolate = GUILayout.Toggle(_isolateFace, " Isolate Face Only (Keep Standing Still)");
        if (nextIsolate != _isolateFace)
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
        }
        if (GUILayout.Button(_dropdownOpen ? "▲ Close" : "▼ Select", GUILayout.Width(80)))
        {
            _dropdownOpen = !_dropdownOpen;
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
            if (target != null) target.speed = _isPaused ? 0f : 1f;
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
