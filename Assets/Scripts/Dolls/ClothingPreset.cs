using UnityEngine;

namespace Viva.Dolls
{
    /// <summary>
    /// Defines a wearable clothing or accessory piece for Dolls, including its slot,
    /// prefab/mesh, preview sprite, and optional head-shape compatibility flag.
    /// </summary>
    [CreateAssetMenu(fileName = "ClothingPreset", menuName = "OpenViva/Dolls/Clothing Preset", order = 1)]
    public class ClothingPreset : ScriptableObject
    {
        public enum WearType
        {
            TORSO,
            HANDS,
            SKIRT,
            FOOTWEAR,
            SOCKS,
            GROIN,
            LEGWEAR,
            HEAD_ACCESSORY,
            FULL_BODY,
            FACEWEAR,
        }

        public enum Attribute
        {
            OBJECT,
            DEFORM,
            CLOTH
        }

        [Header("Identity")]
        public string clothingPieceName;
        public bool enable = true;
        public WearType wearType;
        public Attribute attribute = Attribute.CLOTH;

        [Header("Assets")]
        public GameObject prefab;
        public Material defaultMaterial;
        public Sprite preview;
        public Texture2D uvTemplate;

        [Header("Compatibility")]
        [Tooltip("Marks items (e.g. cat ears, glasses) that may require specific head shapes or non-therian rigs.")]
        public bool requiresCompatibleHead = false;
    }
}
