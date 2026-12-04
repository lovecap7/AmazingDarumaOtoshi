using UnityEngine;

namespace Yurube.Story
{
    // だるま新聞の「紙の質感」を手続き生成する（黄ばみ・繊維ノイズ・折り目・縁の焼け・インクにじみ）。
    // 後から本物のスキャン紙面画像へ差し替えたい場合は RegisterPaperOverride / RegisterPaperTextureOverride を使う。
    public static class StoryNewspaperPaper
    {
        static Sprite s_proceduralPaper;
        static Texture2D s_proceduralTex;
        static Sprite s_overridePaper;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            s_overridePaper = null;
            if (s_proceduralPaper != null) { Object.Destroy(s_proceduralPaper); s_proceduralPaper = null; }
            if (s_proceduralTex != null) { Object.Destroy(s_proceduralTex); s_proceduralTex = null; }
        }

        public static void RegisterPaperOverride(Sprite sprite)
        {
            s_overridePaper = sprite;
        }

        public static void RegisterPaperTextureOverride(Texture2D texture)
        {
            if (texture == null) { s_overridePaper = null; return; }
            s_overridePaper = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        }

        public static Sprite Resolve()
        {
            if (s_overridePaper != null) return s_overridePaper;
            if (s_proceduralPaper != null) return s_proceduralPaper;

            const int w = 640;
            const int h = 420;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "DarumaNewsprintPaper",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };

            var px = new Color[w * h];
            var baseCream = new Color(0.945f, 0.902f, 0.796f, 1f);
            var agedAmber = new Color(0.845f, 0.772f, 0.625f, 1f);
            var creaseDark = new Color(0.68f, 0.61f, 0.48f, 1f);
            var creaseLight = new Color(0.985f, 0.960f, 0.895f, 1f);
            var burnEdge = new Color(0.66f, 0.56f, 0.41f, 1f);
            var inkBleed = new Color(0.24f, 0.21f, 0.18f, 1f);

            var rng = new System.Random(19260401);
            // ベース：黄ばみムラ＋繊細な画素グレイン
            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w;

                    // 紙全体のゆるやかな黄ばみムラ
                    float blotch =
                        Mathf.Sin(nx * 5.2f + 0.4f) * Mathf.Cos(ny * 4.4f - 0.3f) * 0.5f +
                        Mathf.Sin((nx + ny) * 11.3f) * 0.25f + 0.5f;
                    Color c = Color.Lerp(baseCream, agedAmber, Mathf.Clamp01(blotch * 0.38f));

                    // 微細な紙のざらつき
                    float grain = ((float)rng.NextDouble() - 0.5f) * 0.045f;
                    c.r = Mathf.Clamp01(c.r + grain);
                    c.g = Mathf.Clamp01(c.g + grain * 0.95f);
                    c.b = Mathf.Clamp01(c.b + grain * 0.85f);

                    // 紙の四辺の焼け・経年変色
                    float edgeX = Mathf.Max(0f, Mathf.Abs(nx - 0.5f) * 2f - 0.76f) / 0.24f;
                    float edgeY = Mathf.Max(0f, Mathf.Abs(ny - 0.5f) * 2f - 0.76f) / 0.24f;
                    float edge = Mathf.Clamp01(Mathf.Max(edgeX, edgeY));
                    float corner = Mathf.Clamp01(edgeX * edgeY * 1.4f);
                    c = Color.Lerp(c, burnEdge, edge * edge * 0.32f + corner * 0.20f);

                    // 紙面中央の縦・横の折り目（光と影の薄い線）
                    float dHoriz = Mathf.Abs(ny - 0.51f);
                    if (dHoriz < 0.014f)
                    {
                        float f = 1f - dHoriz / 0.014f;
                        c = ny > 0.51f ? Color.Lerp(c, creaseLight, f * 0.26f) : Color.Lerp(c, creaseDark, f * 0.24f);
                    }
                    float dVert = Mathf.Abs(nx - 0.50f);
                    if (dVert < 0.008f)
                    {
                        float f = 1f - dVert / 0.008f;
                        c = nx > 0.50f ? Color.Lerp(c, creaseLight, f * 0.16f) : Color.Lerp(c, creaseDark, f * 0.18f);
                    }

                    px[y * w + x] = c;
                }
            }

            // 繊維ノイズ（細かいセルロース繊維をランダムな向きで薄く走らせる）
            for (int i = 0; i < 1800; i++)
            {
                float sx = rng.Next(w);
                float sy = rng.Next(h);
                float ang = (float)(rng.NextDouble() * Mathf.PI);
                float dx = Mathf.Cos(ang);
                float dy = Mathf.Sin(ang);
                int len = rng.Next(4, 13);
                Color fCol = rng.Next(2) == 0
                    ? new Color(0.70f, 0.63f, 0.49f, 1f)
                    : new Color(0.98f, 0.95f, 0.87f, 1f);
                float wgt = 0.07f + (float)rng.NextDouble() * 0.08f;

                for (int step = 0; step < len; step++)
                {
                    int pxX = Mathf.RoundToInt(sx + dx * step);
                    int pxY = Mathf.RoundToInt(sy + dy * step);
                    if (pxX < 0 || pxX >= w || pxY < 0 || pxY >= h) break;
                    int idx = pxY * w + pxX;
                    px[idx] = Color.Lerp(px[idx], fCol, wgt);
                }
            }

            // インクの細かな飛び・にじみ点
            for (int i = 0; i < 240; i++)
            {
                int ix = rng.Next(8, w - 8);
                int iy = rng.Next(8, h - 8);
                float alpha = 0.06f + (float)rng.NextDouble() * 0.14f;
                int rad = rng.Next(0, 2);
                for (int oy = -rad; oy <= rad; oy++)
                    for (int ox = -rad; ox <= rad; ox++)
                    {
                        if (ox * ox + oy * oy > rad * rad + 1) continue;
                        int idx = (iy + oy) * w + (ix + ox);
                        px[idx] = Color.Lerp(px[idx], inkBleed, alpha * (ox == 0 && oy == 0 ? 1f : 0.45f));
                    }
            }

            // 外周に 2px の完全透明パディング＋2px の滑らかなアンチエイリアス縁を入れて回転時のジャギーを防ぐ
            for (int y = 0; y < h; y++)
            {
                int dy = Mathf.Min(y, h - 1 - y);
                float ay = dy < 2 ? 0f : Mathf.Clamp01((dy - 1.5f) / 2.2f);
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Min(x, w - 1 - x);
                    float ax = dx < 2 ? 0f : Mathf.Clamp01((dx - 1.5f) / 2.2f);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.Min(ax, ay));
                    int idx = y * w + x;
                    Color c = px[idx];
                    c.a = a;
                    px[idx] = c;
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            s_proceduralTex = tex;
            s_proceduralPaper = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
            return s_proceduralPaper;
        }
    }
}
