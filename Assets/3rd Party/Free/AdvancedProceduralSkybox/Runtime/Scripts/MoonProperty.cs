using UnityEngine;

namespace AdvancedProceduralSkybox
{
    [ExecuteAlways]
    [AddComponentMenu("Skybox/Moon Property")]
    public class MoonProperty : MonoBehaviour
    {
        [Tooltip("Target skybox material. If left empty, uses RenderSettings.skybox.")]
        [SerializeField] private Material skyboxMaterial;

        private void Update()
        {
            Material targetMat = skyboxMaterial != null ? skyboxMaterial : RenderSettings.skybox;
            if (targetMat != null)
            {
                SkyboxProperty.SetMoonMatrix(targetMat, transform);
            }
        }
    }
}
