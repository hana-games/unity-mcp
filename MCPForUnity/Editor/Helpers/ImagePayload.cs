using System;
using UnityEngine;

namespace MCPForUnity.Editor.Helpers
{
    /// <summary>Turns a texture the GPU holds into the small PNG an agent looks at.</summary>
    internal static class ImagePayload
    {
        internal static string Png(Texture source, int maxSide)
        {
            float scale = Mathf.Min(1f, maxSide / (float)Mathf.Max(source.width, source.height));
            int width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale)), height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
            var small = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var active = RenderTexture.active;
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                Graphics.Blit(source, small);
                RenderTexture.active = small;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                return Convert.ToBase64String(pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(small);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
