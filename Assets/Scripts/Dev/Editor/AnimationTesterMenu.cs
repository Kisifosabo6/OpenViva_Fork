#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace OpenViva.Dev
{
    [InitializeOnLoad]
    public static class AnimationTesterMenu
    {
        private const string PrefKey = "OpenViva_AnimationTester_Enabled";
        private const string MenuPath = "OpenViva/Dev/Animation Tester";
        private const string HostObjectName = "[Dev] AnimationTester";

        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(PrefKey, false);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                Menu.SetChecked(MenuPath, value);
                SyncRuntimeOverlay(value);
            }
        }

        static AnimationTesterMenu()
        {
            EditorApplication.delayCall += () =>
            {
                Menu.SetChecked(MenuPath, IsEnabled);
            };
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(MenuPath, false, 100)]
        public static void ToggleAnimationTester()
        {
            IsEnabled = !IsEnabled;
        }

        [MenuItem(MenuPath, true)]
        public static bool ToggleAnimationTesterValidate()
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

        private static void SyncRuntimeOverlay(bool enabled)
        {
            if (!Application.isPlaying) return;

            if (enabled)
            {
                EnsureRuntimeOverlayExists();
            }
            else
            {
                foreach (var overlay in Object.FindObjectsByType<CharacterAnimationOverlay>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (overlay.gameObject.name == HostObjectName)
                    {
                        Object.Destroy(overlay.gameObject);
                    }
                    else
                    {
                        Object.Destroy(overlay);
                    }
                }
            }
        }

        public static void EnsureRuntimeOverlayExists()
        {
            if (!Application.isPlaying) return;

            CharacterAnimationOverlay existing = Object.FindFirstObjectByType<CharacterAnimationOverlay>(FindObjectsInactive.Include);
            if (existing != null)
            {
                existing.gameObject.SetActive(true);
                existing.enabled = true;
                existing.showOverlay = true;
                return;
            }

            var host = new GameObject(HostObjectName);
            Object.DontDestroyOnLoad(host);
            var overlay = host.AddComponent<CharacterAnimationOverlay>();
            overlay.showOverlay = true;
        }
    }
}
#endif
