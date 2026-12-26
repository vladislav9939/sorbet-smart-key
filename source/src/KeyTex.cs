using System;
using System.Collections.Generic;
using UnityEngine;

namespace MwcSorbetKey
{
    /// <summary>Пиксельный холст для процедурных текстур (координаты: 0,0 — левый верхний угол).</summary>
    public class PixelCanvas
    {
        public int W, H;
        public Color32[] P;

        public PixelCanvas(int w, int h)
        {
            W = w; H = h;
            P = new Color32[w * h];
        }

        public void Blend(int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            if (c.a == 0) return;
            int i = y * W + x;
            if (c.a == 255) { P[i] = c; return; }
            Color32 d = P[i];
            float sa = c.a / 255f;
            float da = d.a / 255f;
            float oa = sa + da * (1f - sa);
            if (oa <= 0.0001f) { P[i] = new Color32(0, 0, 0, 0); return; }
            float r = (c.r * sa + d.r * da * (1f - sa)) / oa;
            float g = (c.g * sa + d.g * da * (1f - sa)) / oa;
            float b = (c.b * sa + d.b * da * (1f - sa)) / oa;
            P[i] = new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), (byte)Mathf.Clamp(oa * 255f, 0, 255));
        }

        public void FillRect(int x0, int y0, int w, int h, Color32 c)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++) Blend(x, y, c);
        }

        public void Line(int x0, int y0, int x1, int y1, Color32 c, int thick)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            int guard = 0;
            while (guard++ < 4000)
            {
                FillRect(x0 - thick / 2, y0 - thick / 2, Mathf.Max(1, thick), Mathf.Max(1, thick), c);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        public void DrawText(string s, int x, int y, int scale, Color32 c)
        {
            int cx = x;
            for (int i = 0; i < s.Length; i++)
            {
                byte[] g = KeyTex.Glyph(s[i]);
                if (g != null)
                {
                    for (int row = 0; row < 7; row++)
                    {
                        int bits = g[row];
                        for (int col = 0; col < 5; col++)
                            if ((bits & (1 << (4 - col))) != 0)
                                FillRect(cx + col * scale, y + row * scale, scale, scale, c);
                    }
                }
                cx += 6 * scale;
            }
        }

        public int TextWidth(string s, int scale)
        {
            if (s.Length == 0) return 0;
            return s.Length * 6 * scale - scale;
        }

        public void CenterText(string s, int cy, int scale, Color32 c)
        {
            int w = TextWidth(s, scale);
            DrawText(s, (W - w) / 2, cy, scale, c);
        }

        public Texture2D ToTexture(string name, bool bilinear)
        {
            Texture2D t = new Texture2D(W, H, TextureFormat.RGBA32, false);
            Color32[] arr = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int src = y * W;
                int dst = (H - 1 - y) * W;
                for (int x = 0; x < W; x++) arr[dst + x] = P[src + x];
            }
            t.name = name;
            t.SetPixels32(arr);
            t.Apply(false);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = bilinear ? FilterMode.Bilinear : FilterMode.Point;
            return t;
        }
    }

    /// <summary>Процедурные текстуры и шрифт 5x7 для ключа и HUD.</summary>
    public static class KeyTex
    {
        static Dictionary<char, byte[]> _glyphs;

        static void Add(char c, params byte[] rows) { _glyphs[c] = rows; }

        public static byte[] Glyph(char c)
        {
            if (_glyphs == null) BuildFont();
            c = char.ToUpperInvariant(c);
            byte[] g;
            _glyphs.TryGetValue(c, out g);
            return g;
        }

        static void BuildFont()
        {
            _glyphs = new Dictionary<char, byte[]>();
            Add('0', 14, 17, 19, 21, 25, 17, 14);
            Add('1', 4, 12, 4, 4, 4, 4, 14);
            Add('2', 14, 17, 1, 2, 4, 8, 31);
            Add('3', 31, 2, 4, 2, 1, 17, 14);
            Add('4', 2, 6, 10, 18, 31, 2, 2);
            Add('5', 31, 16, 30, 1, 1, 17, 14);
            Add('6', 6, 8, 16, 30, 17, 17, 14);
            Add('7', 31, 1, 2, 4, 8, 8, 8);
            Add('8', 14, 17, 17, 14, 17, 17, 14);
            Add('9', 14, 17, 17, 15, 1, 2, 12);
            Add('A', 14, 17, 17, 31, 17, 17, 17);
            Add('B', 30, 17, 17, 30, 17, 17, 30);
            Add('C', 14, 17, 16, 16, 16, 17, 14);
            Add('D', 30, 17, 17, 17, 17, 17, 30);
            Add('E', 31, 16, 16, 30, 16, 16, 31);
            Add('F', 31, 16, 16, 30, 16, 16, 16);
            Add('G', 14, 17, 16, 23, 17, 17, 15);
            Add('H', 17, 17, 17, 31, 17, 17, 17);
            Add('I', 14, 4, 4, 4, 4, 4, 14);
            Add('J', 7, 2, 2, 2, 2, 18, 12);
            Add('K', 17, 18, 20, 24, 20, 18, 17);
            Add('L', 16, 16, 16, 16, 16, 16, 31);
            Add('M', 17, 27, 21, 21, 17, 17, 17);
            Add('N', 17, 25, 21, 19, 17, 17, 17);
            Add('O', 14, 17, 17, 17, 17, 17, 14);
            Add('P', 30, 17, 17, 30, 16, 16, 16);
            Add('Q', 14, 17, 17, 17, 21, 18, 13);
            Add('R', 30, 17, 17, 30, 20, 18, 17);
            Add('S', 15, 16, 16, 14, 1, 1, 30);
            Add('T', 31, 4, 4, 4, 4, 4, 4);
            Add('U', 17, 17, 17, 17, 17, 17, 14);
            Add('V', 17, 17, 17, 17, 17, 10, 4);
            Add('W', 17, 17, 17, 21, 21, 27, 17);
            Add('X', 17, 17, 10, 4, 10, 17, 17);
            Add('Y', 17, 17, 10, 4, 4, 4, 4);
            Add('Z', 31, 1, 2, 4, 8, 16, 31);
            Add('-', 0, 0, 0, 31, 0, 0, 0);
            Add('/', 1, 1, 2, 4, 8, 16, 16);
            Add('!', 4, 4, 4, 4, 4, 0, 4);
            Add('.', 0, 0, 0, 0, 0, 12, 12);
            Add(':', 0, 12, 12, 0, 12, 12, 0);
            Add('°', 14, 10, 14, 0, 0, 0, 0);
            Add(' ', 0, 0, 0, 0, 0, 0, 0);
        }

        /* ------------------------------ карбон ------------------------------ */

        public static Texture2D Carbon(int size)
        {
            PixelCanvas c = new PixelCanvas(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cx = x / 4, cy = y / 4;
                    bool horiz = ((cx + cy) & 1) == 0;
                    float fx = (x % 8) / 7f;
                    float fy = (y % 8) / 7f;
                    float k = horiz ? (0.35f + 0.65f * Mathf.Sin(fx * Mathf.PI)) * (0.55f + 0.45f * fy)
                                    : (0.35f + 0.65f * Mathf.Sin(fy * Mathf.PI)) * (0.55f + 0.45f * fx);
                    int v = Mathf.RoundToInt(18f + 34f * k);
                    c.P[y * size + x] = new Color32((byte)(v * 0.94f), (byte)(v * 0.97f), (byte)(v * 1.08f), 255);
                }
            }
            Texture2D t = c.ToTexture("sk_carbon", true);
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Bilinear;
            return t;
        }

        /* ------------------------------ логотип SORBET ------------------------------ */

        public static Texture2D Logo()
        {
            int W = 160, H = 96;
            PixelCanvas c = new PixelCanvas(W, H);

            // два скрещённых флага (в стиле Corvette)
            DrawFlag(c, -1, true);
            DrawFlag(c, 1, false);

            // надпись SORBET с тенью
            Color32 shadow = new Color32(0, 0, 0, 190);
            Color32 white = new Color32(244, 247, 252, 255);
            const int scale = 3;
            int tw = c.TextWidth("SORBET", scale);
            int tx = (W - tw) / 2;
            int ty = 62;
            c.DrawText("SORBET", tx + 1, ty + 1, scale, shadow);
            c.DrawText("SORBET", tx, ty, scale, white);

            // красная линия-акцент
            c.FillRect(44, 88, 72, 2, new Color32(215, 38, 44, 255));
            c.FillRect(44, 88, 20, 2, new Color32(255, 255, 255, 210));

            Texture2D t = c.ToTexture("sk_logo", true);
            return t;
        }

        static void DrawFlag(PixelCanvas c, int dir, bool first)
        {
            // полотнище: параллелограмм, прикреплённый к верхней части древка
            float cx = 80f, cy = 5f;
            float[] px = new float[4];
            float[] py = new float[4];
            // верхнее крепление у вершины древка
            float topX = cx + dir * 22f, topY = cy + 3f;
            // вектор "наружу" (вдоль полотнища) и "вниз по древку"
            float ux = dir * 41f, uy = 5f;
            float vx = -dir * 8.5f, vy = 24f;
            px[0] = topX; py[0] = topY;
            px[1] = topX + ux; py[1] = topY + uy;
            px[2] = topX + ux + vx; py[2] = topY + uy + vy;
            px[3] = topX + vx; py[3] = topY + vy;

            // определяем охватывающий прямоугольник
            int minX = (int)Mathf.Floor(Mathf.Min(px[0], Mathf.Min(px[1], Mathf.Min(px[2], px[3])))) - 1;
            int maxX = (int)Mathf.Ceil(Mathf.Max(px[0], Mathf.Max(px[1], Mathf.Max(px[2], px[3])))) + 1;
            int minY = (int)Mathf.Floor(Mathf.Min(py[0], Mathf.Min(py[1], Mathf.Min(py[2], py[3])))) - 1;
            int maxY = (int)Mathf.Ceil(Mathf.Max(py[0], Mathf.Max(py[1], Mathf.Max(py[2], py[3])))) + 1;

            Color32 silver = new Color32(228, 233, 242, 255);
            Color32 silver2 = new Color32(182, 190, 204, 255);
            Color32 red = new Color32(205, 36, 42, 255);
            Color32 red2 = new Color32(160, 26, 32, 255);
            Color32 outline = new Color32(12, 14, 18, 230);

            // растеризация параллелограмма с шахматной заливкой
            float det = ux * vy - uy * vx;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x + 0.5f - topX, dy = y + 0.5f - topY;
                    float u = (dx * vy - dy * vx) / det;
                    float v = (ux * dy - uy * dx) / det;
                    if (u < 0f || u > 1f || v < 0f || v > 1f) continue;
                    bool border = u < 0.05f || u > 0.95f || v < 0.06f || v > 0.94f;
                    int col = Mathf.Min(3, (int)(u * 4f));
                    int row = Mathf.Min(2, (int)(v * 3f));
                    bool even = ((col + row) & 1) == 0;
                    if (first) c.Blend(x, y, even ? silver : red);
                    else c.Blend(x, y, even ? red : silver);
                    if (border) c.Blend(x, y, new Color32(10, 12, 16, 90));
                    // лёгкая тень по нижнему краю
                    if (v > 0.82f) c.Blend(x, y, new Color32(0, 0, 0, 40));
                    // блик сверху
                    if (v < 0.2f && u > 0.08f && u < 0.92f) c.Blend(x, y, new Color32(255, 255, 255, 36));
                }
            }

            // древко (рисуем поверх полотнища)
            float baseX = cx + dir * 5f, baseY = 55f;
            c.Line((int)topX, (int)topY, (int)baseX, (int)baseY, outline, 5);
            c.Line((int)topX, (int)topY, (int)baseX, (int)baseY, silver2, 3);
            c.Line((int)topX, (int)topY, (int)(baseX - dir * 1), (int)(baseY - 3), silver, 1);
            // наконечник
            c.FillRect((int)topX - 2, (int)topY - 3, 5, 4, silver);
        }

        /* ------------------------------ надписи на кнопках ------------------------------ */

        public static Texture2D ButtonLabel(string text, Color32 color)
        {
            // вытянутая плашка под широкие кнопки квадратного брелока (соотношение 6:1)
            int W = 192, H = 32;
            PixelCanvas c = new PixelCanvas(W, H);
            int scale = 4;
            int tw = c.TextWidth(text, scale);
            if (tw > W - 8) { scale = 3; tw = c.TextWidth(text, scale); }
            int tx = (W - tw) / 2;
            int ty = (H - 7 * scale) / 2;
            c.DrawText(text, tx + 1, ty + 1, scale, new Color32(0, 0, 0, 170));
            c.DrawText(text, tx, ty, scale, color);
            return c.ToTexture("sk_lbl_" + text, true);
        }

        /* ------------------------------ свечение и HUD ------------------------------ */

        public static Texture2D RadialGlow(int size)
        {
            PixelCanvas c = new PixelCanvas(size, size);
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a);
                    a = a * a;
                    c.P[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(a * 255f, 0, 255));
                }
            }
            Texture2D t = c.ToTexture("sk_glow", true);
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        public static Texture2D Circle(int size)
        {
            PixelCanvas c = new PixelCanvas(size, size);
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((1f - r) * half);
                    c.P[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(a * 255f, 0, 255));
                }
            }
            Texture2D t = c.ToTexture("sk_circle", true);
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }

        /// <summary>Тёмная полупрозрачная панель со скруглёнными углами (9-slice 32x32, радиус 8).</summary>
        public static Texture2D Panel(int size, int radius, Color32 fill, Color32 border)
        {
            PixelCanvas c = new PixelCanvas(size, size);
            float half = size * 0.5f;
            float rr = radius;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f - half;
                    float py = y + 0.5f - half;
                    float qx = Mathf.Abs(px) - (half - rr);
                    float qy = Mathf.Abs(py) - (half - rr);
                    float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                    float inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
                    float d = outside + inside - rr; // <0 внутри
                    float aFill = Mathf.Clamp01(0.5f - d);
                    Color32 col = fill;
                    // тонкая светлая рамка по краю
                    float edge = Mathf.Abs(d + 0.8f);
                    float aBorder = Mathf.Clamp01(1f - edge) * 0.9f;
                    float fa = (fill.a / 255f) * aFill;
                    float ba = (border.a / 255f) * aBorder * aFill;
                    float oa = ba + fa * (1f - ba);
                    if (oa > 0.001f)
                    {
                        float r = (border.r * ba + fill.r * fa * (1f - ba)) / oa;
                        float g = (border.g * ba + fill.g * fa * (1f - ba)) / oa;
                        float b = (border.b * ba + fill.b * fa * (1f - ba)) / oa;
                        c.P[y * size + x] = new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), (byte)Mathf.Clamp(oa * 255f, 0, 255));
                    }
                }
            }
            Texture2D t = c.ToTexture("sk_panel", true);
            t.wrapMode = TextureWrapMode.Clamp;
            return t;
        }
    }
}
