using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using Viva.Dolls;

namespace Viva.Dev
{
    /// <summary>
    /// One-click editor builder that creates ClothingPreset assets for all items in
    /// Assets/Materials/Dolls/Clothes/ and wires DollWardrobeMenu + Stegosaurus + a world-space
    /// UI Canvas onto Bedroom_Wardrobe in the active scene.
    /// </summary>
    public static class WardrobeSetupBuilder
    {
        private const string PresetsDir = "Assets/Materials/Dolls/Clothes/Presets";
        private const string ModelsDir = "Assets/Materials/Dolls/Clothes/Models";
        private const string PrefabsDir = "Assets/Materials/Dolls/Clothes/Prefabs";
        private const string TexturesDir = "Assets/Materials/Dolls/Clothes/Textures";
        private const string MaterialsDir = "Assets/Materials/Dolls/Clothes/Materials";

        private struct PresetSpec
        {
            public string name;
            public ClothingPreset.WearType wearType;
            public string modelFile;
            public bool useFbxDirectly;
            public string materialFile;
            public string previewFile;
            public string uvFile;
            public bool requiresCompatibleHead;
        }

        private static readonly PresetSpec[] Specs =
        {
            new PresetSpec { name = "shirt", wearType = ClothingPreset.WearType.TORSO, modelFile = "shirt.prefab", materialFile = "default_shirt.mat", previewFile = "shirt.png", uvFile = "shirt uv.png" },
            new PresetSpec { name = "tshirt", wearType = ClothingPreset.WearType.TORSO, modelFile = "tshirt.prefab", previewFile = "tshirt.png" },
            new PresetSpec { name = "blouse", wearType = ClothingPreset.WearType.TORSO, modelFile = "blouse.prefab", previewFile = "blouse.png" },
            new PresetSpec { name = "jacket", wearType = ClothingPreset.WearType.TORSO, modelFile = "jacket.prefab", previewFile = "jacket.png" },
            new PresetSpec { name = "skirt", wearType = ClothingPreset.WearType.SKIRT, modelFile = "skirt.fbx", useFbxDirectly = true, materialFile = "default_skirt.mat", previewFile = "skirt.png", uvFile = "skirt uv.png" },
            new PresetSpec { name = "panty", wearType = ClothingPreset.WearType.GROIN, modelFile = "panty.prefab", materialFile = "default_panties.mat", previewFile = "panty.png", uvFile = "panty uv.png" },
            new PresetSpec { name = "spats", wearType = ClothingPreset.WearType.LEGWEAR, modelFile = "spats.prefab", previewFile = "spats.png" },
            new PresetSpec { name = "stockings", wearType = ClothingPreset.WearType.SOCKS, modelFile = "stockings.prefab", previewFile = "stockings.png" },
            new PresetSpec { name = "school swimsuit", wearType = ClothingPreset.WearType.FULL_BODY, modelFile = "school swimsuit.prefab", previewFile = "school swimsuit.png" },
            new PresetSpec { name = "towelWrap", wearType = ClothingPreset.WearType.FULL_BODY, modelFile = "towelWrap.prefab", previewFile = "towelWrap.png" },
            new PresetSpec { name = "shoe", wearType = ClothingPreset.WearType.FOOTWEAR, modelFile = "shoe.fbx", useFbxDirectly = true, materialFile = "default_shoe.mat", previewFile = "shoe.png", uvFile = "shoe uv.png" },
            new PresetSpec { name = "sandals", wearType = ClothingPreset.WearType.FOOTWEAR, modelFile = "sandals.fbx", useFbxDirectly = true, previewFile = "sandals.png" },
            new PresetSpec { name = "bracelet", wearType = ClothingPreset.WearType.HANDS, modelFile = "bracelet.fbx", useFbxDirectly = true },
            new PresetSpec { name = "cat ears", wearType = ClothingPreset.WearType.HEAD_ACCESSORY, modelFile = "cat ears.fbx", useFbxDirectly = true, previewFile = "cat ears.png", requiresCompatibleHead = true },
            new PresetSpec { name = "glasses", wearType = ClothingPreset.WearType.FACEWEAR, modelFile = "glasses.fbx", useFbxDirectly = true, previewFile = "glasses.png", requiresCompatibleHead = true },
            new PresetSpec { name = "glasses 2", wearType = ClothingPreset.WearType.FACEWEAR, modelFile = "glasses 2.fbx", useFbxDirectly = true, previewFile = "glasses 2.png", requiresCompatibleHead = true },
            new PresetSpec { name = "sunhat", wearType = ClothingPreset.WearType.HEAD_ACCESSORY, modelFile = "sunhat.fbx", useFbxDirectly = true }
        };

        [MenuItem("OpenViva/Dolls/Build Wardrobe Assets & Scene UI", false, 30)]
        public static void BuildAll()
        {
            List<ClothingPreset> presets = BuildClothingPresets();
            WireWardrobeInScene(presets);
            Debug.Log($"[WardrobeSetupBuilder] Created/updated {presets.Count} ClothingPresets and wired Bedroom_Wardrobe.");
        }

        private static List<ClothingPreset> BuildClothingPresets()
        {
            if (!Directory.Exists(PresetsDir))
            {
                Directory.CreateDirectory(PresetsDir);
                AssetDatabase.Refresh();
            }

            var created = new List<ClothingPreset>();
            foreach (var spec in Specs)
            {
                string assetPath = $"{PresetsDir}/{spec.name}.asset";
                ClothingPreset preset = AssetDatabase.LoadAssetAtPath<ClothingPreset>(assetPath);
                if (preset == null)
                {
                    preset = ScriptableObject.CreateInstance<ClothingPreset>();
                    AssetDatabase.CreateAsset(preset, assetPath);
                }

                preset.clothingPieceName = spec.name;
                preset.wearType = spec.wearType;
                preset.enable = true;
                preset.requiresCompatibleHead = spec.requiresCompatibleHead;

                string modelPath = spec.useFbxDirectly ? $"{ModelsDir}/{spec.modelFile}" : $"{PrefabsDir}/{spec.modelFile}";
                preset.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);

                if (!string.IsNullOrEmpty(spec.materialFile))
                {
                    preset.defaultMaterial = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialsDir}/{spec.materialFile}");
                }
                if (!string.IsNullOrEmpty(spec.uvFile))
                {
                    preset.uvTemplate = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{spec.uvFile}");
                }
                if (!string.IsNullOrEmpty(spec.previewFile))
                {
                    preset.preview = LoadOrConvertSprite($"{TexturesDir}/{spec.previewFile}");
                }

                EditorUtility.SetDirty(preset);
                created.Add(preset);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return created;
        }

        private static Sprite LoadOrConvertSprite(string texturePath)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(texturePath);
            if (sprite != null) return sprite;

            if (AssetImporter.GetAtPath(texturePath) is TextureImporter importer && importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.SaveAndReimport();
                sprite = AssetDatabase.LoadAssetAtPath<Sprite>(texturePath);
            }
            return sprite;
        }

        private static void WireWardrobeInScene(List<ClothingPreset> presets)
        {
            GameObject wardrobeGo = GameObject.Find("Bedroom_Wardrobe");
            if (wardrobeGo == null)
            {
                Debug.LogError("[WardrobeSetupBuilder] 'Bedroom_Wardrobe' not found in the active scene!");
                return;
            }

            Undo.RegisterFullObjectHierarchyUndo(wardrobeGo, "Setup DollWardrobeMenu");

            Stegosaurus stego = wardrobeGo.GetComponent<Stegosaurus>() ?? Undo.AddComponent<Stegosaurus>(wardrobeGo);
            WireStegosaurusMasks(stego);

            DollWardrobeMenu menu = wardrobeGo.GetComponent<DollWardrobeMenu>() ?? Undo.AddComponent<DollWardrobeMenu>(wardrobeGo);

            // Disable legacy SphereCollider trigger on Bedroom_Wardrobe so it doesn't intercept raycasts
            if (wardrobeGo.TryGetComponent<SphereCollider>(out var legacySphere))
            {
                legacySphere.enabled = false;
            }

            Transform existingTrigger = wardrobeGo.transform.Find("WardrobeMenuTrigger");
            if (existingTrigger != null)
            {
                Undo.DestroyObjectImmediate(existingTrigger.gameObject);
            }

            GameObject triggerGo = new GameObject("WardrobeMenuTrigger");
            triggerGo.transform.SetParent(wardrobeGo.transform, false);
            triggerGo.transform.localPosition = new Vector3(0f, 1.15f, 0.12f);
            BoxCollider triggerCol = triggerGo.AddComponent<BoxCollider>();
            triggerCol.size = new Vector3(1.1f, 1.4f, 0.35f);
            triggerCol.isTrigger = false;
            WardrobeMenuTrigger trigger = triggerGo.AddComponent<WardrobeMenuTrigger>();
            trigger.Configure(menu);

            // Remove temporary WardrobeCanvas if created previously
            Transform tempCanvas = wardrobeGo.transform.Find("WardrobeCanvas");
            if (tempCanvas != null)
            {
                Undo.DestroyObjectImmediate(tempCanvas.gameObject);
            }

            // Find the existing "Clothing Customizer" Canvas already on Bedroom_Wardrobe
            Canvas canvas = null;
            foreach (var c in wardrobeGo.GetComponentsInChildren<Canvas>(true))
            {
                if (c.gameObject.name != "WardrobeCanvas")
                {
                    canvas = c;
                    break;
                }
            }

            if (canvas != null)
            {
                WireExistingWardrobeCanvas(menu, canvas, presets);
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                return;
            }

            GameObject canvasGo = CreateUIObject("WardrobeCanvas", wardrobeGo.transform);
            canvasGo.transform.localPosition = new Vector3(0f, 1.35f, 0.65f);
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = Vector3.one * 0.0012f;

            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
            canvasRt.sizeDelta = new Vector2(820f, 620f);

            canvasGo.AddComponent<CanvasScaler>();
            GraphicRaycaster gr = canvasGo.AddComponent<GraphicRaycaster>();
            gr.ignoreReversedGraphics = false;
            TrackedDeviceGraphicRaycaster tdgr = canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();
            tdgr.ignoreReversedGraphics = false;
            tdgr.checkFor2DOcclusion = false;
            tdgr.checkFor3DOcclusion = false;

            GameObject bg = CreatePanel("Background", canvasGo.transform, new Color(0.11f, 0.12f, 0.15f, 0.94f));
            StretchFull(bg.GetComponent<RectTransform>());

            // Top bar
            GameObject topBar = CreatePanel("TopBar", bg.transform, new Color(0.16f, 0.17f, 0.22f, 1f));
            RectTransform topRt = topBar.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.sizeDelta = new Vector2(0f, 64f);

            Button browseBtn = CreateButton("BrowseTabButton", topBar.transform, "Browse", new Vector2(-310f, 0f), new Vector2(110f, 42f));
            Button createBtn = CreateButton("CreateTabButton", topBar.transform, "Create", new Vector2(-190f, 0f), new Vector2(110f, 42f));
            Button resetBtn = CreateButton("ResetButton", topBar.transform, "Reset", new Vector2(-70f, 0f), new Vector2(95f, 42f));
            Button cardsBtn = CreateButton("CardsFolderButton", topBar.transform, "Cards", new Vector2(35f, 0f), new Vector2(90f, 42f));
            Button uvsBtn = CreateButton("UVsFolderButton", topBar.transform, "UVs", new Vector2(130f, 0f), new Vector2(80f, 42f));
            Button closeBtn = CreateButton("CloseButton", topBar.transform, "X", new Vector2(365f, 0f), new Vector2(46f, 42f));

            TextMeshProUGUI selectedTxt = CreateTMP("DollsSelectedText", topBar.transform, "No Doll selected", new Vector2(250f, 0f), new Vector2(150f, 40f));
            selectedTxt.fontSize = 16f;

            // Browse Tab
            GameObject browseTab = CreatePanel("BrowseTab", bg.transform, new Color(0f, 0f, 0f, 0f));
            ConfigureBodyRect(browseTab.GetComponent<RectTransform>());

            GameObject browseGrid = CreateUIObject("BrowseEntriesContainer", browseTab.transform);
            RectTransform browseGridRt = browseGrid.GetComponent<RectTransform>();
            browseGridRt.anchorMin = new Vector2(0.05f, 0.14f);
            browseGridRt.anchorMax = new Vector2(0.95f, 0.94f);
            browseGridRt.offsetMin = Vector2.zero;
            browseGridRt.offsetMax = Vector2.zero;

            for (int i = 0; i < 6; i++)
            {
                float x = (-1f + (i % 3)) * 220f;
                float y = (0.5f - (i / 3)) * 200f;
                Button entryBtn = CreateButton($"CardSlot_{i}", browseGrid.transform, $"Card {i + 1}", new Vector2(x, y), new Vector2(180f, 170f));
                entryBtn.gameObject.SetActive(false);
            }

            Button browseLeft = CreateButton("BrowseLeftBtn", browseTab.transform, "<", new Vector2(-120f, -235f), new Vector2(56f, 40f));
            Button browseRight = CreateButton("BrowseRightBtn", browseTab.transform, ">", new Vector2(120f, -235f), new Vector2(56f, 40f));
            Text browsePageText = CreateLegacyText("BrowsePageText", browseTab.transform, "Page 1/1", new Vector2(0f, -235f), new Vector2(140f, 36f));

            // Create Tab
            GameObject createTab = CreatePanel("CreateTab", bg.transform, new Color(0f, 0f, 0f, 0f));
            ConfigureBodyRect(createTab.GetComponent<RectTransform>());

            GameObject createContent = CreateUIObject("CreatePageContent", createTab.transform);
            StretchFull(createContent.GetComponent<RectTransform>());

            // First 3 children preserved by DollWardrobeMenu.Create (left/right/pageText)
            Button createLeft = CreateButton("CreateLeftBtn", createContent.transform, "<", new Vector2(-120f, -235f), new Vector2(56f, 40f));
            Button createRight = CreateButton("CreateRightBtn", createContent.transform, ">", new Vector2(120f, -235f), new Vector2(56f, 40f));
            Text createPageText = CreateLegacyText("CreatePageText", createContent.transform, "Page 1/1", new Vector2(0f, -235f), new Vector2(140f, 36f));
            Button importPngBtn = CreateButton("ImportPngBtn", createTab.transform, "Import PNG", new Vector2(275f, -235f), new Vector2(130f, 40f));

            GameObject presetTemplate = CreatePresetTemplate(canvasGo.transform);
            presetTemplate.SetActive(false);

            // Result Tab
            GameObject resultTab = CreatePanel("ResultTab", bg.transform, new Color(0f, 0f, 0f, 0f));
            ConfigureBodyRect(resultTab.GetComponent<RectTransform>());
            Text resultText = CreateLegacyText("ResultText", resultTab.transform, "", new Vector2(0f, 180f), new Vector2(700f, 60f));
            GameObject resultImgGo = CreatePanel("ResultCardImage", resultTab.transform, Color.white);
            RectTransform resultImgRt = resultImgGo.GetComponent<RectTransform>();
            resultImgRt.anchoredPosition = new Vector2(0f, -30f);
            resultImgRt.sizeDelta = new Vector2(220f, 330f);

            // Loading Cycle
            GameObject loadingGo = CreatePanel("LoadingCycle", bg.transform, new Color(0.9f, 0.9f, 1f, 0.85f));
            RectTransform loadingRt = loadingGo.GetComponent<RectTransform>();
            loadingRt.sizeDelta = new Vector2(40f, 40f);
            loadingGo.SetActive(false);

            // Wire SerializedFields
            var so = new SerializedObject(menu);
            so.FindProperty("wardrobeCanvas").objectReferenceValue = canvas;
            so.FindProperty("browseTabButton").objectReferenceValue = browseBtn;
            so.FindProperty("createTabButton").objectReferenceValue = createBtn;
            so.FindProperty("resetClothingButton").objectReferenceValue = resetBtn;
            so.FindProperty("showCardsFolderButton").objectReferenceValue = cardsBtn;
            so.FindProperty("showUVsFolderButton").objectReferenceValue = uvsBtn;
            so.FindProperty("importPngButton").objectReferenceValue = importPngBtn;
            so.FindProperty("closeButton").objectReferenceValue = closeBtn;
            so.FindProperty("dollsSelectedText").objectReferenceValue = selectedTxt;
            so.FindProperty("loadingCycle").objectReferenceValue = loadingGo.transform;

            so.FindProperty("resultTab").objectReferenceValue = resultTab;
            so.FindProperty("resultProgressText").objectReferenceValue = resultText;
            so.FindProperty("resultCardImage").objectReferenceValue = resultImgGo.GetComponent<Image>();

            so.FindProperty("browseTab").objectReferenceValue = browseTab;
            var browserProp = so.FindProperty("clothingCardBrowser");
            browserProp.FindPropertyRelative("m_cardFolder").stringValue = "Cards/Clothing";
            browserProp.FindPropertyRelative("cardEntriesContainer").objectReferenceValue = browseGridRt;
            var browseScrollerProp = browserProp.FindPropertyRelative("cardScroller");
            browseScrollerProp.FindPropertyRelative("pageContent").objectReferenceValue = browseGridRt;
            browseScrollerProp.FindPropertyRelative("leftPageButton").objectReferenceValue = browseLeft;
            browseScrollerProp.FindPropertyRelative("rightPageButton").objectReferenceValue = browseRight;
            browseScrollerProp.FindPropertyRelative("pageText").objectReferenceValue = browsePageText;

            so.FindProperty("createTab").objectReferenceValue = createTab;
            var createScrollerProp = so.FindProperty("createCardScroller");
            createScrollerProp.FindPropertyRelative("pageContent").objectReferenceValue = createContent.GetComponent<RectTransform>();
            createScrollerProp.FindPropertyRelative("leftPageButton").objectReferenceValue = createLeft;
            createScrollerProp.FindPropertyRelative("rightPageButton").objectReferenceValue = createRight;
            createScrollerProp.FindPropertyRelative("pageText").objectReferenceValue = createPageText;
            so.FindProperty("clothingPresetUIPrefab").objectReferenceValue = presetTemplate;

            var catalogProp = so.FindProperty("clothingCatalog");
            catalogProp.arraySize = presets.Count;
            for (int i = 0; i < presets.Count; i++)
            {
                catalogProp.GetArrayElementAtIndex(i).objectReferenceValue = presets[i];
            }

            so.FindProperty("fallbackClothingMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>($"{MaterialsDir}/default_shirt.mat");

            so.ApplyModifiedPropertiesWithoutUndo();
            canvasGo.SetActive(true);

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        private static void WireExistingWardrobeCanvas(DollWardrobeMenu menu, Canvas canvas, List<ClothingPreset> presets)
        {
            GameObject canvasGo = canvas.gameObject;
            var gr = canvasGo.GetComponent<GraphicRaycaster>() ?? canvasGo.AddComponent<GraphicRaycaster>();
            gr.ignoreReversedGraphics = false;

            var tdgr = canvasGo.GetComponent<TrackedDeviceGraphicRaycaster>() ?? canvasGo.AddComponent<TrackedDeviceGraphicRaycaster>();
            tdgr.ignoreReversedGraphics = false;
            tdgr.checkFor2DOcclusion = false;
            tdgr.checkFor3DOcclusion = false;

            var so = new SerializedObject(menu);
            so.FindProperty("wardrobeCanvas").objectReferenceValue = canvas;

            foreach (var btn in canvasGo.GetComponentsInChildren<Button>(true))
            {
                string n = btn.name.ToLowerInvariant();
                string label = GetButtonLabel(btn).ToLowerInvariant();

                if (n.Contains("browsetab") || label == "browse")
                    so.FindProperty("browseTabButton").objectReferenceValue = btn;
                else if (n.Contains("createtab") || label == "create")
                    so.FindProperty("createTabButton").objectReferenceValue = btn;
                else if (n.Contains("reset") || label.Contains("reset"))
                    so.FindProperty("resetClothingButton").objectReferenceValue = btn;
                else if (n.Contains("cardfolder") || label.Contains("card folder"))
                    so.FindProperty("showCardsFolderButton").objectReferenceValue = btn;
                else if (n.Contains("uv") || label.Contains("uv"))
                    so.FindProperty("showUVsFolderButton").objectReferenceValue = btn;
                else if (n.Contains("close") || label == "x")
                    so.FindProperty("closeButton").objectReferenceValue = btn;
            }

            GameObject browseTab = FindChildByNameContains(canvasGo.transform, "browse", excludeButton: true);
            GameObject createTab = FindChildByNameContains(canvasGo.transform, "create", excludeButton: true);
            GameObject resultTab = FindChildByNameContains(canvasGo.transform, "result", excludeButton: true);

            if (browseTab != null)
            {
                so.FindProperty("browseTab").objectReferenceValue = browseTab;
                var browserProp = so.FindProperty("clothingCardBrowser");
                browserProp.FindPropertyRelative("m_cardFolder").stringValue = "Cards/Clothing";
                WireScrollerInRoot(browseTab.transform, browserProp.FindPropertyRelative("cardScroller"));

                // Find the container that holds the card entry buttons (e.g. 10 slots)
                RectTransform entriesContainer = FindCardEntriesContainer(browseTab.transform);
                if (entriesContainer != null)
                {
                    browserProp.FindPropertyRelative("cardEntriesContainer").objectReferenceValue = entriesContainer;
                }
            }

            if (createTab != null)
            {
                so.FindProperty("createTab").objectReferenceValue = createTab;
                WireScrollerInRoot(createTab.transform, so.FindProperty("createCardScroller"));

                Transform existingTemplate = canvasGo.transform.Find("ClothingPresetUITemplate");
                GameObject presetTemplate = existingTemplate != null
                    ? existingTemplate.gameObject
                    : CreatePresetTemplate(canvasGo.transform);
                presetTemplate.SetActive(false);
                so.FindProperty("clothingPresetUIPrefab").objectReferenceValue = presetTemplate;
            }

            if (resultTab != null)
            {
                so.FindProperty("resultTab").objectReferenceValue = resultTab;
                var resText = resultTab.GetComponentInChildren<Text>(true);
                if (resText != null) so.FindProperty("resultProgressText").objectReferenceValue = resText;
                var resImg = resultTab.GetComponentInChildren<Image>(true);
                if (resImg != null) so.FindProperty("resultCardImage").objectReferenceValue = resImg;
            }

            foreach (var tmp in canvasGo.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (tmp.name.ToLowerInvariant().Contains("select") || tmp.text.ToLowerInvariant().Contains("selected"))
                {
                    so.FindProperty("dollsSelectedText").objectReferenceValue = tmp;
                    break;
                }
            }

            Transform loading = FindTransformByNameContains(canvasGo.transform, "loading");
            if (loading != null) so.FindProperty("loadingCycle").objectReferenceValue = loading;

            var catalogProp = so.FindProperty("clothingCatalog");
            catalogProp.arraySize = presets.Count;
            for (int i = 0; i < presets.Count; i++)
            {
                catalogProp.GetArrayElementAtIndex(i).objectReferenceValue = presets[i];
            }

            so.FindProperty("fallbackClothingMaterial").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>($"{MaterialsDir}/default_shirt.mat");

            so.ApplyModifiedPropertiesWithoutUndo();
            canvasGo.SetActive(true);
            Debug.Log($"[WardrobeSetupBuilder] Wired existing Canvas '{canvas.name}' (Browse={browseTab != null}, Create={createTab != null}, Result={resultTab != null}).");
        }

        private static string GetButtonLabel(Button btn)
        {
            var txt = btn.GetComponentInChildren<Text>(true);
            if (txt != null && !string.IsNullOrEmpty(txt.text)) return txt.text.Trim();
            var tmp = btn.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null && !string.IsNullOrEmpty(tmp.text)) return tmp.text.Trim();
            return string.Empty;
        }

        private static GameObject FindChildByNameContains(Transform root, string keyword, bool excludeButton)
        {
            // Prefer direct children first so we don't grab a nested sub-panel inside a disabled tab
            for (int i = 0; i < root.childCount; i++)
            {
                Transform t = root.GetChild(i);
                if (excludeButton && t.GetComponent<Button>() != null) continue;
                if (t.name.ToLowerInvariant().Contains(keyword)) return t.gameObject;
            }
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                if (excludeButton && t.GetComponent<Button>() != null) continue;
                if (t.name.ToLowerInvariant().Contains(keyword)) return t.gameObject;
            }
            return null;
        }

        private static Transform FindTransformByNameContains(Transform root, string keyword)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t != root && t.name.ToLowerInvariant().Contains(keyword)) return t;
            }
            return null;
        }

        private static RectTransform FindCardEntriesContainer(Transform browseRoot)
        {
            RectTransform best = null;
            int bestCount = 0;
            foreach (var rt in browseRoot.GetComponentsInChildren<RectTransform>(true))
            {
                int btnChildren = 0;
                for (int i = 0; i < rt.childCount; i++)
                {
                    if (rt.GetChild(i).GetComponent<Button>() != null) btnChildren++;
                }
                if (btnChildren >= 4 && btnChildren > bestCount)
                {
                    bestCount = btnChildren;
                    best = rt;
                }
            }
            return best;
        }

        private static void WireScrollerInRoot(Transform root, SerializedProperty scrollerProp)
        {
            if (scrollerProp == null) return;
            foreach (var btn in root.GetComponentsInChildren<Button>(true))
            {
                string n = btn.name.ToLowerInvariant();
                string label = GetButtonLabel(btn);
                if (n.Contains("left") || n.Contains("prev") || label == "<")
                    scrollerProp.FindPropertyRelative("leftPageButton").objectReferenceValue = btn;
                else if (n.Contains("right") || n.Contains("next") || label == ">")
                    scrollerProp.FindPropertyRelative("rightPageButton").objectReferenceValue = btn;
            }

            foreach (var txt in root.GetComponentsInChildren<Text>(true))
            {
                if (txt.name.ToLowerInvariant().Contains("page") || txt.text.ToLowerInvariant().Contains("page"))
                {
                    scrollerProp.FindPropertyRelative("pageText").objectReferenceValue = txt;
                    scrollerProp.FindPropertyRelative("pageContent").objectReferenceValue = txt.transform.parent as RectTransform;
                    break;
                }
            }
        }

        private static void WireStegosaurusMasks(Stegosaurus stego)
        {
            var so = new SerializedObject(stego);
            AssignIfNull(so, "skinPackingMask", "Assets/Textures/CardData/skinPackingMask.psd");
            AssignIfNull(so, "skinCardBorderAlpha", "Assets/Textures/CardData/skinCardBorderAlpha.psd");
            AssignIfNull(so, "skinCardBorderGrey", "Assets/Textures/CardData/skinCardBorderGrey.psd");
            AssignIfNull(so, "clothingPackingMask", "Assets/Textures/CardData/clothingPackingMask.psd");
            AssignIfNull(so, "clothingCardBorderAlpha", "Assets/Textures/CardData/clothingCardBorderAlpha.psd");
            AssignIfNull(so, "clothingCardBorderGrey", "Assets/Textures/CardData/clothingCardBorderGrey.psd");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AssignIfNull(SerializedObject so, string propName, string path)
        {
            var prop = so.FindProperty(propName);
            if (prop != null && prop.objectReferenceValue == null)
            {
                prop.objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
        }

        private static GameObject CreatePresetTemplate(Transform parent)
        {
            GameObject root = CreatePanel("ClothingPresetUITemplate", parent, new Color(0.22f, 0.24f, 0.30f, 1f));
            root.AddComponent<Button>();
            root.GetComponent<RectTransform>().sizeDelta = new Vector2(150f, 175f);

            Text title = CreateLegacyText("Title", root.transform, "Preset", new Vector2(0f, -68f), new Vector2(140f, 30f));
            title.fontSize = 16;

            GameObject icon = CreatePanel("Icon", root.transform, Color.white);
            RectTransform iconRt = icon.GetComponent<RectTransform>();
            iconRt.anchoredPosition = new Vector2(0f, 14f);
            iconRt.sizeDelta = new Vector2(110f, 110f);
            return root;
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color)
        {
            GameObject go = CreateUIObject(name, parent);
            Image img = go.AddComponent<Image>();
            img.color = color;
            return go;
        }

        private static Button CreateButton(string name, Transform parent, string label, Vector2 pos, Vector2 size)
        {
            GameObject go = CreatePanel(name, parent, new Color(0.24f, 0.27f, 0.35f, 1f));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Button btn = go.AddComponent<Button>();

            Text txt = CreateLegacyText("Label", go.transform, label, Vector2.zero, size);
            txt.fontSize = 16;
            return btn;
        }

        private static Text CreateLegacyText(string name, Transform parent, string content, Vector2 pos, Vector2 size)
        {
            GameObject go = CreateUIObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text txt = go.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.text = content;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = Color.white;
            return txt;
        }

        private static TextMeshProUGUI CreateTMP(string name, Transform parent, string content, Vector2 pos, Vector2 size)
        {
            GameObject go = CreateUIObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = content;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            return tmp;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void ConfigureBodyRect(RectTransform rt)
        {
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.offsetMin = new Vector2(12f, 12f);
            rt.offsetMax = new Vector2(-12f, -72f);
        }
    }
}
