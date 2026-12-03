using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Viva.Dolls
{
    public partial class DollWardrobeMenu
    {
        [Header("Browse Tab")]
        [SerializeField] private GameObject browseTab;
        [SerializeField] private DollCardBrowser clothingCardBrowser = new DollCardBrowser();

        private Coroutine activeBrowseCoroutine;

        private void InitializeBrowseTab()
        {
            clothingCardBrowser.Initialize(this, true, OnSelectClothingCard);
        }

        public void OnSelectClothingCard(string cardFileName, Button sourceButton)
        {
            if (activeBrowseCoroutine != null)
            {
                StopCoroutine(activeBrowseCoroutine);
            }
            activeBrowseCoroutine = StartCoroutine(HandleLoadClothingCard(cardFileName, sourceButton));
        }

        private IEnumerator HandleLoadClothingCard(string cardFileName, Button sourceButton)
        {
            StartLoadingCycle();
            clothingCardBrowser.SetAllCardsInteractable(false);

            var texReq = new DollCardBrowser.LoadCardTextureRequest(cardFileName);
            yield return StartCoroutine(clothingCardBrowser.LoadCardTexture(texReq));
            if (texReq.result == null)
            {
                EndBrowseLoad(texReq.error ?? $"Failed to load clothing card '{cardFileName}'.");
                yield break;
            }

            if (stegosaurus == null)
            {
                Destroy(texReq.result);
                EndBrowseLoad("[DollWardrobeMenu] Stegosaurus component is missing.");
                yield break;
            }

            var unpackReq = new Stegosaurus.UnpackClothingTextureRequest(texReq.result);
            yield return StartCoroutine(stegosaurus.ExecuteUnpackClothingCard(unpackReq));
            Destroy(texReq.result);

            if (unpackReq.result == null)
            {
                EndBrowseLoad(unpackReq.error ?? $"Failed to unpack clothing card '{cardFileName}'.");
                yield break;
            }

            ClothingPreset preset = DollOutfit.FindPreset(clothingCatalog, unpackReq.result.clothingPieceName);
            string cardPath = System.IO.Path.Combine(Stegosaurus.EnsureFolderExistence(clothingCardBrowser.CardFolder), cardFileName);
            Debug.Log($"[DollWardrobeMenu] Loaded clothing card '{cardFileName}' from '{cardPath}' -> piece='{unpackReq.result.clothingPieceName}', textureName='{unpackReq.result.clothingTextureName}', matchedPreset='{(preset != null ? preset.name : "NULL")}' ({(preset != null ? preset.wearType.ToString() : "-")}).");

            if (preset == null)
            {
                unpackReq.result.DestroyAssociated();
                EndBrowseLoad($"Could not find ClothingPreset '{unpackReq.result.clothingPieceName}'.");
                yield break;
            }

            DollInstance targetDoll = GetSelectedDoll();
            if (targetDoll == null)
            {
                unpackReq.result.DestroyAssociated();
                EndBrowseLoad("Select a Doll first before equipping clothing.");
                yield break;
            }

            // TODO: Condition head-shape / therian compatibility check once head-shape metadata is defined.
            // Some dolls have different head shapes or are therian, so accessories like cat ears or glasses
            // may require compatibility conditioning before equipping:
            // if (preset.requiresCompatibleHead && !IsHeadCompatible(targetDoll, preset))
            // {
            //     unpackReq.result.DestroyAssociated();
            //     EndBrowseLoad(null);
            //     ShowResultMessage("That accessory is not compatible with this doll's head shape.");
            //     yield break;
            // }

            if (targetDoll.CurrentOutfit == null)
            {
                targetDoll.CurrentOutfit = DollOutfit.CreateDefault(clothingCatalog, false, includeSkirt: true);
            }

            var clothingOverride = new DollOutfit.ClothingOverride(unpackReq.result.texture, cardFileName);
            targetDoll.CurrentOutfit.WearClothingPiece(clothingCatalog, preset, clothingOverride);
            targetDoll.CurrentOutfit.ApplyToDoll(targetDoll, fallbackClothingMaterial);

            EndBrowseLoad(null);

            if (sourceButton != null)
            {
                Image img = sourceButton.GetComponent<Image>();
                if (img != null) StartCoroutine(FlashCardUIElement(img));
            }
        }

        private void EndBrowseLoad(string error)
        {
            StopLoadingCycle();
            clothingCardBrowser.SetAllCardsInteractable(true);
            activeBrowseCoroutine = null;

            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogError("[DollWardrobeMenu] " + error);
                ShowResultMessage(error);
            }
        }

        private static IEnumerator FlashCardUIElement(Image image)
        {
            if (image == null) yield break;
            Color original = image.color;
            float timer = 0f;
            while (timer < 0.5f)
            {
                timer += Time.unscaledDeltaTime;
                image.color = Color.Lerp(Color.green, original, timer / 0.5f);
                yield return null;
            }
            image.color = original;
        }
    }
}
