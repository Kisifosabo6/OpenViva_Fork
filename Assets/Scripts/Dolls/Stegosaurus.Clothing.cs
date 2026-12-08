using System.Collections;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Viva.Dolls
{
    public partial class Stegosaurus : MonoBehaviour
    {
        public class UnpackedClothingTexture : UnpackedCard
        {
            public readonly Texture2D texture;
            public readonly string clothingPieceName;
            public readonly string clothingTextureName;

            public UnpackedClothingTexture(byte version, Texture2D texture, string clothingPieceName, string clothingTextureName)
                : base(version, CardType.CUSTOM_CLOTHING_TEXTURE)
            {
                this.texture = texture;
                this.clothingPieceName = clothingPieceName;
                this.clothingTextureName = clothingTextureName;
            }

            protected override void OnDestroyAssociated()
            {
                if (texture != null) Destroy(texture);
            }
        }

        public class PackLossyTextureRequest
        {
            public string error;
            public readonly Texture2D target;
            public readonly Texture2D destination;
            public readonly byte[] metadata;
            public Texture2D result;
            public const byte LOSSY_TEXTURE_VERSION = 1;

            public PackLossyTextureRequest(Texture2D target, Texture2D destination, string clothingPieceName, string clothingTextureName)
            {
                this.target = target;
                this.destination = destination;
                metadata = CreateMetadata(clothingPieceName, clothingTextureName);
            }

            private static byte[] CreateMetadata(string clothingPieceName, string clothingTextureName)
            {
                byte[] pieceBytes = Encoding.UTF8.GetBytes(clothingPieceName ?? string.Empty);
                byte[] texBytes = Encoding.UTF8.GetBytes(clothingTextureName ?? string.Empty);
                int size = 5 + pieceBytes.Length + texBytes.Length;
                if (size > 256)
                {
                    Debug.LogError("[Stegosaurus] Clothing card metadata exceeds 256 bytes.");
                    return null;
                }

                using (var ms = new MemoryStream(256))
                {
                    ms.WriteByte(LOSSY_TEXTURE_VERSION);
                    ms.WriteByte((byte)UnpackedCard.CardType.CUSTOM_CLOTHING_TEXTURE);
                    ms.WriteByte((byte)pieceBytes.Length);
                    ms.Write(pieceBytes, 0, pieceBytes.Length);
                    ms.WriteByte((byte)texBytes.Length);
                    ms.Write(texBytes, 0, texBytes.Length);
                    return ms.ToArray();
                }
            }
        }

        public class UnpackClothingTextureRequest
        {
            public readonly Texture2D cardTexture;
            public UnpackedClothingTexture result;
            public string error;

            public UnpackClothingTextureRequest(Texture2D cardTexture)
            {
                this.cardTexture = cardTexture;
            }
        }

        [Header("Clothing Card Masks (falls back to Skin masks if unset)")]
        [SerializeField] public Texture2D clothingPackingMask;
        [SerializeField] public Texture2D clothingCardBorderAlpha;
        [SerializeField] public Texture2D clothingCardBorderGrey;

        private Texture2D ResolveClothingPackingMask()
        {
            if (clothingPackingMask != null) return clothingPackingMask;
#if UNITY_EDITOR
            clothingPackingMask = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/CardData/clothingPackingMask.psd");
            if (clothingPackingMask != null) return clothingPackingMask;
#endif
            Debug.LogWarning("[Stegosaurus] clothingPackingMask is unassigned; falling back to skinPackingMask (clothing cards may decode with artifacts).");
            return skinPackingMask;
        }

        private Texture2D ResolveClothingBorderAlpha()
        {
            if (clothingCardBorderAlpha != null) return clothingCardBorderAlpha;
#if UNITY_EDITOR
            clothingCardBorderAlpha = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/CardData/clothingCardBorderAlpha.psd");
            if (clothingCardBorderAlpha != null) return clothingCardBorderAlpha;
#endif
            return skinCardBorderAlpha;
        }

        private Texture2D ResolveClothingBorderGrey()
        {
            if (clothingCardBorderGrey != null) return clothingCardBorderGrey;
#if UNITY_EDITOR
            clothingCardBorderGrey = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/CardData/clothingCardBorderGrey.psd");
            if (clothingCardBorderGrey != null) return clothingCardBorderGrey;
#endif
            return skinCardBorderGrey;
        }

        public IEnumerator ExecuteUnpackClothingCard(UnpackClothingTextureRequest request)
        {
            if (request == null || request.cardTexture == null)
            {
                if (request != null) request.error = "[Stegosaurus] Target card texture is null!";
                yield break;
            }

            Texture2D packingMask = ResolveClothingPackingMask();
            string error = null;
            bool valid = IsValidCardFormat(
                request.cardTexture,
                new[] { TextureFormat.ARGB32, TextureFormat.RGBA32, TextureFormat.RGB24 },
                ref error
            );
            valid &= IsValidCardFormat(packingMask, new[] { TextureFormat.Alpha8 }, ref error);

            if (!valid)
            {
                request.error = error;
                yield break;
            }

            byte[] targetData = request.cardTexture.GetRawTextureData();
            byte[] targetByteArray = ExtractRgbBytes(request.cardTexture.format, targetData);

            byte version = targetByteArray[0];
            byte cardType = targetByteArray[1];
            if (cardType != (byte)UnpackedCard.CardType.CUSTOM_CLOTHING_TEXTURE)
            {
                request.error = "[Stegosaurus] Wrong card type. Expected a clothing card.";
                yield break;
            }

            byte[] metadata = new byte[256];
            System.Array.Copy(targetByteArray, metadata, 256);

            byte[] maskData = packingMask.GetRawTextureData();
            var nativeMaskData = new NativeArray<byte>(maskData, Allocator.Persistent);
            var nativeTargetArray = new NativeArray<byte>(targetByteArray, Allocator.Persistent);
            var unpackJob = new UnpackClothingCardJob(nativeMaskData, nativeTargetArray);
            JobHandle jobHandle = unpackJob.Schedule();

            while (!jobHandle.IsCompleted)
            {
                yield return null;
            }
            jobHandle.Complete();

            byte[] destDataRGB = new byte[PACK_SIZE * PACK_SIZE * 3];
            unpackJob.resultData.CopyTo(destDataRGB);

            nativeMaskData.Dispose();
            nativeTargetArray.Dispose();
            unpackJob.resultData.Dispose();

            Texture2D sourceTexture = new Texture2D(PACK_SIZE, PACK_SIZE, TextureFormat.ARGB32, false, false);
            yield return null;

            byte[] destData = new byte[PACK_SIZE * PACK_SIZE * 4];
            int finalIndex = 0;
            int rgbIndex = 0;
            for (int i = 0; i < PACK_SIZE * PACK_SIZE; i++)
            {
                byte r = destDataRGB[rgbIndex++];
                byte g = destDataRGB[rgbIndex++];
                byte b = destDataRGB[rgbIndex++];
                bool isTransparent = b == 255;
                destData[finalIndex++] = isTransparent ? (byte)0 : (byte)255;
                destData[finalIndex++] = isTransparent ? (byte)0 : r;
                destData[finalIndex++] = isTransparent ? (byte)0 : g;
                destData[finalIndex++] = isTransparent ? (byte)0 : b;
            }

            sourceTexture.LoadRawTextureData(destData);
            yield return null;
            sourceTexture.Apply();
            sourceTexture.wrapMode = TextureWrapMode.Clamp;

            byte pieceLen = metadata[2];
            string clothingPieceName = Encoding.UTF8.GetString(metadata, 3, pieceLen);
            byte texLen = metadata[3 + pieceLen];
            string clothingTextureName = Encoding.UTF8.GetString(metadata, 4 + pieceLen, texLen);
            request.result = new UnpackedClothingTexture(version, sourceTexture, clothingPieceName, clothingTextureName);
        }

        public IEnumerator ExecutePackClothingCard(PackLossyTextureRequest request)
        {
            if (request == null) yield break;

            Texture2D packingMask = ResolveClothingPackingMask();
            Texture2D borderAlpha = ResolveClothingBorderAlpha();
            Texture2D borderGrey = ResolveClothingBorderGrey();

            bool valid = true;
            if (request.target == null || request.target.width != PACK_SIZE || request.target.height != PACK_SIZE)
            {
                request.error += $"\n[Stegosaurus] Clothing target texture must be {PACK_SIZE}x{PACK_SIZE}.";
                valid = false;
            }
            valid &= IsValidCardFormat(request.destination, new[] { TextureFormat.RGB24 }, ref request.error);
            valid &= IsValidCardFormat(borderAlpha, new[] { TextureFormat.Alpha8 }, ref request.error);
            valid &= IsValidCardFormat(borderGrey, new[] { TextureFormat.Alpha8 }, ref request.error);
            valid &= IsValidCardFormat(packingMask, new[] { TextureFormat.Alpha8 }, ref request.error);

            if (request.metadata == null || request.metadata.Length >= 256)
            {
                request.error += "\n[Stegosaurus] Invalid or oversized clothing metadata.";
                valid = false;
            }

            if (!valid) yield break;

            var nativeTargetColor = new NativeArray<byte>(request.target.GetRawTextureData(), Allocator.Persistent);
            var nativeMaskData = new NativeArray<byte>(packingMask.GetRawTextureData(), Allocator.Persistent);
            var nativeDestArray = new NativeArray<byte>(request.destination.GetRawTextureData(), Allocator.Persistent);
            var nativeBorderAlpha = new NativeArray<byte>(borderAlpha.GetRawTextureData(), Allocator.Persistent);
            var nativeBorderGrey = new NativeArray<byte>(borderGrey.GetRawTextureData(), Allocator.Persistent);

            var packJob = new PackClothingCardJob(
                nativeTargetColor,
                nativeMaskData,
                nativeBorderAlpha,
                nativeBorderGrey,
                nativeDestArray
            );
            JobHandle jobHandle = packJob.Schedule();

            while (!jobHandle.IsCompleted)
            {
                yield return null;
            }
            jobHandle.Complete();

            byte[] destData = new byte[nativeDestArray.Length];
            packJob.nativeDestArray.CopyTo(destData);

            nativeTargetColor.Dispose();
            nativeMaskData.Dispose();
            nativeDestArray.Dispose();
            nativeBorderAlpha.Dispose();
            nativeBorderGrey.Dispose();

            for (int i = 0; i < request.metadata.Length; i++)
            {
                destData[i] = request.metadata[i];
            }

            request.result = CreateCard(destData, request.target.name);
        }

        private static byte[] ExtractRgbBytes(TextureFormat format, byte[] targetData)
        {
            if (format == TextureFormat.RGB24) return targetData;

            byte[] rgb = new byte[(targetData.Length * 3) / 4];
            int rgbIndex = 0;
            int rgbaIndex = 0;
            bool isArgb = format == TextureFormat.ARGB32;
            while (rgbIndex < rgb.Length)
            {
                if (isArgb) rgbaIndex++;
                rgb[rgbIndex++] = targetData[rgbaIndex++];
                rgb[rgbIndex++] = targetData[rgbaIndex++];
                rgb[rgbIndex++] = targetData[rgbaIndex++];
                if (!isArgb) rgbaIndex++;
            }
            return rgb;
        }
    }
}
