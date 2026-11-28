using UnityEngine;

namespace AdvancedProceduralSkybox
{
    [ExecuteAlways]
    [AddComponentMenu("Skybox/Sun Property")]
    public class SunProperty : MonoBehaviour
    {
        [Tooltip("Target skybox material. If left empty, uses RenderSettings.skybox.")]
        [SerializeField] private Material skyboxMaterial;

        [Tooltip("If true, points towards the sun using -transform.forward (standard for Unity Directional Lights).")]
        [SerializeField] private bool useInvertedDirection = true;

        private void Update()
        {
            Material targetMat = skyboxMaterial != null ? skyboxMaterial : RenderSettings.skybox;
            if (targetMat != null)
            {
                Vector3 dir = useInvertedDirection ? -transform.forward : transform.forward;
                SkyboxProperty.SetSunDirection(targetMat, dir);
            }
        }
    }
}
