#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Viva.Characters.Interactions;
using Viva.Dolls;

namespace OpenViva.Dev
{
    [InitializeOnLoad]
    public static class HeadpatInspector
    {
        private const string PrefKey = "OpenViva_HeadpatInspector_Enabled";
        private const string MenuPath = "Tools/OpenViva/Headpat Inspector";

        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                Menu.SetChecked(MenuPath, value);
                if (Application.isPlaying && value)
                {
                    EnsureRuntimeOverlayExists();
                }
            }
        }

        static HeadpatInspector()
        {
            EditorApplication.delayCall += () =>
            {
                Menu.SetChecked(MenuPath, IsEnabled);
            };
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(MenuPath, false, 101)]
        public static void ToggleInspector()
        {
            IsEnabled = !IsEnabled;
        }

        [MenuItem(MenuPath, true)]
        public static bool ToggleInspectorValidate()
        {
            Menu.SetChecked(MenuPath, IsEnabled);
            return true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && IsEnabled)
            {
                EnsureRuntimeOverlayExists();
            }
        }

        public static void EnsureRuntimeOverlayExists()
        {
            if (!Application.isPlaying) return;
            if (Object.FindFirstObjectByType<HeadpatInspectorRuntimeOverlay>() == null)
            {
                GameObject go = new GameObject("HeadpatInspectorRuntimeOverlay")
                {
                    hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild
                };
                go.AddComponent<HeadpatInspectorRuntimeOverlay>();
            }
        }

        public static void DrawGUIOverlay(float viewWidth, float viewHeight, HeadpatInteraction target)
        {
            float width = 290f;
            float height = target != null ? 245f : 72f;
            float margin = 12f;

            // Anchor to Top-Right (opposite CameraLightLevelIndicator at Bottom-Right)
            Rect rect = new Rect(viewWidth - width - margin, margin + 20f, width, height);

            GUI.color = new Color(0.08f, 0.08f, 0.08f, 0.88f);
            GUI.Box(rect, GUIContent.none);
            GUI.color = Color.white;

            GUILayout.BeginArea(new Rect(rect.x + 8f, rect.y + 6f, width - 16f, height - 12f));

            GUIStyle headerStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                normal = { textColor = new Color(0.75f, 0.9f, 1f) }
            };
            GUILayout.Label("HEADPAT INSPECTOR", headerStyle);

            if (target == null)
            {
                GUIStyle dimStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = Color.gray } };
                GUILayout.Label("No HeadpatInteraction found in scene.", dimStyle);
                GUILayout.EndArea();
                return;
            }

            string charType = GetCharacterTypeLabel(target);
            string activeTag = target.IsActive ? " [ACTIVE]" : "";
            GUIStyle subStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = target.IsActive ? new Color(0.5f, 1f, 0.6f) : new Color(0.8f, 0.8f, 0.8f) }
            };
            GUILayout.Label($"{target.name} ({charType}){activeTag}", subStyle);

            // Mood 0 - 120
            float mood = target.MoodScore;
            var status = target.MoodStatus;
            Color moodColor = status switch
            {
                HeadpatInteraction.CharacterMoodStatus.Angry => new Color(1f, 0.35f, 0.35f),
                HeadpatInteraction.CharacterMoodStatus.Neutral => new Color(0.95f, 0.85f, 0.4f),
                _ => new Color(0.4f, 0.95f, 0.55f)
            };

            GUIStyle moodStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 14,
                normal = { textColor = moodColor }
            };
            string tiredTag = target.IsTired ? "  [TIRED]" : "";
            GUILayout.Label($"Mood: {mood:F1} / 120  ({status}){tiredTag}", moodStyle);

            // Mood bar
            Rect barBg = GUILayoutUtility.GetRect(width - 16f, 8f);
            EditorGUI.DrawRect(barBg, new Color(0.2f, 0.2f, 0.2f, 1f));
            Rect barFill = new Rect(barBg.x, barBg.y, barBg.width * Mathf.Clamp01(mood / 120f), barBg.height);
            EditorGUI.DrawRect(barFill, moodColor);

            // Quick mood test buttons + Tired state toggle
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Angry", EditorStyles.miniButtonLeft))
            {
                target.MoodScore = 15f;
                if (!target.IsActive) target.ReturnCharacterToIdle();
            }
            if (GUILayout.Button("Neutral", EditorStyles.miniButtonMid))
            {
                target.MoodScore = 60f;
                if (!target.IsActive) target.ReturnCharacterToIdle();
            }
            if (GUILayout.Button("Happy", EditorStyles.miniButtonMid))
            {
                target.MoodScore = 100f;
                if (!target.IsActive) target.ReturnCharacterToIdle();
            }
            bool newTired = GUILayout.Toggle(target.IsTired, "Tired", EditorStyles.miniButtonRight);
            if (newTired != target.IsTired)
            {
                target.IsTired = newTired;
                if (!target.IsActive) target.ReturnCharacterToIdle();
            }
            GUILayout.EndHorizontal();

            // Performance & Speed
            Color perfColor = target.SpeedFeedback switch
            {
                "Just Right" => new Color(0.4f, 0.95f, 0.55f),
                "Too Rough!" => new Color(1f, 0.35f, 0.35f),
                "Pulling Too Hard!" => new Color(1f, 0.45f, 0.25f),
                "Overstimulated!" => new Color(1f, 0.5f, 0.25f),
                "Too Slow" => new Color(0.95f, 0.8f, 0.35f),
                _ => new Color(0.75f, 0.75f, 0.75f)
            };
            GUIStyle perfStyle = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = perfColor } };
            GUILayout.Label($"Performance: {target.PerformanceScore:F0}%  |  {target.SpeedFeedback}", perfStyle);

            GUIStyle detailStyle = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(0.82f, 0.82f, 0.82f) } };
            GUILayout.Label($"Speed: {target.LastForceMag:F3}  (Soft>{target.SoftPatThreshold:F2}, Rough>{target.RoughPatThreshold:F2})", detailStyle);
            GUILayout.Label($"Proper: {target.HeadpatProperValue:F2}  Rough: {target.HeadpatRoughnessValue:F2}  Tol: {target.RoughnessToleranceRemaining:F2}s", detailStyle);
            GUILayout.Label($"ProperTotal: {target.HeadpatProperTotal:F1}s  State: {target.ActiveAnimState}", detailStyle);

            GUILayout.EndArea();
        }

        private static string GetCharacterTypeLabel(HeadpatInteraction target)
        {
            if (target.GetComponent<DollInstance>() != null || target.GetComponentInChildren<DollInstance>() != null)
            {
                return "Doll";
            }
            var translator = target.GetComponentInChildren<BlendshapeTranslator>(true);
            if (translator != null)
            {
                foreach (var smr in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr.sharedMesh != null && smr.sharedMesh.GetBlendShapeIndex("jawOpen") >= 0 &&
                        smr.sharedMesh.GetBlendShapeIndex("eyeBlinkLeft") >= 0)
                    {
                        return "NEB .viva";
                    }
                }
                return "Non-NEB .viva";
            }
            return ".viva";
        }
    }

    public class HeadpatInspectorRuntimeOverlay : MonoBehaviour
    {
        private void OnGUI()
        {
            if (!HeadpatInspector.IsEnabled) return;

            HeadpatInteraction target = FindBestTarget();
            HeadpatInspector.DrawGUIOverlay(Screen.width, Screen.height, target);
        }

        private static HeadpatInteraction FindBestTarget()
        {
            HeadpatInteraction[] all = FindObjectsByType<HeadpatInteraction>(FindObjectsSortMode.None);
            if (all == null || all.Length == 0) return null;

            foreach (var hp in all)
            {
                if (hp != null && hp.IsActive) return hp;
            }

            Camera cam = Camera.main;
            if (cam == null) return all[0];

            HeadpatInteraction nearest = all[0];
            float bestDist = float.MaxValue;
            Vector3 camPos = cam.transform.position;
            foreach (var hp in all)
            {
                if (hp == null) continue;
                float d = (hp.transform.position - camPos).sqrMagnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    nearest = hp;
                }
            }
            return nearest;
        }
    }
}
#endif
