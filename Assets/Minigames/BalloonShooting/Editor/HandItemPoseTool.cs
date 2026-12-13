using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Viva.Interaction;

namespace Viva.Minigames.BalloonShooting.Editor
{
    /// <summary>
    /// Live Play Mode Editor tool for tuning IItemInteractable hold offsets
    /// (BowController / ArrowProjectile) and hand .anim poses directly on the active Player rig,
    /// with Freeze Hand & Item support and automatic prefab saving on Play Mode exit.
    /// </summary>
    public class HandItemPoseTool : EditorWindow
    {
        private const string PrefKeyPending = "HandItemPoseTool_PendingSave";
        private const string PrefKeyPath = "HandItemPoseTool_PendingPath";
        private const string PrefKeyPos = "HandItemPoseTool_PendingPos";
        private const string PrefKeyEuler = "HandItemPoseTool_PendingEuler";

        private HandSide _itemHand = HandSide.Left;

        private AnimationClip _animClip;
        private float _clipTimeNormalized;
        private bool _autoSampleClip = true;

        private GameObject _itemPrefab;
        private Vector3 _holdLocalPosition;
        private Vector3 _holdLocalEuler;
        private bool _mirrorRightHand = true;

        private Transform _wristL;
        private Transform _wristR;
        private GameObject _liveHeldGo;

        private bool _isFrozen;
        private Behaviour _frozenWristTpd;
        private Behaviour _frozenHandAlignment;
        private bool _prevHandleLook;
        private bool _prevHandleMovement;

        private Vector2 _scroll;

        [MenuItem("OpenViva/Minigames/Hand & Item Pose Studio")]
        public static void ShowWindow()
        {
            var win = GetWindow<HandItemPoseTool>("Hand & Item Pose");
            win.minSize = new Vector2(360f, 440f);
        }

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += SyncFromSceneGizmo;
            RestoreFromSessionState();
        }

        private void OnDisable()
        {
            SetFreeze(false);
        }

        private void OnDestroy()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.update -= SyncFromSceneGizmo;
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                SetFreeze(false);
                _wristL = null;
                _wristR = null;
                _liveHeldGo = null;
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                RestoreFromSessionState();
            }
            Repaint();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            if (Application.isPlaying)
            {
                DrawPlayModeUI();
            }
            else
            {
                DrawEditModeUI();
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawEditModeUI()
        {
            EditorGUILayout.LabelField("Hand & Item Pose Studio", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Enter Play Mode (KB or VR) and grab an item to detect its prefab and tune offsets / .anim finger poses live on the actual Player hands.",
                MessageType.Info);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Prefab Offset (Edit Mode)", EditorStyles.boldLabel);

            _itemPrefab = (GameObject)EditorGUILayout.ObjectField("Item Prefab", _itemPrefab, typeof(GameObject), false);

            _holdLocalPosition = EditorGUILayout.Vector3Field("Hold Local Position", _holdLocalPosition);
            _holdLocalEuler = EditorGUILayout.Vector3Field("Hold Local Euler", _holdLocalEuler);

            GUI.enabled = _itemPrefab != null;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Load From Prefab"))
            {
                LoadOffsetsFromPrefab();
            }
            if (GUILayout.Button("Save Offset -> Prefab"))
            {
                SaveOffsetsToPrefab();
            }
            EditorGUILayout.EndHorizontal();
            GUI.enabled = true;
        }

        private void DrawPlayModeUI()
        {
            EditorGUILayout.LabelField("Hand & Item Pose Studio (LIVE PLAY MODE)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Grab any Bow or Arrow in VR/KB, click 'Detect Held Item & Live Hands', optionally 'Freeze Hand & Item', then tune offsets or finger bones.",
                MessageType.Info);

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Detect Held Item & Live Hands"))
            {
                DetectLiveHeldItem();
            }
            GUI.enabled = GetActiveWristForAnim() != null;
            Color prevBg = GUI.backgroundColor;
            if (_isFrozen) GUI.backgroundColor = new Color(0.45f, 0.85f, 1f);
            if (GUILayout.Button(_isFrozen ? "Unfreeze Hand & Item" : "Freeze Hand & Item"))
            {
                SetFreeze(!_isFrozen);
            }
            GUI.backgroundColor = prevBg;
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            if (_liveHeldGo != null)
            {
                EditorGUILayout.LabelField("Live Held Object:", _liveHeldGo.name);
                EditorGUILayout.LabelField("Detected Hand:", _itemHand.ToString());
                if (_itemPrefab != null)
                {
                    EditorGUILayout.ObjectField("Source Prefab", _itemPrefab, typeof(GameObject), false);
                }
            }
            else
            {
                EditorGUILayout.HelpBox("No held BowController or ArrowProjectile detected yet.", MessageType.Warning);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("1. Live Item Offset", EditorStyles.boldLabel);
            _mirrorRightHand = EditorGUILayout.Toggle("Mirror Right Hand", _mirrorRightHand);

            EditorGUI.BeginChangeCheck();
            _holdLocalPosition = EditorGUILayout.Vector3Field("Hold Local Position", _holdLocalPosition);
            _holdLocalEuler = EditorGUILayout.Vector3Field("Hold Local Euler", _holdLocalEuler);
            if (EditorGUI.EndChangeCheck() && _liveHeldGo != null && IsLiveItemStillHeld())
            {
                ApplyLiveItemOffset();
            }

            GUI.enabled = _itemPrefab != null;
            if (GUILayout.Button("Save Offset -> Prefab Now"))
            {
                SaveOffsetsToPrefab();
                SessionState.SetBool(PrefKeyPending, false);
            }
            GUI.enabled = true;

            if (SessionState.GetBool(PrefKeyPending, false))
            {
                EditorGUILayout.HelpBox("Offsets kept in SessionState — when you exit Play Mode, click 'Save Offset -> Prefab' to apply.", MessageType.None);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("2. Live Hand Pose (.anim)", EditorStyles.boldLabel);

            Transform wristTarget = GetActiveWristForAnim();

            EditorGUI.BeginChangeCheck();
            _animClip = (AnimationClip)EditorGUILayout.ObjectField("Animation Clip", _animClip, typeof(AnimationClip), false);
            _clipTimeNormalized = EditorGUILayout.Slider("Sample Time", _clipTimeNormalized, 0f, 1f);
            _autoSampleClip = EditorGUILayout.Toggle("Auto Sample", _autoSampleClip);
            if (EditorGUI.EndChangeCheck() && _autoSampleClip && wristTarget != null && _animClip != null)
            {
                SampleClipOnWrist(wristTarget);
            }

            GUI.enabled = wristTarget != null && _animClip != null;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Sample Clip"))
            {
                SampleClipOnWrist(wristTarget);
            }
            if (GUILayout.Button("Save Finger Poses -> .anim"))
            {
                SaveFingerPosesToClip(_animClip, wristTarget);
            }
            EditorGUILayout.EndHorizontal();
            GUI.enabled = wristTarget != null;
            if (GUILayout.Button("Create New .anim From Current Fingers"))
            {
                CreateNewClipFromCurrentFingers(wristTarget);
            }
            GUI.enabled = true;
        }

        private void SetFreeze(bool freeze)
        {
            if (_isFrozen == freeze) return;

            if (freeze)
            {
                Transform wrist = GetActiveWristForAnim();
                if (wrist == null) return;

                var tpd = wrist.GetComponent("TrackedPoseDriver") as Behaviour;
                if (tpd != null && tpd.enabled)
                {
                    tpd.enabled = false;
                    _frozenWristTpd = tpd;
                }

                var align = FindFirstObjectByType<VRHandAlignment>();
                if (align != null && align.enabled)
                {
                    align.enabled = false;
                    _frozenHandAlignment = align;
                }

                _prevHandleLook = Globals.handleKBLook;
                _prevHandleMovement = Globals.handleMovement;
                Globals.handleKBLook = false;
                Globals.handleMovement = false;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                _isFrozen = true;

                if (_liveHeldGo != null)
                {
                    Selection.activeGameObject = _liveHeldGo;
                    SceneView.FrameLastActiveSceneView();
                }
            }
            else
            {
                if (_frozenWristTpd != null) _frozenWristTpd.enabled = true;
                if (_frozenHandAlignment != null) _frozenHandAlignment.enabled = true;
                _frozenWristTpd = null;
                _frozenHandAlignment = null;

                if (Application.isPlaying)
                {
                    Globals.handleKBLook = _prevHandleLook;
                    Globals.handleMovement = _prevHandleMovement;
                }
                _isFrozen = false;
            }
        }

        private bool IsLiveItemStillHeld()
        {
            if (_liveHeldGo == null || _liveHeldGo.transform.parent == null) return false;
            var bow = _liveHeldGo.GetComponent<BowController>();
            if (bow != null) return bow.IsHeld;
            var arrow = _liveHeldGo.GetComponent<ArrowProjectile>();
            if (arrow != null) return arrow.IsHeld;
            return false;
        }

        private void SyncFromSceneGizmo()
        {
            if (!Application.isPlaying || !IsLiveItemStillHeld()) return;

            bool mirror = _mirrorRightHand && _itemHand == HandSide.Right;
            Vector3 rawPos = _liveHeldGo.transform.localPosition;
            Vector3 rawEuler = _liveHeldGo.transform.localEulerAngles;

            Vector3 unmirroredPos = mirror ? new Vector3(-rawPos.x, rawPos.y, rawPos.z) : rawPos;
            Vector3 unmirroredEuler = mirror ? new Vector3(rawEuler.x, -rawEuler.y, -rawEuler.z) : rawEuler;

            if ((unmirroredPos - _holdLocalPosition).sqrMagnitude > 0.0000001f ||
                Quaternion.Angle(Quaternion.Euler(unmirroredEuler), Quaternion.Euler(_holdLocalEuler)) > 0.01f)
            {
                _holdLocalPosition = unmirroredPos;
                _holdLocalEuler = unmirroredEuler;

                var comp = FindHoldOffsetComponent(_liveHeldGo);
                if (comp != null)
                {
                    var so = new SerializedObject(comp);
                    var posProp = so.FindProperty("holdLocalPosition");
                    var eulerProp = so.FindProperty("holdLocalEuler");
                    if (posProp != null) posProp.vector3Value = _holdLocalPosition;
                    if (eulerProp != null) eulerProp.vector3Value = _holdLocalEuler;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                if (_itemPrefab != null)
                {
                    QueuePendingSave(AssetDatabase.GetAssetPath(_itemPrefab), _holdLocalPosition, _holdLocalEuler);
                }

                Repaint();
            }
        }

        private void DetectLiveHeldItem()
        {
            _liveHeldGo = null;

            var detector = FindFirstObjectByType<SmartTargetDetector>();
            if (detector != null)
            {
                if (detector.leftHandTransform != null)
                {
                    Transform handL = detector.leftHandTransform.parent;
                    _wristL = handL != null ? handL.parent : null;
                }
                if (detector.rightHandTransform != null)
                {
                    Transform handR = detector.rightHandTransform.parent;
                    _wristR = handR != null ? handR.parent : null;
                }
            }

            foreach (var bow in FindObjectsByType<BowController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (bow.IsHeld)
                {
                    BindLiveItem(bow.gameObject, bow, bow.HeldHand);
                    return;
                }
            }

            foreach (var arrow in FindObjectsByType<ArrowProjectile>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (arrow.IsHeld)
                {
                    BindLiveItem(arrow.gameObject, arrow, arrow.HeldHand);
                    return;
                }
            }

            // Fallback: check any child currently attached to handTarget_l / handTarget_r (KB or VR)
            if (detector != null)
            {
                if (TryBindChildOfTarget(detector.leftHandTransform, HandSide.Left)) return;
                if (TryBindChildOfTarget(detector.rightHandTransform, HandSide.Right)) return;
            }

            Debug.LogWarning("[HandItemPoseTool] No held item found on BowController, ArrowProjectile, or handTarget_l/r.");
        }

        private bool TryBindChildOfTarget(Transform handTarget, HandSide hand)
        {
            if (handTarget == null) return false;
            for (int i = 0; i < handTarget.childCount; i++)
            {
                Transform child = handTarget.GetChild(i);
                var comp = FindHoldOffsetComponent(child.gameObject);
                if (comp != null)
                {
                    BindLiveItem(child.gameObject, comp, hand);
                    return true;
                }
            }
            return false;
        }

        private void BindLiveItem(GameObject go, Component comp, HandSide hand)
        {
            _liveHeldGo = go;
            _itemHand = hand == HandSide.Any ? HandSide.Left : hand;

            var orig = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go)
                       ?? PrefabUtility.GetCorrespondingObjectFromSource(go);
            if (orig != null)
            {
                string path = AssetDatabase.GetAssetPath(orig);
                if (!string.IsNullOrEmpty(path))
                {
                    _itemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                }
            }

            var so = new SerializedObject(comp);
            var posProp = so.FindProperty("holdLocalPosition");
            var eulerProp = so.FindProperty("holdLocalEuler");
            if (posProp != null) _holdLocalPosition = posProp.vector3Value;
            if (eulerProp != null) _holdLocalEuler = eulerProp.vector3Value;

            if (_itemPrefab != null)
            {
                QueuePendingSave(AssetDatabase.GetAssetPath(_itemPrefab), _holdLocalPosition, _holdLocalEuler);
            }
        }

        private void ApplyLiveItemOffset()
        {
            if (_liveHeldGo == null) return;

            bool mirror = _mirrorRightHand && _itemHand == HandSide.Right;
            Vector3 pos = mirror
                ? new Vector3(-_holdLocalPosition.x, _holdLocalPosition.y, _holdLocalPosition.z)
                : _holdLocalPosition;
            Vector3 euler = mirror
                ? new Vector3(_holdLocalEuler.x, -_holdLocalEuler.y, -_holdLocalEuler.z)
                : _holdLocalEuler;

            _liveHeldGo.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(euler));

            var comp = FindHoldOffsetComponent(_liveHeldGo);
            if (comp != null)
            {
                var so = new SerializedObject(comp);
                var posProp = so.FindProperty("holdLocalPosition");
                var eulerProp = so.FindProperty("holdLocalEuler");
                if (posProp != null) posProp.vector3Value = _holdLocalPosition;
                if (eulerProp != null) eulerProp.vector3Value = _holdLocalEuler;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            if (_itemPrefab != null)
            {
                QueuePendingSave(AssetDatabase.GetAssetPath(_itemPrefab), _holdLocalPosition, _holdLocalEuler);
            }
        }

        private Transform GetActiveWristForAnim()
        {
            if (_itemHand == HandSide.Right && _wristR != null) return _wristR;
            if (_wristL != null) return _wristL;
            return _wristR;
        }

        private void SampleClipOnWrist(Transform wrist)
        {
            if (wrist == null || _animClip == null) return;
            _animClip.SampleAnimation(wrist.gameObject, _clipTimeNormalized * _animClip.length);
            SceneView.RepaintAll();
        }

        private void SaveFingerPosesToClip(AnimationClip clip, Transform wrist)
        {
            if (wrist == null || clip == null) return;

            Undo.RecordObject(clip, "Save Finger Poses to AnimationClip");
            Transform handRoot = FindChild(wrist, "hand_l", "hand_r") ?? wrist;
            var bones = new List<Transform>();
            CollectChildrenRecursive(handRoot, bones);

            foreach (Transform bone in bones)
            {
                string path = AnimationUtility.CalculateTransformPath(bone, wrist);
                Quaternion rot = bone.localRotation;
                SetConstantCurve(clip, path, "m_LocalRotation.x", rot.x);
                SetConstantCurve(clip, path, "m_LocalRotation.y", rot.y);
                SetConstantCurve(clip, path, "m_LocalRotation.z", rot.z);
                SetConstantCurve(clip, path, "m_LocalRotation.w", rot.w);
            }

            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssets();
            Debug.Log($"[HandItemPoseTool] Saved {bones.Count} finger bone rotations to {AssetDatabase.GetAssetPath(clip)}");
        }

        private void CreateNewClipFromCurrentFingers(Transform wrist)
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Create Hand Pose Clip",
                "newHandPose",
                "anim",
                "Choose where to save the new .anim pose",
                "Assets/Minigames/BalloonShooting/Animations");

            if (string.IsNullOrEmpty(path)) return;

            var clip = new AnimationClip { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(clip, path);
            SaveFingerPosesToClip(clip, wrist);
            _animClip = clip;
        }

        private static void CollectChildrenRecursive(Transform root, List<Transform> list)
        {
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child.name.StartsWith("handTarget", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(child);
                CollectChildrenRecursive(child, list);
            }
        }

        private static void SetConstantCurve(AnimationClip clip, string path, string property, float value)
        {
            var curve = AnimationCurve.Constant(0f, 0.1f, value);
            clip.SetCurve(path, typeof(Transform), property, curve);
        }

        private void RestoreFromSessionState()
        {
            if (!SessionState.GetBool(PrefKeyPending, false)) return;

            string path = SessionState.GetString(PrefKeyPath, "");
            if (!string.IsNullOrEmpty(path))
            {
                _itemPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
            _holdLocalPosition = ParseVec3(SessionState.GetString(PrefKeyPos, ""));
            _holdLocalEuler = ParseVec3(SessionState.GetString(PrefKeyEuler, ""));
        }

        private void QueuePendingSave(string path, Vector3 pos, Vector3 euler)
        {
            if (string.IsNullOrEmpty(path)) return;

            SessionState.SetBool(PrefKeyPending, true);
            SessionState.SetString(PrefKeyPath, path);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            SessionState.SetString(PrefKeyPos, $"{pos.x.ToString("R", inv)},{pos.y.ToString("R", inv)},{pos.z.ToString("R", inv)}");
            SessionState.SetString(PrefKeyEuler, $"{euler.x.ToString("R", inv)},{euler.y.ToString("R", inv)},{euler.z.ToString("R", inv)}");
        }

        private static Vector3 ParseVec3(string s)
        {
            if (string.IsNullOrEmpty(s)) return Vector3.zero;
            var parts = s.Split(',');
            if (parts.Length != 3) return Vector3.zero;
            float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x);
            float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y);
            float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z);
            return new Vector3(x, y, z);
        }

        private void LoadOffsetsFromPrefab()
        {
            if (_itemPrefab == null) return;

            Component targetComp = FindHoldOffsetComponent(_itemPrefab);
            if (targetComp == null) return;

            var so = new SerializedObject(targetComp);
            var posProp = so.FindProperty("holdLocalPosition");
            var eulerProp = so.FindProperty("holdLocalEuler");
            if (posProp != null) _holdLocalPosition = posProp.vector3Value;
            if (eulerProp != null) _holdLocalEuler = eulerProp.vector3Value;
        }

        private void SaveOffsetsToPrefab()
        {
            if (_itemPrefab == null) return;
            SaveOffsetsToPrefabPath(AssetDatabase.GetAssetPath(_itemPrefab), _holdLocalPosition, _holdLocalEuler);
        }

        private static void SaveOffsetsToPrefabPath(string prefabPath, Vector3 pos, Vector3 euler)
        {
            if (string.IsNullOrEmpty(prefabPath)) return;

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Component targetComp = FindHoldOffsetComponent(root);
                if (targetComp == null)
                {
                    Debug.LogWarning($"[HandItemPoseTool] No BowController or ArrowProjectile found on {prefabPath}");
                    return;
                }

                var so = new SerializedObject(targetComp);
                var posProp = so.FindProperty("holdLocalPosition");
                var eulerProp = so.FindProperty("holdLocalEuler");
                if (posProp != null) posProp.vector3Value = pos;
                if (eulerProp != null) eulerProp.vector3Value = euler;
                so.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[HandItemPoseTool] Saved holdLocalPosition={pos}, holdLocalEuler={euler} to {prefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Component FindHoldOffsetComponent(GameObject go)
        {
            var bow = go.GetComponent<BowController>();
            if (bow != null) return bow;
            return go.GetComponent<ArrowProjectile>();
        }

        private static Transform FindChild(Transform parent, params string[] names)
        {
            if (parent == null) return null;
            foreach (string n in names)
            {
                if (parent.name.Equals(n, StringComparison.OrdinalIgnoreCase)) return parent;
            }
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindChild(parent.GetChild(i), names);
                if (found != null) return found;
            }
            return null;
        }
    }
}
