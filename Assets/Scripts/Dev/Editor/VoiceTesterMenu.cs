#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace OpenViva.Dev
{
    [InitializeOnLoad]
    public static class VoiceTesterMenu
    {
        private const string PrefKey = "OpenViva_VoiceTester_Enabled";
        private const string MenuPath = "OpenViva/Dev/Voice Tester";
        private const string HostObjectName = "[Dev] VoiceTester";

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

        static VoiceTesterMenu()
        {
            EditorApplication.delayCall += () =>
            {
                Menu.SetChecked(MenuPath, IsEnabled);
            };
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(MenuPath, false, 102)]
        public static void ToggleVoiceTester()
        {
            IsEnabled = !IsEnabled;
        }

        [MenuItem(MenuPath, true)]
        public static bool ToggleVoiceTesterValidate()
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
                foreach (var overlay in Object.FindObjectsByType<CharacterVoiceOverlay>(FindObjectsInactive.Include, FindObjectsSortMode.None))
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

            CharacterVoiceOverlay existing = Object.FindFirstObjectByType<CharacterVoiceOverlay>(FindObjectsInactive.Include);
            if (existing != null)
            {
                existing.gameObject.SetActive(true);
                existing.enabled = true;
                existing.showOverlay = true;
                return;
            }

            var host = new GameObject(HostObjectName);
            Object.DontDestroyOnLoad(host);
            var overlay = host.AddComponent<CharacterVoiceOverlay>();
            overlay.showOverlay = true;
        }
    }
}
#endif
