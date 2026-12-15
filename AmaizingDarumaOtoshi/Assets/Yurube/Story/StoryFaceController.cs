using System.Collections.Generic;
using UnityEngine;

namespace Yurube.Story
{
    // 会話シーンでキャラクターの表情（normal / serious / surprise / angry 等）をランタイム切替する部品。
    //  ・本編の頭モデルはテクスチャ描画（URP Lit の _BaseMap / _MainTex）のため、MaterialPropertyBlock で安全に差し替える
    //  ・Resources/Story/{characterId}_{expression}_BaseColor の実テクスチャを最優先で使用する
    //    （例：akadaru + serious → Resources/Story/akadaru_serious_BaseColor.png）
    //  ・専用アセットが未用意の表情は、元テクスチャ（または serious テクスチャ）から暫定表情テクスチャを安全に生成し、
    //    未登録IDや取得不可時はエラーを出さず normal にフォールバックする
    [DisallowMultipleComponent]
    public class StoryFaceController : MonoBehaviour
    {
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        static readonly Dictionary<string, Texture2D> s_generatedCache = new Dictionary<string, Texture2D>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            foreach (var kv in s_generatedCache)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            s_generatedCache.Clear();
        }

        string m_characterId;
        MeshRenderer m_headRenderer;
        Texture m_defaultTexture;
        MaterialPropertyBlock m_mpb;
        string m_currentExpression = "normal";

        public string CurrentExpression => m_currentExpression;

        public void Initialize(string characterId, MeshRenderer headRenderer)
        {
            m_characterId = string.IsNullOrEmpty(characterId) ? "" : characterId.Trim().ToLowerInvariant();
            m_headRenderer = headRenderer;
            m_mpb = new MaterialPropertyBlock();
            m_currentExpression = "normal";

            if (m_headRenderer != null && m_headRenderer.sharedMaterial != null)
            {
                var mat = m_headRenderer.sharedMaterial;
                if (mat.HasProperty(BaseMapId)) m_defaultTexture = mat.GetTexture(BaseMapId);
                if (m_defaultTexture == null && mat.HasProperty(MainTexId)) m_defaultTexture = mat.GetTexture(MainTexId);
            }
            ApplyNormal();
        }

        // 空文字の場合は直前の表情を維持する。未登録ID時は安全に normal へフォールバックする
        public void SetExpression(string expressionId)
        {
            if (string.IsNullOrWhiteSpace(expressionId) || m_headRenderer == null) return;
            string key = expressionId.Trim().ToLowerInvariant();
            if (key == "default" || key == "smile" || key == "normal")
            {
                ApplyNormal();
                return;
            }

            if (key == m_currentExpression) return;

            Texture2D tex = ResolveExpressionTexture(key);
            if (tex == null)
            {
                ApplyNormal();
                return;
            }

            ApplyTexture(tex, key);
        }

        public void ResetToNormal()
        {
            ApplyNormal();
        }

        void ApplyNormal()
        {
            m_currentExpression = "normal";
            if (m_headRenderer == null) return;
            if (m_mpb == null) m_mpb = new MaterialPropertyBlock();
            m_headRenderer.GetPropertyBlock(m_mpb, 0);
            m_mpb.Clear();
            m_mpb.SetColor(BaseColorId, Color.white);
            if (m_defaultTexture != null)
            {
                m_mpb.SetTexture(BaseMapId, m_defaultTexture);
                m_mpb.SetTexture(MainTexId, m_defaultTexture);
            }
            m_headRenderer.SetPropertyBlock(m_mpb, 0);
        }

        void ApplyTexture(Texture2D tex, string expressionKey)
        {
            m_currentExpression = expressionKey;
            if (m_headRenderer == null) return;
            if (m_mpb == null) m_mpb = new MaterialPropertyBlock();
            m_headRenderer.GetPropertyBlock(m_mpb, 0);
            m_mpb.SetColor(BaseColorId, Color.white);
            m_mpb.SetTexture(BaseMapId, tex);
            m_mpb.SetTexture(MainTexId, tex);
            m_headRenderer.SetPropertyBlock(m_mpb, 0);
        }

        Texture2D ResolveExpressionTexture(string key)
        {
            if (string.IsNullOrEmpty(m_characterId)) return null;

            // 1. 本番リソースを最優先で検索（Resources/Story/{characterId}_{expression}_BaseColor）
            var direct = Resources.Load<Texture2D>($"Story/{m_characterId}_{key}_BaseColor");
            if (direct != null) return direct;

            // 2. angry は専用素材が無ければ serious 素材を兼用（将来専用PNGを置けば自動でそちらが優先される）
            if (key == "angry")
            {
                var seriousAsset = Resources.Load<Texture2D>($"Story/{m_characterId}_serious_BaseColor");
                if (seriousAsset != null) return seriousAsset;
            }

            // 3. surprise は serious または元テクスチャから暫定差分を1回だけ生成してキャッシュ（差し替え容易）
            if (key == "surprise")
            {
                string cacheKey = m_characterId + "_surprise";
                if (s_generatedCache.TryGetValue(cacheKey, out var cached) && cached != null)
                    return cached;

                Texture srcTex = Resources.Load<Texture2D>($"Story/{m_characterId}_serious_BaseColor") ?? m_defaultTexture;
                if (srcTex != null)
                {
                    var generated = CreateProceduralSurpriseTexture(srcTex, m_characterId);
                    if (generated != null)
                    {
                        s_generatedCache[cacheKey] = generated;
                        return generated;
                    }
                }
            }

            // 4. 未登録IDや未対応キャラはエラーにせず null を返し normal へフォールバック
            return null;
        }

        // Read/Write が無効な元テクスチャでも安全に複製して、驚き口（小さな楕円口）を描き込んだ暫定テクスチャを作る
        static Texture2D CreateProceduralSurpriseTexture(Texture source, string characterId)
        {
            if (source == null || source.width < 16 || source.height < 16) return null;

            int w = Mathf.Min(source.width, 512);
            int h = Mathf.Min(source.height, 512);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
                {
                    name = $"StoryFace_{characterId}_surprise_Runtime",
                    wrapMode = source.wrapMode,
                    filterMode = source.filterMode,
                };
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);

                // あつだるの UV（akadaru_serious_BaseColor 基準）では正面顔の中央下付近に口がある。
                // 既存の口ライン上をわずかに丸く開いた驚き口に描き換える（他キャラは元テクスチャの明るめトーンで識別）
                if (characterId == "akadaru")
                {
                    var pixels = copy.GetPixels32();
                    // 顔中央下部付近の暗い口線ピクセルを探索し、その中心を丸く開いた驚き口にする
                    int minX = Mathf.RoundToInt(w * 0.36f);
                    int maxX = Mathf.RoundToInt(w * 0.64f);
                    int minY = Mathf.RoundToInt(h * 0.24f);
                    int maxY = Mathf.RoundToInt(h * 0.44f);
                    long sumX = 0, sumY = 0;
                    int darkCount = 0;
                    for (int y = minY; y < maxY; y++)
                    {
                        int row = y * w;
                        for (int x = minX; x < maxX; x++)
                        {
                            Color32 c = pixels[row + x];
                            int lum = (c.r * 30 + c.g * 59 + c.b * 11) / 100;
                            if (lum < 75)
                            {
                                sumX += x;
                                sumY += y;
                                darkCount++;
                            }
                        }
                    }

                    int cx = darkCount > 12 ? (int)(sumX / darkCount) : Mathf.RoundToInt(w * 0.50f);
                    int cy = darkCount > 12 ? (int)(sumY / darkCount) : Mathf.RoundToInt(h * 0.35f);
                    float rx = Mathf.Max(6f, w * 0.028f);
                    float ry = Mathf.Max(8f, h * 0.036f);
                    var darkMouth = new Color32(42, 20, 20, 255);
                    var innerMouth = new Color32(138, 52, 48, 255);

                    int padX = Mathf.CeilToInt(rx) + 2;
                    int padY = Mathf.CeilToInt(ry) + 2;
                    for (int y = Mathf.Max(0, cy - padY); y <= Mathf.Min(h - 1, cy + padY); y++)
                    {
                        float dy = (y - cy) / ry;
                        int row = y * w;
                        for (int x = Mathf.Max(0, cx - padX); x <= Mathf.Min(w - 1, cx + padX); x++)
                        {
                            float dx = (x - cx) / rx;
                            float d2 = dx * dx + dy * dy;
                            if (d2 <= 0.62f) pixels[row + x] = innerMouth;
                            else if (d2 <= 1.0f) pixels[row + x] = darkMouth;
                        }
                    }
                    copy.SetPixels32(pixels);
                }

                copy.Apply(false, true);
                return copy;
            }
            catch
            {
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
