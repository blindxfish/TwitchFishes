using System;
using UnityEngine;

/// <summary>
/// Draws the celebration sprites in code. Every shape is solid so it survives the OBS chroma key:
/// see-through effects over the key colour would be tinted by it on stream.
/// </summary>
internal static class EffectArt
{
    public static Sprite Square(Vector2 pivot) => ToSprite(Draw(4, (x, y) => Color.white), pivot);

    public static Sprite Circle()
    {
        const int size = 64;
        float radius = size / 2f - 1f;
        return ToSprite(Draw(size, (x, y) => White(radius - Distance(x, y, size) + 0.5f)), Center);
    }

    public static Sprite Ring()
    {
        const int size = 64;
        float outer = size / 2f - 1f;
        float inner = outer - 5f;
        return ToSprite(Draw(size, (x, y) =>
        {
            float distance = Distance(x, y, size);
            float edge = Mathf.Min(outer - distance + 0.5f, distance - inner + 0.5f);
            // A small highlight makes the ring read as a bubble.
            float shine = 1f - Vector2.Distance(new Vector2(x, y), new Vector2(size * 0.34f, size * 0.66f)) / (size * 0.09f);
            return White(Mathf.Max(edge, shine));
        }), Center);
    }

    public static Sprite Star()
    {
        const int size = 64;
        return ToSprite(Draw(size, (x, y) =>
        {
            float nx = Mathf.Abs((x + 0.5f) / size * 2f - 1f);
            float ny = Mathf.Abs((y + 0.5f) / size * 2f - 1f);
            return White((1f - (Mathf.Sqrt(nx) + Mathf.Sqrt(ny))) * 6f);
        }), Center);
    }

    /// <summary>Frames of a mirrored disco ball turning by two tiles, so the loop is seamless.</summary>
    public static Sprite[] DiscoBall(int frames)
    {
        const int size = 128;
        const int columns = 20;
        const int rows = 12;
        float radius = size / 2f - 1f;
        var sprites = new Sprite[frames];
        for (int frame = 0; frame < frames; frame++)
        {
            float turn = frame / (float)frames * 2f;
            sprites[frame] = ToSprite(Draw(size, (x, y) =>
            {
                float dx = (x + 0.5f - size / 2f) / radius;
                float dy = (y + 0.5f - size / 2f) / radius;
                float squared = dx * dx + dy * dy;
                float alpha = Mathf.Clamp01((1f - Mathf.Sqrt(squared)) * radius + 0.5f);
                if (alpha <= 0f)
                    return Color.clear;

                float dz = Mathf.Sqrt(Mathf.Max(0f, 1f - squared));
                float u = (Mathf.Atan2(dx, dz) / (2f * Mathf.PI) + 0.5f) * columns + turn;
                float v = (Mathf.Asin(Mathf.Clamp(dy, -1f, 1f)) / Mathf.PI + 0.5f) * rows;
                int column = Mathf.FloorToInt(u);
                int row = Mathf.FloorToInt(v);
                bool grout = u - column < 0.1f || v - row < 0.1f;
                float tone = ((column + row) & 1) == 0 ? 0.8f : 0.6f;
                tone += row % 3 * 0.05f;
                float light = 0.35f + 0.65f * (0.6f * dz + 0.4f * Mathf.Clamp01(0.5f - dx * 0.5f + dy * 0.5f));
                float glint = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(dx, dy), new Vector2(-0.35f, 0.4f)) / 0.35f);
                float shade = Mathf.Clamp01((grout ? 0.22f : tone * light) + glint * glint * 0.6f);
                return new Color(shade, shade, Mathf.Clamp01(shade * 1.05f), alpha);
            }), Center);
        }
        return sprites;
    }

    private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

    private static Color White(float alpha) => new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));

    private static float Distance(int x, int y, int size) =>
        Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f));

    private static Texture2D Draw(int size, Func<int, int, Color> pixel)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Celebration effect",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = pixel(x, y);
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    // One world unit across, so callers size effects by scale.
    private static Sprite ToSprite(Texture2D texture, Vector2 pivot) =>
        Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), pivot, texture.width, 0, SpriteMeshType.FullRect);
}
