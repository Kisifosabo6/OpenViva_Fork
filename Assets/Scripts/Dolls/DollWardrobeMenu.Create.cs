using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Viva.Dolls
{
    public partial class DollWardrobeMenu
    {
        [Header("Create Tab")]
        [SerializeField] private GameObject createTab;
        [SerializeField] private DollPageScroller createCardScroller = new DollPageScroller();
        [SerializeField] private GameObject clothingPresetUIPrefab;
        [SerializeField] private Sprite clothingIconSelectedSprite;
        [SerializeField] private Sprite clothingIconNotSelectedSprite;
        [SerializeField] private Texture2D clothingCardBackground;

        private ClothingPreset selectedClothingPreset;
        private Button selectedClothingButton;
        private Coroutine activeCreateCoroutine;

        private void InitializeCreateTab()
        {
            createCardScroller.FlipPage(0);
        }

        private int OnCreateCardMaxPages()
        {
            int enabledCount = 0;
            for (int i = 0; i < clothingCatalog.Count; i++)
            {
                if (clothingCatalog[i] != null && clothingCatalog[i].enable)
                {
                    enabledCount++;
                }
            }
            return Mathf.Max(0, (enabledCount - 1) / 6);
        }

        private void OnUpdateCreateCardPage(int page)
        {
            RectTransform pageContent = createCardScroller.PageContent;
            if (pageContent == null || clothingPresetUIPrefab == null) return;

            for (int i = pageContent.childCount - 1; i >= 3; i--)
            {
                Destroy(pageContent.GetChild(i).gameObject);
            }

            int presetIndex = 0;
            int enabledSeen = 0;
            while (presetIndex < clothingCatalog.Count)
            {
                var p = clothingCatalog[presetIndex];
                if (p != null && p.enable)
                {
                    if (enabledSeen >= page * 6) break;
                    enabledSeen++;
                }
                presetIndex++;
            }

            for (int slot = 0; slot < 6 && presetIndex < clothingCatalog.Count; presetIndex++)
            {
                ClothingPreset preset = clothingCatalog[presetIndex];
                if (preset == null || !preset.enable) continue;

                Vector3 position = new Vector3((-1.0f + slot % 3) * 170f, (0.5f - slot / 3) * 205f, 0f);
                GameObject presetGo = Instantiate(clothingPresetUIPrefab, position, Quaternion.identity);
                presetGo.transform.SetParent(pageContent, false);

                Button btn = presetGo.GetComponent<Button>();
                if (btn != null)
                {
                    SetupClothingPresetIcon(btn, preset);
                }
                slot++;
            }
        }

        private void SetupClothingPresetIcon(Button button, ClothingPreset preset)
        {
            SetClothingIconSelection(button, clothingIconNotSelectedSprite);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => OnClothingPresetPressed(preset, button));

            if (button.transform.childCount > 0)
            {
                var title = button.transform.GetChild(0).GetComponent<Text>();
                if (title != null) title.text = string.IsNullOrEmpty(preset.clothingPieceName) ? preset.name : preset.clothingPieceName;
            }
            if (button.transform.childCount > 1)
            {
                var previewImg = button.transform.GetChild(1).GetComponent<Image>();
                if (previewImg != null) previewImg.sprite = preset.preview;
            }
        }

        private static void SetClothingIconSelection(Button button, Sprite sprite)
        {
            if (button == null || sprite == null) return;
            var img = button.GetComponent<Image>();
            if (img != null) img.sprite = sprite;
        }

        private void OnClothingPresetPressed(ClothingPreset preset, Button button)
        {
            if (selectedClothingButton != null)
            {
                SetClothingIconSelection(selectedClothingButton, clothingIconNotSelectedSprite);
            }
            SetClothingIconSelection(button, clothingIconSelectedSprite);
            selectedClothingButton = button;
            selectedClothingPreset = preset;

            // Equip the selected preset immediately if a Doll is selected
            DollInstance doll = GetSelectedDoll();
            if (doll != null && preset != null)
            {
                Debug.Log($"[DollWardrobeMenu] Equipping preset '{preset.clothingPieceName}' ({preset.wearType}) on '{doll.name}' using prefab='{(preset.prefab != null ? preset.prefab.name : "NULL")}'.");
                if (doll.CurrentOutfit == null)
                {
                    doll.CurrentOutfit = DollOutfit.CreateDefault(clothingCatalog, false, includeSkirt: true);
                }
                doll.CurrentOutfit.WearClothingPiece(clothingCatalog, preset, null);
                doll.CurrentOutfit.ApplyToDoll(doll, fallbackClothingMaterial);
            }
        }

        public void ClickImportPngForSelectedPreset()
        {
            if (selectedClothingPreset == null)
            {
                ShowResultMessage("Select a clothing preset in the Create tab first.");
                return;
            }

#if UNITY_EDITOR
            string path = UnityEditor.EditorUtility.OpenFilePanel("Select 1024x1024 Clothing PNG", "", "png");
            if (!string.IsNullOrEmpty(path))
            {
                CreateClothingCardFromFile(path);
            }
#else
            ShowResultMessage("Use CreateClothingCardFromFile(path) or drag-and-drop in a standalone build.");
#endif
        }

        /// <summary>
        /// Creates a steganographic clothing card from a 1024x1024 PNG file on disk
        /// using the currently selected ClothingPreset, saves it to Cards/Clothing, and equips it.
        /// </summary>
        public void CreateClothingCardFromFile(string filepath)
        {
            if (activeCreateCoroutine != null) return;
            activeCreateCoroutine = StartCoroutine(HandleCreateClothingCardFromFile(filepath));
        }

        private IEnumerator HandleCreateClothingCardFromFile(string filepath)
        {
            if (selectedClothingPreset == null)
            {
                ShowResultMessage("Select a clothing preset in the Create tab first.");
                activeCreateCoroutine = null;
                yield break;
            }
            if (string.IsNullOrEmpty(filepath) || !File.Exists(filepath))
            {
                ShowResultMessage("Clothing texture file not found.");
                activeCreateCoroutine = null;
                yield break;
            }

            StartLoadingCycle();

            byte[] bytes = File.ReadAllBytes(filepath);
            var tex = new Texture2D(2, 2, TextureFormat.ARGB32, false, false);
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                Destroy(tex);
                StopLoadingCycle();
                ShowResultMessage("Failed to decode PNG image.");
                activeCreateCoroutine = null;
                yield break;
            }

            if (tex.width != Stegosaurus.PACK_SIZE || tex.height != Stegosaurus.PACK_SIZE)
            {
                Destroy(tex);
                StopLoadingCycle();
                ShowResultMessage($"Clothing texture must be {Stegosaurus.PACK_SIZE}x{Stegosaurus.PACK_SIZE}.");
                activeCreateCoroutine = null;
                yield break;
            }

            string pieceName = string.IsNullOrEmpty(selectedClothingPreset.clothingPieceName)
                ? selectedClothingPreset.name
                : selectedClothingPreset.clothingPieceName;
            tex.name = $"{Path.GetFileNameWithoutExtension(filepath)}_{pieceName}";

            Texture2D cardCanvas = BuildCardDestinationTexture();
            var packReq = new Stegosaurus.PackLossyTextureRequest(tex, cardCanvas, pieceName, tex.name);
            yield return StartCoroutine(stegosaurus.ExecutePackClothingCard(packReq));

            Destroy(cardCanvas);
            StopLoadingCycle();

            if (packReq.result == null)
            {
                Destroy(tex);
                ShowResultMessage(packReq.error ?? "Failed to pack clothing card.");
                activeCreateCoroutine = null;
                yield break;
            }

            Texture2D thumb = Stegosaurus.AttemptSaveCardThumbnail(packReq.result, clothingCardBrowser.CardFolder + "/.thumbs");
            Stegosaurus.SaveTexture(packReq.result, clothingCardBrowser.CardFolder);
            string createdName = packReq.result.name;
            Destroy(packReq.result);

            DollInstance doll = GetSelectedDoll();
            if (doll != null)
            {
                if (doll.CurrentOutfit == null) doll.CurrentOutfit = DollOutfit.CreateDefault(clothingCatalog, false, includeSkirt: true);
                var clothingOverride = new DollOutfit.ClothingOverride(tex, createdName + ".png");
                doll.CurrentOutfit.WearClothingPiece(clothingCatalog, selectedClothingPreset, clothingOverride);
                doll.CurrentOutfit.ApplyToDoll(doll, fallbackClothingMaterial);
            }
            else
            {
                Destroy(tex);
            }

            ShowResultMessage($"Created {createdName}", thumb);
            activeCreateCoroutine = null;
        }

        private Texture2D BuildCardDestinationTexture()
        {
            var dest = new Texture2D(Stegosaurus.PACK_SIZE, Stegosaurus.CARD_HEIGHT, TextureFormat.RGB24, false, true);
            if (clothingCardBackground != null &&
                clothingCardBackground.width == Stegosaurus.PACK_SIZE &&
                clothingCardBackground.height == Stegosaurus.CARD_HEIGHT &&
                clothingCardBackground.format == TextureFormat.RGB24)
            {
                dest.LoadRawTextureData(clothingCardBackground.GetRawTextureData());
            }
            else
            {
                var pixels = new Color32[Stegosaurus.PACK_SIZE * Stegosaurus.CARD_HEIGHT];
                var bg = new Color32(235, 232, 240, 255);
                for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;
                dest.SetPixels32(pixels);
            }
            dest.Apply();
            return dest;
        }
    }
}
