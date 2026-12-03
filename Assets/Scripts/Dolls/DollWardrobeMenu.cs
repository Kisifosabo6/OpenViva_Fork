using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Viva.Interaction;
using Debug = UnityEngine.Debug;

namespace Viva.Dolls
{
    /// <summary>
    /// Wardrobe UI controller for browsing steganographic clothing cards, creating new
    /// clothing cards from 1024x1024 PNG textures, and equipping outfits onto selected Dolls.
    /// </summary>
    [RequireComponent(typeof(Stegosaurus))]
    public partial class DollWardrobeMenu : MonoBehaviour
    {
        public static DollWardrobeMenu Main { get; private set; }

        public enum Tab
        {
            BROWSE,
            CREATE,
            RESULT,
            NONE
        }

        [Header("Proximity & Activation")]
        [SerializeField] private bool keepCanvasVisibleWhenClosed = true;
        [SerializeField] private bool useProximityOpen = false;
        [SerializeField] private float approachRadius = 0.85f;
        [SerializeField] private float exitResetRadius = 1.35f;
        [SerializeField] private Vector3 proximityLocalOffset = new Vector3(0f, 0f, 0.7f);

        [Header("Core UI")]
        [SerializeField] private Canvas wardrobeCanvas;
        [SerializeField] private Button browseTabButton;
        [SerializeField] private Button createTabButton;
        [SerializeField] private Button resetClothingButton;
        [SerializeField] private Button showCardsFolderButton;
        [SerializeField] private Button showUVsFolderButton;
        [SerializeField] private Button importPngButton;
        [SerializeField] private Button closeButton;
        [SerializeField] private TextMeshProUGUI dollsSelectedText;
        [SerializeField] private Transform loadingCycle;

        [Header("Result Tab")]
        [SerializeField] private GameObject resultTab;
        [SerializeField] private Text resultProgressText;
        [SerializeField] private Image resultCardImage;

        [Header("Clothing Catalog")]
        [SerializeField] private List<ClothingPreset> clothingCatalog = new List<ClothingPreset>();
        [SerializeField] private Material fallbackClothingMaterial;

        private Stegosaurus stegosaurus;
        private Tab currentTab = Tab.NONE;
        private bool isMenuOpen;
        private bool closedWhileInside;
        private Coroutine loadingCycleCoroutine;
        private Coroutine closeFinalizeCoroutine;

        public IReadOnlyList<ClothingPreset> ClothingCatalog => clothingCatalog;
        public bool CanInteract => !isMenuOpen;

        private void Awake()
        {
            Main = this;
            stegosaurus = GetComponent<Stegosaurus>();

            if (wardrobeCanvas != null)
            {
                wardrobeCanvas.gameObject.SetActive(keepCanvasVisibleWhenClosed);
            }
            if (loadingCycle != null) loadingCycle.gameObject.SetActive(false);

            createCardScroller.Initialize(OnCreateCardMaxPages, OnUpdateCreateCardPage);
            WireButtons();
            SetTab(Tab.NONE);
        }

        private void OnEnable()
        {
            if (CharacterSelectionManager.Instance != null)
            {
                CharacterSelectionManager.Instance.OnCharacterSelected += HandleSelectionChanged;
                CharacterSelectionManager.Instance.OnCharacterDeselected += HandleDeselected;
            }
        }

        private void OnDisable()
        {
            if (CharacterSelectionManager.Instance != null)
            {
                CharacterSelectionManager.Instance.OnCharacterSelected -= HandleSelectionChanged;
                CharacterSelectionManager.Instance.OnCharacterDeselected -= HandleDeselected;
            }
            if (isMenuOpen) CloseMenu();
            if (closeFinalizeCoroutine != null)
            {
                StopCoroutine(closeFinalizeCoroutine);
                closeFinalizeCoroutine = null;
                if (!Globals.isMenuOpen) Globals.allowMenuOpen = true;
            }
        }

        private void WireButtons()
        {
            if (browseTabButton != null)
            {
                browseTabButton.onClick.RemoveAllListeners();
                browseTabButton.onClick.AddListener(ClickBrowseTab);
            }
            if (createTabButton != null)
            {
                createTabButton.onClick.RemoveAllListeners();
                createTabButton.onClick.AddListener(ClickCreateTab);
            }
            if (resetClothingButton != null)
            {
                resetClothingButton.onClick.RemoveAllListeners();
                resetClothingButton.onClick.AddListener(ClickResetClothing);
            }
            if (wardrobeCanvas != null)
            {
                foreach (var btn in wardrobeCanvas.GetComponentsInChildren<Button>(true))
                {
                    if (btn == null || btn == resetClothingButton) continue;
                    string btnName = btn.name.ToLowerInvariant();
                    var txt = btn.GetComponentInChildren<Text>(true);
                    string label = txt != null && !string.IsNullOrEmpty(txt.text) ? txt.text.ToLowerInvariant() : string.Empty;
                    if (btnName.Contains("reset") || label.Contains("reset"))
                    {
                        btn.onClick.RemoveAllListeners();
                        btn.onClick.AddListener(ClickResetClothing);
                    }
                }
            }
            if (showCardsFolderButton != null)
            {
                showCardsFolderButton.onClick.RemoveAllListeners();
                showCardsFolderButton.onClick.AddListener(ClickShowClothingCardFolder);
            }
            if (showUVsFolderButton != null)
            {
                showUVsFolderButton.onClick.RemoveAllListeners();
                showUVsFolderButton.onClick.AddListener(ClickShowClothingUVsFolder);
            }
            if (importPngButton != null)
            {
                importPngButton.onClick.RemoveAllListeners();
                importPngButton.onClick.AddListener(ClickImportPngForSelectedPreset);
            }
            if (closeButton != null)
            {
                closeButton.onClick.RemoveAllListeners();
                closeButton.onClick.AddListener(CloseMenu);
            }
        }

        public void Interact(GameObject interactor)
        {
            if (!isMenuOpen)
            {
                closedWhileInside = false;
                OpenMenu();
            }
        }

        private void Update()
        {
            Vector3 playerPos = GetPlayerWorldPosition();
            Vector3 center = transform.TransformPoint(proximityLocalOffset);
            float dist = Vector3.Distance(playerPos, center);

            if (!isMenuOpen)
            {
                if (!useProximityOpen) return;

                if (closedWhileInside)
                {
                    if (dist > exitResetRadius)
                    {
                        closedWhileInside = false;
                    }
                }
                else if (dist <= approachRadius && !Globals.isMenuOpen)
                {
                    OpenMenu();
                }
            }
            else
            {
                if (!Globals.isDesktopMode && dist > exitResetRadius)
                {
                    CloseMenu();
                    return;
                }

                if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    CloseMenu();
#if UNITY_EDITOR
                    PlayerKB_GrabController.NotifyEscapeMenuClosed();
#endif
                }
            }
        }

        public void OpenMenu()
        {
            if (isMenuOpen || Globals.isMenuOpen) return;

            if (closeFinalizeCoroutine != null)
            {
                StopCoroutine(closeFinalizeCoroutine);
                closeFinalizeCoroutine = null;
            }

            isMenuOpen = true;
            Globals.isMenuOpen = true;
            Globals.allowMenuOpen = false;

            if (wardrobeCanvas != null)
            {
                wardrobeCanvas.gameObject.SetActive(true);
                ConfigureCanvasForInput();
            }

            if (createTabButton != null)
            {
                var label = createTabButton.GetComponentInChildren<Text>(true);
                if (!Globals.isDesktopMode)
                {
                    createTabButton.interactable = false;
                    if (label != null) label.text = "Cannot Create in VR";
                }
                else
                {
                    createTabButton.interactable = true;
                    if (label != null) label.text = "Create";
                }
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RefreshSelectedDollUI();
            SetTab(Tab.NONE);
        }

        public void CloseMenu()
        {
            bool wasOpen = isMenuOpen;
            isMenuOpen = false;
            if (wasOpen)
            {
                closedWhileInside = true;
                Globals.isMenuOpen = false;
            }

            StopLoadingCycle();
            SetTab(Tab.NONE);

            if (wardrobeCanvas != null && !keepCanvasVisibleWhenClosed)
            {
                wardrobeCanvas.gameObject.SetActive(false);
            }

            if (!wasOpen) return;

            if (Globals.isDesktopMode)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            if (gameObject.activeInHierarchy)
            {
                if (closeFinalizeCoroutine != null) StopCoroutine(closeFinalizeCoroutine);
                closeFinalizeCoroutine = StartCoroutine(FinalizeCloseRoutine());
            }
            else
            {
                Globals.allowMenuOpen = true;
            }
        }

        private IEnumerator FinalizeCloseRoutine()
        {
            // Wait past the current frame and FixedUpdate so the ESC press that closed this
            // menu cannot also trigger PauseMenu or leave the Editor GameView cursor unlocked.
            yield return new WaitForFixedUpdate();
            yield return null;

            if (!isMenuOpen && !Globals.isMenuOpen)
            {
                if (Globals.isDesktopMode)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                Globals.allowMenuOpen = true;
            }

            closeFinalizeCoroutine = null;
        }

        public void SetTab(Tab tab)
        {
            currentTab = tab;
            if (browseTab != null) browseTab.SetActive(tab == Tab.BROWSE);
            if (createTab != null) createTab.SetActive(tab == Tab.CREATE);
            if (resultTab != null) resultTab.SetActive(tab == Tab.RESULT);

            switch (tab)
            {
                case Tab.BROWSE:
                    InitializeBrowseTab();
                    break;
                case Tab.CREATE:
                    InitializeCreateTab();
                    break;
            }
        }

        public void ClickBrowseTab() => SetTab(Tab.BROWSE);
        public void ClickCreateTab() => SetTab(Tab.CREATE);

        public void ClickResetClothing()
        {
            DollInstance doll = GetSelectedDoll();
            Debug.Log($"[DollWardrobeMenu] Reset Outfit clicked. selectedDoll='{(doll != null ? doll.name : "NULL")}'");
            if (doll == null)
            {
                ShowResultMessage("Select a Doll first before resetting clothing.");
                return;
            }

            var resetOutfit = DollOutfit.CreateDefault(clothingCatalog, false);
            resetOutfit.ApplyToDoll(doll, fallbackClothingMaterial, forceRebuild: true);
        }

        public void ClickShowClothingCardFolder() => OpenFolderInExplorer(clothingCardBrowser.CardFolder);
        public void ClickShowClothingUVsFolder() => OpenFolderInExplorer("Assets/Materials/Dolls/Clothes/Textures");

        private static void OpenFolderInExplorer(string subFolder)
        {
            string fullPath = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", subFolder);
            fullPath = fullPath.Replace('/', '\\');
            if (!Directory.Exists(fullPath)) Directory.CreateDirectory(fullPath);
            Process.Start("explorer.exe", "/select," + fullPath);
        }

        private DollInstance GetSelectedDoll()
        {
            if (CharacterSelectionManager.Instance == null || CharacterSelectionManager.Instance.SelectedCharacter == null)
            {
                return null;
            }
            var selected = CharacterSelectionManager.Instance.SelectedCharacter;
            return selected.GetComponentInParent<DollInstance>() ?? selected.GetComponentInChildren<DollInstance>(true);
        }

        private void HandleSelectionChanged(CharacterInteractable _) => RefreshSelectedDollUI();
        private void HandleDeselected() => RefreshSelectedDollUI();

        private void RefreshSelectedDollUI()
        {
            if (dollsSelectedText == null) return;
            DollInstance doll = GetSelectedDoll();
            dollsSelectedText.text = doll != null ? $"Selected: {doll.name}" : "No Doll selected";
        }

        private Vector3 GetPlayerWorldPosition()
        {
            Camera cam = GetActiveEventCamera();
            if (cam != null) return cam.transform.position;
            var player = FindFirstObjectByType<Player>();
            return player != null ? player.transform.position : Vector3.positiveInfinity;
        }

        private void ConfigureCanvasForInput()
        {
            if (wardrobeCanvas == null) return;
            Camera cam = GetActiveEventCamera();
            if (cam != null) wardrobeCanvas.worldCamera = cam;

            foreach (var raycaster in wardrobeCanvas.GetComponentsInChildren<BaseRaycaster>(true))
            {
                raycaster.enabled = true;
            }

            PlayerManager.EnsureVRCanvasAndInputModule(wardrobeCanvas.gameObject);

            if (Globals.isDesktopMode && EventSystem.current != null && EventSystem.current.currentInputModule is InputSystemUIInputModule module)
            {
                if (module.point == null || module.point.action == null)
                {
                    Debug.LogWarning("[DollWardrobeMenu] InputSystemUIInputModule.point is unassigned.");
                }
            }
        }

        private Camera GetActiveEventCamera()
        {
            if (Camera.main != null && Camera.main.isActiveAndEnabled) return Camera.main;
            foreach (var c in Camera.allCameras)
            {
                if (c.isActiveAndEnabled && c.CompareTag("MainCamera")) return c;
            }
            return Camera.main;
        }

        private void ShowResultMessage(string message, Texture2D thumbnail = null)
        {
            SetTab(Tab.RESULT);
            if (resultProgressText != null) resultProgressText.text = message;
            if (resultCardImage != null)
            {
                if (thumbnail != null)
                {
                    resultCardImage.gameObject.SetActive(true);
                    resultCardImage.sprite = Sprite.Create(
                        thumbnail,
                        new Rect(0f, 0f, thumbnail.width, thumbnail.height),
                        new Vector2(0.5f, 0.5f)
                    );
                }
                else
                {
                    resultCardImage.gameObject.SetActive(false);
                }
            }
        }

        private void StartLoadingCycle()
        {
            if (loadingCycle == null || loadingCycleCoroutine != null) return;
            loadingCycle.gameObject.SetActive(true);
            loadingCycleCoroutine = StartCoroutine(LoadingCycleAnimation());
        }

        private void StopLoadingCycle()
        {
            if (loadingCycleCoroutine == null) return;
            StopCoroutine(loadingCycleCoroutine);
            loadingCycleCoroutine = null;
            if (loadingCycle != null) loadingCycle.gameObject.SetActive(false);
        }

        private IEnumerator LoadingCycleAnimation()
        {
            while (true)
            {
                if (loadingCycle != null)
                {
                    loadingCycle.localEulerAngles = new Vector3(0f, 0f, Mathf.Floor(Time.unscaledTime * 8.0f) * 45.0f);
                }
                yield return null;
            }
        }
    }
}
