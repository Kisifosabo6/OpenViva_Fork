using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AdvancedProceduralSkybox.Editor
{
    public class StarfieldGeneratorWindow : EditorWindow
    {
        [System.Serializable]
        public class StarColorClass
        {
            public string name = "White Star";
            public Color color = Color.white;
            [Range(0f, 100f)]
            public float prevalencePercent = 50f;

            public StarColorClass(string name, Color color, float prevalence)
            {
                this.name = name;
                this.color = color;
                this.prevalencePercent = prevalence;
            }
        }

        [System.Serializable]
        public class StarSizeTier
        {
            public string name = "Small";
            [Range(0f, 100f)]
            public float prevalencePercent = 70f;
            public float minRadiusPixels = 0.6f;
            public float maxRadiusPixels = 1.1f;
            public float minBrightness = 0.4f;
            public float maxBrightness = 0.8f;
            public float haloStrength = 0.0f;

            public StarSizeTier(string name, float prevalence, float minR, float maxR, float minB, float maxB, float halo)
            {
                this.name = name;
                this.prevalencePercent = prevalence;
                this.minRadiusPixels = minR;
                this.maxRadiusPixels = maxR;
                this.minBrightness = minB;
                this.maxBrightness = maxB;
                this.haloStrength = halo;
            }
        }

        [SerializeField] private Material targetSkyboxMaterial;
        [SerializeField] private int totalStarCount = 3500;
        [SerializeField] private int textureWidth = 2048; // 2:1 equirectangular
        [SerializeField] private int seed = 42;
        [SerializeField] private bool autoApplyToSkybox = true;

        [SerializeField]
        private List<StarColorClass> colorClasses = new List<StarColorClass>();

        [SerializeField]
        private List<StarSizeTier> sizeTiers = new List<StarSizeTier>();

        private Vector2 scrollPos;

        [MenuItem("Tools/Skybox/Procedural Starfield Generator")]
        [MenuItem("Window/Skybox/Procedural Starfield Generator")]
        public static void Open()
        {
            var window = GetWindow<StarfieldGeneratorWindow>("Starfield Generator");
            window.minSize = new Vector2(400, 560);
            window.Show();
        }

        private void OnEnable()
        {
            if (targetSkyboxMaterial == null)
            {
                targetSkyboxMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/AdvancedProceduralSkybox.mat");
                if (targetSkyboxMaterial == null)
                {
                    targetSkyboxMaterial = RenderSettings.skybox;
                }
            }

            if (colorClasses == null || colorClasses.Count == 0)
            {
                LoadRealisticColorPreset();
            }

            if (sizeTiers == null || sizeTiers.Count == 0)
            {
                LoadDefaultSizePreset();
            }
        }

        private void LoadRealisticColorPreset()
        {
            colorClasses = new List<StarColorClass>
            {
                new StarColorClass("Class O/B (Blue-White)", new Color(0.61f, 0.72f, 1.0f), 15f),
                new StarColorClass("Class A/F (Pure White)", new Color(0.92f, 0.95f, 1.0f), 50f),
                new StarColorClass("Class G (Yellow / Sun)", new Color(1.0f, 0.92f, 0.75f), 22f),
                new StarColorClass("Class K/M (Orange / Red)", new Color(1.0f, 0.58f, 0.42f), 13f)
            };
        }

        private void LoadFantasyColorPreset()
        {
            colorClasses = new List<StarColorClass>
            {
                new StarColorClass("Diamond White", new Color(1.0f, 1.0f, 1.0f), 35f),
                new StarColorClass("Celestial Cyan", new Color(0.48f, 0.88f, 1.0f), 25f),
                new StarColorClass("Golden Amber", new Color(1.0f, 0.82f, 0.45f), 20f),
                new StarColorClass("Nebula Violet", new Color(0.85f, 0.62f, 1.0f), 12f),
                new StarColorClass("Rose Pink", new Color(1.0f, 0.62f, 0.78f), 8f)
            };
        }

        private void LoadMonochromePreset()
        {
            colorClasses = new List<StarColorClass>
            {
                new StarColorClass("Brilliant White", new Color(1.0f, 1.0f, 1.0f), 80f),
                new StarColorClass("Soft Silver", new Color(0.85f, 0.90f, 1.0f), 20f)
            };
        }

        private void LoadDefaultSizePreset()
        {
            sizeTiers = new List<StarSizeTier>
            {
                new StarSizeTier("Small (Distant pinpricks)", 75f, 0.5f, 1.0f, 0.35f, 0.75f, 0.0f),
                new StarSizeTier("Medium (Standard stars)", 20f, 1.1f, 2.0f, 0.75f, 1.0f, 0.15f),
                new StarSizeTier("Bright Giants (with subtle halo)", 5f, 2.2f, 4.0f, 1.0f, 1.5f, 0.45f)
            };
        }

        private void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Procedural Starfield Generator", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Generate a customized procedural star cubemap with configurable color prevalence and size distribution. Zero runtime GPU cost.", MessageType.Info);

            EditorGUILayout.Space(8);
            targetSkyboxMaterial = (Material)EditorGUILayout.ObjectField("Skybox Material", targetSkyboxMaterial, typeof(Material), false);
            autoApplyToSkybox = EditorGUILayout.Toggle("Auto-Apply to Material", autoApplyToSkybox);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("General Settings", EditorStyles.boldLabel);
            totalStarCount = EditorGUILayout.IntSlider("Total Star Count", totalStarCount, 500, 15000);

            string[] resLabels = { "1024 x 512 (Fast / Low Memory)", "2048 x 1024 (Recommended)", "4096 x 2048 (Ultra Crisp)" };
            int[] resValues = { 1024, 2048, 4096 };
            int selectedIndex = Array.IndexOf(resValues, textureWidth);
            if (selectedIndex < 0) selectedIndex = 1;
            selectedIndex = EditorGUILayout.Popup("Resolution", selectedIndex, resLabels);
            textureWidth = resValues[selectedIndex];

            EditorGUILayout.BeginHorizontal();
            seed = EditorGUILayout.IntField("Random Seed", seed);
            if (GUILayout.Button("Randomize", GUILayout.Width(85)))
            {
                seed = UnityEngine.Random.Range(1, 999999);
            }
            EditorGUILayout.EndHorizontal();

            // ================= COLOR CLASSES =================
            EditorGUILayout.Space(12);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Celestial Body Colors & Prevalence", EditorStyles.boldLabel);
            if (GUILayout.Button("Normalize %", EditorStyles.miniButton, GUILayout.Width(90)))
            {
                NormalizeColorPercentages();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Presets:", GUILayout.Width(55));
            if (GUILayout.Button("Realistic", EditorStyles.miniButton)) LoadRealisticColorPreset();
            if (GUILayout.Button("Fantasy / Anime", EditorStyles.miniButton)) LoadFantasyColorPreset();
            if (GUILayout.Button("Monochrome", EditorStyles.miniButton)) LoadMonochromePreset();
            EditorGUILayout.EndHorizontal();

            float totalColorPercent = 0f;
            for (int i = 0; i < colorClasses.Count; i++)
            {
                totalColorPercent += colorClasses[i].prevalencePercent;
            }

            if (Mathf.Abs(totalColorPercent - 100f) > 0.5f)
            {
                EditorGUILayout.HelpBox($"Current total percentage: {totalColorPercent:F1}%. Click 'Normalize %' to balance to 100%.", MessageType.Warning);
            }

            for (int i = 0; i < colorClasses.Count; i++)
            {
                var entry = colorClasses[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                entry.name = EditorGUILayout.TextField(entry.name, GUILayout.Width(170));
                entry.color = EditorGUILayout.ColorField(entry.color);
                if (GUILayout.Button("X", GUILayout.Width(22)))
                {
                    colorClasses.RemoveAt(i);
                    break;
                }
                EditorGUILayout.EndHorizontal();

                entry.prevalencePercent = EditorGUILayout.Slider("Prevalence %", entry.prevalencePercent, 0f, 100f);
                EditorGUILayout.EndVertical();
            }

            if (GUILayout.Button("+ Add Celestial Color Class"))
            {
                colorClasses.Add(new StarColorClass("New Star Class", Color.white, 10f));
            }

            // ================= SIZE TIERS =================
            EditorGUILayout.Space(12);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Star Sizes & Prevalence", EditorStyles.boldLabel);
            if (GUILayout.Button("Reset Sizes", EditorStyles.miniButton, GUILayout.Width(90)))
            {
                LoadDefaultSizePreset();
            }
            EditorGUILayout.EndHorizontal();

            for (int i = 0; i < sizeTiers.Count; i++)
            {
                var tier = sizeTiers[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField(tier.name, EditorStyles.boldLabel);
                tier.prevalencePercent = EditorGUILayout.Slider("Prevalence %", tier.prevalencePercent, 0f, 100f);
                EditorGUILayout.BeginHorizontal();
                tier.minRadiusPixels = EditorGUILayout.FloatField("Min Radius", tier.minRadiusPixels);
                tier.maxRadiusPixels = EditorGUILayout.FloatField("Max Radius", tier.maxRadiusPixels);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                tier.minBrightness = EditorGUILayout.FloatField("Min Bright", tier.minBrightness);
                tier.maxBrightness = EditorGUILayout.FloatField("Max Bright", tier.maxBrightness);
                EditorGUILayout.EndHorizontal();
                tier.haloStrength = EditorGUILayout.Slider("Halo Strength", tier.haloStrength, 0f, 1f);
                EditorGUILayout.EndVertical();
            }

            // ================= GENERATE BUTTON =================
            EditorGUILayout.Space(16);
            GUI.backgroundColor = new Color(0.4f, 0.85f, 0.5f);
            if (GUILayout.Button("Generate & Apply Starfield", GUILayout.Height(36)))
            {
                GenerateAndSaveStarfield();
            }
            GUI.backgroundColor = Color.white;

            EditorGUILayout.Space(10);
            EditorGUILayout.EndScrollView();
        }

        private void NormalizeColorPercentages()
        {
            float sum = 0f;
            foreach (var c in colorClasses) sum += c.prevalencePercent;
            if (sum <= 0.0001f) return;
            foreach (var c in colorClasses)
            {
                c.prevalencePercent = (c.prevalencePercent / sum) * 100f;
            }
        }

        private void GenerateAndSaveStarfield()
        {
            int width = textureWidth;
            int height = textureWidth / 2;

            NormalizeColorPercentages();

            UnityEngine.Random.InitState(seed);

            Color32[] pixels = new Color32[width * height];
            // Clear to pure black
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(0, 0, 0, 255);
            }

            // Cumulative color thresholds
            float[] colorCumWeights = new float[colorClasses.Count];
            float runningColorWeight = 0f;
            for (int i = 0; i < colorClasses.Count; i++)
            {
                runningColorWeight += Mathf.Max(0.001f, colorClasses[i].prevalencePercent);
                colorCumWeights[i] = runningColorWeight;
            }

            // Cumulative size thresholds
            float[] sizeCumWeights = new float[sizeTiers.Count];
            float runningSizeWeight = 0f;
            for (int i = 0; i < sizeTiers.Count; i++)
            {
                runningSizeWeight += Mathf.Max(0.001f, sizeTiers[i].prevalencePercent);
                sizeCumWeights[i] = runningSizeWeight;
            }

            float radPerPixelY = Mathf.PI / height;
            float scaleMultiplier = (float)height / 1024f;

            for (int s = 0; s < totalStarCount; s++)
            {
                // Uniform random point on unit sphere
                float z = 1f - 2f * UnityEngine.Random.value;
                float phi = UnityEngine.Random.value * Mathf.PI * 2f;
                float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
                Vector3 starDir = new Vector3(r * Mathf.Cos(phi), z, r * Mathf.Sin(phi));

                // Pick color
                float rndColor = UnityEngine.Random.value * runningColorWeight;
                Color chosenColor = Color.white;
                for (int c = 0; c < colorClasses.Count; c++)
                {
                    if (rndColor <= colorCumWeights[c] || c == colorClasses.Count - 1)
                    {
                        chosenColor = colorClasses[c].color;
                        break;
                    }
                }

                // Pick size tier
                float rndSize = UnityEngine.Random.value * runningSizeWeight;
                StarSizeTier chosenTier = sizeTiers[0];
                for (int t = 0; t < sizeTiers.Count; t++)
                {
                    if (rndSize <= sizeCumWeights[t] || t == sizeTiers.Count - 1)
                    {
                        chosenTier = sizeTiers[t];
                        break;
                    }
                }

                float starRadiusPixels = UnityEngine.Random.Range(chosenTier.minRadiusPixels, chosenTier.maxRadiusPixels) * scaleMultiplier;
                float starBrightness = UnityEngine.Random.Range(chosenTier.minBrightness, chosenTier.maxBrightness);
                float haloStrength = chosenTier.haloStrength;

                // Map star direction to equirectangular UV coordinates
                float elevation = Mathf.Asin(Mathf.Clamp(starDir.y, -1f, 1f));
                float azimuth = Mathf.Atan2(starDir.z, starDir.x);

                float centerU = (azimuth / (2f * Mathf.PI)) + 0.5f;
                float centerV = (elevation / Mathf.PI) + 0.5f;

                int cx = Mathf.RoundToInt(centerU * width);
                int cy = Mathf.RoundToInt(centerV * height);

                float cosElev = Mathf.Max(0.08f, Mathf.Cos(elevation));
                int spreadY = Mathf.CeilToInt(starRadiusPixels * 3.0f);
                int spreadX = Mathf.CeilToInt((starRadiusPixels * 3.0f) / cosElev);

                float angularRadius = starRadiusPixels * radPerPixelY;
                float cosMaxAngle = Mathf.Cos(angularRadius * 2.8f);

                for (int dy = -spreadY; dy <= spreadY; dy++)
                {
                    int py = cy + dy;
                    if (py < 0 || py >= height) continue;

                    float pElevation = ((py + 0.5f) / height - 0.5f) * Mathf.PI;
                    float cosPElev = Mathf.Cos(pElevation);
                    float sinPElev = Mathf.Sin(pElevation);

                    for (int dx = -spreadX; dx <= spreadX; dx++)
                    {
                        int px = (cx + dx) % width;
                        if (px < 0) px += width;

                        float pAzimuth = ((px + 0.5f) / width - 0.5f) * 2f * Mathf.PI;
                        Vector3 pixelDir = new Vector3(cosPElev * Mathf.Cos(pAzimuth), sinPElev, cosPElev * Mathf.Sin(pAzimuth));

                        float dot = Vector3.Dot(pixelDir, starDir);
                        if (dot > cosMaxAngle)
                        {
                            float angleDist = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f));
                            float normDist = angleDist / Mathf.Max(0.00001f, angularRadius);

                            // Gaussian core
                            float core = Mathf.Exp(-2.8f * normDist * normDist) * starBrightness;

                            // Soft outer halo for giants
                            float halo = 0f;
                            if (haloStrength > 0f)
                            {
                                halo = Mathf.Exp(-0.85f * normDist * normDist) * haloStrength * 0.4f;
                            }

                            float totalIntensity = core + halo;
                            if (totalIntensity > 0.002f)
                            {
                                int idx = py * width + px;
                                Color32 cur = pixels[idx];

                                float addR = chosenColor.r * totalIntensity * 255f;
                                float addG = chosenColor.g * totalIntensity * 255f;
                                float addB = chosenColor.b * totalIntensity * 255f;

                                pixels[idx] = new Color32(
                                    (byte)Mathf.Min(255, cur.r + Mathf.RoundToInt(addR)),
                                    (byte)Mathf.Min(255, cur.g + Mathf.RoundToInt(addG)),
                                    (byte)Mathf.Min(255, cur.b + Mathf.RoundToInt(addB)),
                                    255
                                );
                            }
                        }
                    }
                }
            }

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.SetPixels32(pixels);
            tex.Apply();

            byte[] pngBytes = tex.EncodeToPNG();
            DestroyImmediate(tex);

            string folder = "Assets/3rd Party/Free/AdvancedProceduralSkybox/Runtime/Textures";
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            string relativePath = $"{folder}/Stars_Procedural.png";
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), relativePath);
            File.WriteAllBytes(fullPath, pngBytes);

            AssetDatabase.Refresh();

            // Configure importer as Cubemap
            TextureImporter importer = AssetImporter.GetAtPath(relativePath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.textureShape = TextureImporterShape.TextureCube;
                importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical; // Latitude-Longitude (equirectangular)
                importer.filterMode = FilterMode.Bilinear;
                importer.sRGBTexture = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.maxTextureSize = width;
                importer.SaveAndReimport();
            }

            Cubemap generatedCubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(relativePath);
            if (generatedCubemap == null)
            {
                // Fallback attempt to load as Texture
                Texture loadedTex = AssetDatabase.LoadAssetAtPath<Texture>(relativePath);
                if (targetSkyboxMaterial != null && loadedTex != null)
                {
                    targetSkyboxMaterial.SetTexture("_StarCubemap", loadedTex);
                    EditorUtility.SetDirty(targetSkyboxMaterial);
                }
            }
            else if (autoApplyToSkybox && targetSkyboxMaterial != null)
            {
                targetSkyboxMaterial.SetTexture("_StarCubemap", generatedCubemap);
                EditorUtility.SetDirty(targetSkyboxMaterial);
            }

            AssetDatabase.SaveAssets();
            SceneView.RepaintAll();

            EditorUtility.DisplayDialog(
                "Starfield Generated!",
                $"Successfully generated procedural starfield ({totalStarCount} stars) with your color and size prevalence settings!\n\nSaved to: {relativePath}",
                "Awesome"
            );
        }
    }
}
