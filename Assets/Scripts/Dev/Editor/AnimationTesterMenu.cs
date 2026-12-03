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

        private const string FacePrefKey = "OpenViva_FaceAnimationTester_Enabled";
        private const string FaceMenuPath = "OpenViva/Dev/Face Animation Tester";
        private const string FaceHostObjectName = "[Dev] FaceAnimationTester";

        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(PrefKey, false);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                Menu.SetChecked(MenuPath, value);
                SyncRuntimeOverlay(value, secondary: false);
            }
        }

        public static bool IsFaceTesterEnabled
        {
            get => EditorPrefs.GetBool(FacePrefKey, false);
            set
            {
                EditorPrefs.SetBool(FacePrefKey, value);
                Menu.SetChecked(FaceMenuPath, value);
                SyncRuntimeOverlay(value, secondary: true);
            }
        }

        static AnimationTesterMenu()
        {
            EditorApplication.delayCall += () =>
            {
                Menu.SetChecked(MenuPath, IsEnabled);
                Menu.SetChecked(FaceMenuPath, IsFaceTesterEnabled);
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

        [MenuItem(FaceMenuPath, false, 101)]
        public static void ToggleFaceAnimationTester()
        {
            IsFaceTesterEnabled = !IsFaceTesterEnabled;
        }

        [MenuItem(FaceMenuPath, true)]
        public static bool ToggleFaceAnimationTesterValidate()
        {
            Menu.SetChecked(FaceMenuPath, IsFaceTesterEnabled);
            return true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                if (IsEnabled) EnsureRuntimeOverlayExists(secondary: false);
                if (IsFaceTesterEnabled) EnsureRuntimeOverlayExists(secondary: true);
            }
        }

        private static void SyncRuntimeOverlay(bool enabled, bool secondary)
        {
            if (!Application.isPlaying) return;

            if (enabled)
            {
                EnsureRuntimeOverlayExists(secondary);
            }
            else
            {
                string hostName = secondary ? FaceHostObjectName : HostObjectName;
                foreach (var overlay in Object.FindObjectsByType<CharacterAnimationOverlay>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (overlay.isSecondaryFaceTester != secondary) continue;
                    if (overlay.gameObject.name == hostName)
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

        public static void EnsureRuntimeOverlayExists(bool secondary = false)
        {
            if (!Application.isPlaying) return;

            foreach (var existing in Object.FindObjectsByType<CharacterAnimationOverlay>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (existing.isSecondaryFaceTester != secondary) continue;
                existing.gameObject.SetActive(true);
                existing.enabled = true;
                existing.showOverlay = true;
                return;
            }

            string hostName = secondary ? FaceHostObjectName : HostObjectName;
            var host = new GameObject(hostName);
            Object.DontDestroyOnLoad(host);
            var overlay = host.AddComponent<CharacterAnimationOverlay>();
            if (secondary)
            {
                overlay.ConfigureAsSecondaryFaceTester();
            }
            overlay.showOverlay = true;
        }
    }
}
#endif
