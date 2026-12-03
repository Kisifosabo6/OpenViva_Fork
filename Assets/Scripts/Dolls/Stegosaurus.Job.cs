using System.Collections;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Viva.Dolls
{
    public partial class Stegosaurus : MonoBehaviour
    {
        private struct UnpackLosslessDataJob : IJob
        {
            private readonly int payloadLength;
            public readonly NativeArray<byte> nativeMaskData;
            public readonly NativeArray<byte> nativeTargetByteArray;
            public NativeArray<byte> resultData;

            public UnpackLosslessDataJob(int _payloadLength, NativeArray<byte> _nativeMaskData, NativeArray<byte> _nativeTargetByteArray)
            {
                payloadLength = _payloadLength;
                nativeMaskData = _nativeMaskData;
                nativeTargetByteArray = _nativeTargetByteArray;
                resultData = new NativeArray<byte>(
                    payloadLength,
                    Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory
                );
            }

            public void Execute()
            {
                byte[] targetByteArray = new byte[nativeTargetByteArray.Length];
                for (int i = 0; i < targetByteArray.Length; i++)
                {
                    targetByteArray[i] = nativeTargetByteArray[i];
                }
                BitArray targetBitArray = new BitArray(targetByteArray);
                BitArray destBitArray = new BitArray((payloadLength + 3) * 8);

                int destBitIndex = 0;
                int targetBitIndex = 0;
                for (int i = 0; i < nativeMaskData.Length; i++)
                {
                    if (destBitIndex >= payloadLength * 8)
                    {
                        break;
                    }

                    if (!UsesCompression(nativeMaskData[i]))
                    {
                        for (int j = 0; j < 3; j++)
                        {
                            for (int b = 0; b < 8; b++)
                            {
                                destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            }
                        }
                    }
                    else
                    {
                        for (int j = 0; j < 3; j++)
                        {
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            targetBitIndex += 5;
                        }
                    }
                }

                byte[] tempResultPadded = new byte[payloadLength + 3];
                destBitArray.CopyTo(tempResultPadded, 0);

                byte[] resultDataByte = new byte[payloadLength];
                System.Array.Copy(tempResultPadded, resultDataByte, payloadLength);
                resultData.CopyFrom(resultDataByte);

                if (destBitIndex - payloadLength * 8 > 24)
                {
                    Debug.LogError("[Stegosaurus] Unpack mismatch: wrote extra bits +" + (destBitIndex - payloadLength * 8));
                }
            }
        }

        private struct UnpackClothingCardJob : IJob
        {
            public readonly NativeArray<byte> maskData;
            public readonly NativeArray<byte> nativeTargetByteArray;
            public NativeArray<byte> resultData;

            public UnpackClothingCardJob(NativeArray<byte> _maskData, NativeArray<byte> _nativeTargetByteArray)
            {
                maskData = _maskData;
                nativeTargetByteArray = _nativeTargetByteArray;
                resultData = new NativeArray<byte>(
                    PACK_SIZE * PACK_SIZE * 3,
                    Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory
                );
            }

            public void Execute()
            {
                byte[] targetByteArray = new byte[nativeTargetByteArray.Length];
                for (int i = 0; i < targetByteArray.Length; i++)
                {
                    targetByteArray[i] = nativeTargetByteArray[i];
                }
                BitArray targetBitArray = new BitArray(targetByteArray);
                BitArray destBitArray = new BitArray(PACK_SIZE * PACK_SIZE * 3 * 8);

                int targetBits = nativeTargetByteArray.Length * 8;
                int destBitIndex = 0;
                int targetBitIndex = 0;
                bool coupleNextByte = false;
                for (int i = 0; i < maskData.Length; i++)
                {
                    if (targetBitIndex + 24 >= targetBits || destBitIndex + 32 >= destBitArray.Length)
                    {
                        break;
                    }

                    if (!UsesCompression(maskData[i]) && !coupleNextByte)
                    {
                        for (int j = 0; j < 4; j++)
                        {
                            destBitArray.Set(destBitIndex++, true);
                            destBitArray.Set(destBitIndex++, true);
                            for (int b = 0; b < 6; b++)
                            {
                                destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            }
                        }
                    }
                    else
                    {
                        for (int j = 0; j < 3; j++)
                        {
                            if (!coupleNextByte)
                            {
                                destBitArray.Set(destBitIndex++, true);
                                destBitArray.Set(destBitIndex++, true);
                            }
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            destBitArray.Set(destBitIndex++, targetBitArray.Get(targetBitIndex++));
                            targetBitIndex += 5;
                            coupleNextByte = !coupleNextByte;
                        }
                    }
                }

                byte[] resultDataByte = new byte[resultData.Length];
                destBitArray.CopyTo(resultDataByte, 0);
                resultData.CopyFrom(resultDataByte);
            }
        }

        public struct PackClothingCardJob : IJob
        {
            public readonly NativeArray<byte> nativeTargetARGB;
            public readonly NativeArray<byte> nativeMaskData;
            public readonly NativeArray<byte> nativeCardBorderAlphaArray;
            public readonly NativeArray<byte> nativeCardBorderGreyArray;
            public NativeArray<byte> nativeDestArray;

            public PackClothingCardJob(
                NativeArray<byte> _nativeTargetARGB,
                NativeArray<byte> _nativeMaskData,
                NativeArray<byte> _nativeCardBorderAlphaArray,
                NativeArray<byte> _nativeCardBorderGreyArray,
                NativeArray<byte> _nativeDestArray)
            {
                nativeTargetARGB = _nativeTargetARGB;
                nativeMaskData = _nativeMaskData;
                nativeCardBorderAlphaArray = _nativeCardBorderAlphaArray;
                nativeCardBorderGreyArray = _nativeCardBorderGreyArray;
                nativeDestArray = _nativeDestArray;
            }

            public void Execute()
            {
                int pixelCount = nativeTargetARGB.Length / 4;
                byte[] targetData = new byte[pixelCount * 3];
                int byteIndex = 0;
                for (int i = 0; i < pixelCount; i++)
                {
                    targetData[byteIndex++] = nativeTargetARGB[i * 4 + 1];
                    targetData[byteIndex++] = nativeTargetARGB[i * 4 + 2];
                    byte blue = (byte)Mathf.Max(nativeTargetARGB[i * 4 + 3] - 5, 0);
                    byte alpha = nativeTargetARGB[i * 4];
                    targetData[byteIndex++] = (byte)Mathf.Min(blue + System.Convert.ToInt32(alpha < 127) * 255, 255);
                }

                for (int i = 0; i < PACK_SIZE * CARD_HEIGHT; i++)
                {
                    byte alpha = nativeCardBorderAlphaArray[i];
                    byte grey = nativeCardBorderGreyArray[i];
                    float t = alpha / 255.0f;
                    nativeDestArray[i * 3] = (byte)Mathf.LerpUnclamped(nativeDestArray[i * 3], grey, t);
                    nativeDestArray[i * 3 + 1] = (byte)Mathf.LerpUnclamped(nativeDestArray[i * 3 + 1], grey, t);
                    nativeDestArray[i * 3 + 2] = (byte)Mathf.LerpUnclamped(nativeDestArray[i * 3 + 2], grey, t);
                }

                BitArray targetBitArray = new BitArray(targetData);
                int targetBitIndex = 0;
                byteIndex = 0;
                bool coupleNextByte = false;
                for (int i = 0; i < nativeMaskData.Length; i++)
                {
                    if (targetBitIndex + 24 >= targetBitArray.Length)
                    {
                        break;
                    }
                    if (!UsesCompression(nativeMaskData[i]) && !coupleNextByte)
                    {
                        byte buffer = 0;
                        int bufferBitOffset = 0;
                        for (int k = 0; k < 12; k++)
                        {
                            if (k % 3 == 0)
                            {
                                targetBitIndex += 2;
                            }
                            int a = System.Convert.ToInt32(targetBitArray.Get(targetBitIndex++));
                            int b = System.Convert.ToInt32(targetBitArray.Get(targetBitIndex++));
                            buffer += (byte)(a << bufferBitOffset++);
                            buffer += (byte)(b << bufferBitOffset++);
                            if (k % 4 == 3)
                            {
                                nativeDestArray[byteIndex++] = buffer;
                                bufferBitOffset = 0;
                                buffer = 0;
                            }
                        }
                    }
                    else
                    {
                        for (int j = 0; j < 3; j++)
                        {
                            if (!coupleNextByte)
                            {
                                targetBitIndex += 2;
                            }
                            nativeDestArray[byteIndex] = (byte)(ZeroLast3Bits(nativeDestArray[byteIndex++]) + Extract3Bits(targetBitArray, targetBitIndex));
                            targetBitIndex += 3;
                            coupleNextByte = !coupleNextByte;
                        }
                    }
                }
            }
        }
    }
}
