using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MusicPlayer.Editor
{
    public struct GeneratedTextureStats
    {
        public long totalDiskBytes;
        public long totalVramBytes;
        public int lyricsWidth;
        public int coverWidth;
        public int sliceCount;
        public string formatSummary;
    }

    public struct BakedTrackAtlases
    {
        public Texture2DArray coverArray;
        public Texture2DArray titleArray;
        public Texture2DArray lyricsArray;
        public List<List<LrcLine>> parsedLyricsPerTrack;
        public List<Color> resolvedAccentColors;
    }

    public static class AtlasTextureBaker
    {
        private const int OffscreenLayer = 31;

        public static BakedTrackAtlases BakeAll(
            List<MusicTrackEntry> tracks,
            MusicPlayerSettings settings,
            string outputFolder)
        {
            string texDir = outputFolder.TrimEnd('/') + "/Textures";
            EnsureDirectory(texDir);

            int count = Mathf.Max(1, tracks != null ? tracks.Count : 0);
            int coverSize = Mathf.Clamp(Mathf.ClosestPowerOfTwo(settings.coverResolution), 128, 1024);
            int titleW = 2048;
            int titleH = 512;
            int lyricsSize = settings.lyricsAtlasSize >= 1536 ? 2048 : 1024;

            var coverArray = new Texture2DArray(coverSize, coverSize, count, TextureFormat.BC7, true, false)
            {
                name = "MusicPlayer_CoverArray",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 16
            };
            var titleArray = new Texture2DArray(titleW, titleH, count, TextureFormat.BC4, true, true)
            {
                name = "MusicPlayer_TitleArray",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 16,
                mipMapBias = -0.85f
            };
            var lyricsArray = new Texture2DArray(lyricsSize, lyricsSize, count, TextureFormat.BC4, true, true)
            {
                name = "MusicPlayer_LyricsArray",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 16,
                mipMapBias = -0.85f
            };

            var parsedLyrics = new List<List<LrcLine>>(count);
            var resolvedAccents = new List<Color>(count);

            Font dynamicFont = ResolveFont(settings.preferredFontName);

            using (var renderer = new OffscreenCanvasRenderer(dynamicFont))
            {
                for (int i = 0; i < count; i++)
                {
                    MusicTrackEntry track = (tracks != null && i < tracks.Count) ? tracks[i] : null;
                    string title = track != null && !string.IsNullOrWhiteSpace(track.title)
                        ? track.title
                        : (tracks == null || tracks.Count == 0 ? "请先导入歌曲" : $"Track {i + 1:00}");
                    string artist = track != null && !string.IsNullOrWhiteSpace(track.artist)
                        ? track.artist
                        : (tracks == null || tracks.Count == 0 ? "使用「音乐导入工具」添加音乐" : "Unknown Artist");

                    // 1. Cover slice + automatic vibrant theme color sampling (extract before BC7 compression)
                    Texture2D coverTex = RenderCoverTexture(track?.cover, coverSize, i, mipChain: true);

                    Color accent;
                    if (settings.autoThemeFromCover && (track == null || track.autoAccentColor))
                    {
                        accent = ExtractVibrantAccentColor(coverTex);
                        if (track != null) track.accentColor = accent;
                    }
                    else if (track != null)
                    {
                        accent = track.autoAccentColor ? settings.customThemeColor : track.accentColor;
                    }
                    else
                    {
                        accent = settings.customThemeColor;
                    }
                    resolvedAccents.Add(accent);

                    CompressAndCopySlice(coverTex, coverArray, i, TextureFormat.BC7, TextureCompressionQuality.Normal);
                    Object.DestroyImmediate(coverTex);

                    // 2. Title + Artist slice (monochrome BC4, 4 bpp)
                    Texture2D titleTex = renderer.RenderTitleBanner(title, artist, titleW, titleH);
                    CompressAndCopySlice(titleTex, titleArray, i, TextureFormat.BC4, TextureCompressionQuality.Best);
                    Object.DestroyImmediate(titleTex);

                    // 3. Lyrics slice (monochrome BC4, 4 bpp, selectable 1024 / 2048)
                    var lrcRes = LrcParser.Parse(track != null ? track.GetEffectiveLrcText() : string.Empty, track != null ? track.lyricOffset : 0f);
                    parsedLyrics.Add(lrcRes.lines);

                    Texture2D lyricsTex = renderer.RenderLyricsSheet(lrcRes.lines, lyricsSize);
                    CompressAndCopySlice(lyricsTex, lyricsArray, i, TextureFormat.BC4, TextureCompressionQuality.Best);
                    Object.DestroyImmediate(lyricsTex);
                }
            }

            coverArray.Apply(false, true);
            titleArray.Apply(false, true);
            lyricsArray.Apply(false, true);

            var savedCover = SaveOrReplaceAsset(coverArray, texDir + "/CoverArray.asset");
            var savedTitle = SaveOrReplaceAsset(titleArray, texDir + "/TitleArray.asset");
            var savedLyrics = SaveOrReplaceAsset(lyricsArray, texDir + "/LyricsArray.asset");

            return new BakedTrackAtlases
            {
                coverArray = savedCover,
                titleArray = savedTitle,
                lyricsArray = savedLyrics,
                parsedLyricsPerTrack = parsedLyrics,
                resolvedAccentColors = resolvedAccents
            };
        }

        private static void CompressAndCopySlice(
            Texture2D sourceRgbaWithMips,
            Texture2DArray targetArray,
            int sliceIndex,
            TextureFormat targetFormat,
            TextureCompressionQuality quality)
        {
            EditorUtility.CompressTexture(sourceRgbaWithMips, targetFormat, quality);
            int mipCount = Mathf.Min(sourceRgbaWithMips.mipmapCount, targetArray.mipmapCount);
            for (int m = 0; m < mipCount; m++)
            {
                var mipData = sourceRgbaWithMips.GetPixelData<byte>(m);
                targetArray.SetPixelData(mipData, m, sliceIndex);
            }
        }

        public static GeneratedTextureStats GetGeneratedTextureStats(AvatarMusicPlayer player)
        {
            var stats = new GeneratedTextureStats();
            if (player == null) return stats;

            string folder = string.IsNullOrWhiteSpace(player.generatedAssetFolder)
                ? "Assets/AvatarMusicPlayer/Generated"
                : player.generatedAssetFolder.TrimEnd('/');
            string texDir = folder + "/Textures";

            var cover = player.coverArray != null ? player.coverArray : AssetDatabase.LoadAssetAtPath<Texture2DArray>(texDir + "/CoverArray.asset");
            var title = player.titleArray != null ? player.titleArray : AssetDatabase.LoadAssetAtPath<Texture2DArray>(texDir + "/TitleArray.asset");
            var lyrics = player.lyricsArray != null ? player.lyricsArray : AssetDatabase.LoadAssetAtPath<Texture2DArray>(texDir + "/LyricsArray.asset");

            Texture2DArray[] arrays = { cover, title, lyrics };
            foreach (var arr in arrays)
            {
                if (arr == null) continue;
                stats.totalVramBytes += EstimateTextureArrayVramBytes(arr);
                string assetPath = AssetDatabase.GetAssetPath(arr);
                if (!string.IsNullOrEmpty(assetPath))
                {
                    string full = Path.GetFullPath(assetPath);
                    if (File.Exists(full)) stats.totalDiskBytes += new FileInfo(full).Length;
                }
            }

            if (lyrics != null)
            {
                stats.lyricsWidth = lyrics.width;
                stats.sliceCount = lyrics.depth;
            }
            if (cover != null)
            {
                stats.coverWidth = cover.width;
            }
            stats.formatSummary = (cover != null && lyrics != null)
                ? $"封面 {cover.width}px({cover.format}) · 歌词 {lyrics.width}px({lyrics.format})"
                : "尚未构建贴图";
            return stats;
        }

        private static long EstimateTextureArrayVramBytes(Texture2DArray arr)
        {
            if (arr == null) return 0;
            var so = new SerializedObject(arr);
            var dataSizeProp = so.FindProperty("m_DataSize");
            if (dataSizeProp != null && dataSizeProp.intValue > 0)
            {
                return dataSizeProp.intValue;
            }
            double bpp = arr.format switch
            {
                TextureFormat.BC4 => 0.5,
                TextureFormat.DXT1 => 0.5,
                TextureFormat.BC7 => 1.0,
                TextureFormat.DXT5 => 1.0,
                TextureFormat.Alpha8 => 1.0,
                _ => 4.0
            };
            double mipMul = arr.mipmapCount > 1 ? 1.333333 : 1.0;
            return (long)(arr.width * (double)arr.height * arr.depth * bpp * mipMul);
        }

        /// <summary>
        /// Samples a vibrant, visually balanced theme accent color from ANY Texture2D
        /// (works even when the source texture is not marked Read/Write Enabled).
        /// </summary>
        public static Color SampleThemeColorFromCover(Texture2D source)
        {
            if (source == null)
            {
                return new Color(0.35f, 0.72f, 1.0f, 1.0f);
            }

            Texture2D small = RenderCoverTexture(source, 64, 0);
            try
            {
                return ExtractVibrantAccentColor(small);
            }
            finally
            {
                Object.DestroyImmediate(small);
            }
        }

        private static Font ResolveFont(string preferred)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferred)) candidates.Add(preferred);
            candidates.Add("Microsoft YaHei UI");
            candidates.Add("Microsoft YaHei");
            candidates.Add("PingFang SC");
            candidates.Add("Noto Sans CJK SC");
            candidates.Add("Meiryo UI");
            candidates.Add("Yu Gothic UI");
            candidates.Add("Segoe UI");
            candidates.Add("Arial");

            try
            {
                string[] installed = Font.GetOSInstalledFontNames();
                var installedSet = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
                var validList = new List<string>();
                foreach (string c in candidates)
                {
                    if (installedSet.Contains(c)) validList.Add(c);
                }
                if (validList.Count > 0)
                {
                    return Font.CreateDynamicFontFromOSFont(validList.ToArray(), 72);
                }
            }
            catch
            {
                // Fallback below
            }

            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private static Texture2D RenderCoverTexture(Texture2D source, int size, int seedIndex, bool mipChain = false)
        {
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;

            Texture2D fallback = null;
            Texture2D src = source;
            if (src == null)
            {
                fallback = CreateStylizedFallbackCover(size, seedIndex);
                src = fallback;
            }

            // Center-crop to square if aspect ratio != 1
            float aspect = src.width / (float)Mathf.Max(1, src.height);
            Vector2 scale = Vector2.one;
            Vector2 offset = Vector2.zero;
            if (aspect > 1.001f)
            {
                scale.x = 1f / aspect;
                offset.x = (1f - scale.x) * 0.5f;
            }
            else if (aspect < 0.999f)
            {
                scale.y = aspect;
                offset.y = (1f - scale.y) * 0.5f;
            }

            Graphics.Blit(src, rt, scale, offset);
            RenderTexture.active = rt;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tex.Apply(mipChain, false);

            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            if (fallback != null) Object.DestroyImmediate(fallback);
            return tex;
        }

        public static Texture2D CreateStylizedFallbackCover(int size, int seedIndex)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            var pixels = new Color32[size * size];

            float h1 = Mathf.Repeat(0.56f + seedIndex * 0.17f, 1f);
            float h2 = Mathf.Repeat(h1 + 0.14f, 1f);
            Color c1 = Color.HSVToRGB(h1, 0.72f, 0.88f);
            Color c2 = Color.HSVToRGB(h2, 0.78f, 0.55f);
            Color c3 = Color.HSVToRGB(Mathf.Repeat(h1 + 0.55f, 1f), 0.65f, 0.92f);

            for (int y = 0; y < size; y++)
            {
                float ny = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float nx = x / (float)(size - 1);
                    float diag = Mathf.Clamp01(nx * 0.6f + ny * 0.7f);
                    Color baseCol = Color.Lerp(c2, c1, diag);

                    float dOrb1 = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.28f, 0.72f));
                    float dOrb2 = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.76f, 0.28f));
                    baseCol += c3 * Mathf.Exp(-dOrb1 * dOrb1 * 9f) * 0.45f;
                    baseCol += Color.white * Mathf.Exp(-dOrb2 * dOrb2 * 14f) * 0.25f;

                    float r = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.5f));
                    if (r < 0.34f && r > 0.10f)
                    {
                        float groove = Mathf.Sin(r * 190f) * 0.04f;
                        baseCol = Color.Lerp(baseCol, new Color(0.08f, 0.09f, 0.13f), 0.42f) + new Color(groove, groove, groove, 0f);
                    }
                    else if (r <= 0.10f && r > 0.032f)
                    {
                        baseCol = Color.Lerp(baseCol, c3, 0.65f);
                    }

                    baseCol.a = 1f;
                    pixels[y * size + x] = baseCol;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// 24-bucket weighted hue histogram dominant-vibrant color extractor.
        /// Produces a rich, representative accent color without getting fooled by single noisy pixels.
        /// </summary>
        private static Color ExtractVibrantAccentColor(Texture2D tex)
        {
            const int Buckets = 24;
            float[] bucketWeight = new float[Buckets];
            float[] bucketSinH = new float[Buckets];
            float[] bucketCosH = new float[Buckets];
            float[] bucketS = new float[Buckets];
            float[] bucketV = new float[Buckets];

            Color32[] pixels = tex.GetPixels32();
            int step = Mathf.Max(1, pixels.Length / 2048);

            float avgLuma = 0f;
            int totalSampled = 0;

            for (int i = 0; i < pixels.Length; i += step)
            {
                Color c = pixels[i];
                avgLuma += c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                totalSampled++;

                Color.RGBToHSV(c, out float h, out float s, out float v);
                if (v < 0.16f || s < 0.14f) continue;

                // Favor vibrant mid-to-bright tones; penalize blown-out near-white highlights slightly
                float vWeight = v < 0.92f ? Mathf.SmoothStep(0.16f, 0.72f, v) : Mathf.Lerp(1f, 0.55f, (v - 0.92f) / 0.08f);
                float w = Mathf.Pow(s, 1.35f) * vWeight;
                if (w <= 0.001f) continue;

                int b = Mathf.Clamp(Mathf.FloorToInt(h * Buckets), 0, Buckets - 1);
                float rad = h * Mathf.PI * 2f;
                bucketWeight[b] += w;
                bucketSinH[b] += Mathf.Sin(rad) * w;
                bucketCosH[b] += Mathf.Cos(rad) * w;
                bucketS[b] += s * w;
                bucketV[b] += v * w;
            }

            // Find strongest smoothed 3-bucket neighborhood to resist bucket-edge splits
            int bestBucket = -1;
            float bestClusterScore = 0f;
            for (int b = 0; b < Buckets; b++)
            {
                int prev = (b + Buckets - 1) % Buckets;
                int next = (b + 1) % Buckets;
                float clusterScore = bucketWeight[b] + 0.45f * (bucketWeight[prev] + bucketWeight[next]);
                if (clusterScore > bestClusterScore)
                {
                    bestClusterScore = clusterScore;
                    bestBucket = b;
                }
            }

            if (bestBucket < 0 || bestClusterScore < 0.05f)
            {
                // Monochrome / grayscale cover fallback: refined cool-pearl or warm-silver accent
                float luma = totalSampled > 0 ? avgLuma / totalSampled : 0.5f;
                return luma > 0.5f
                    ? new Color(0.55f, 0.74f, 0.96f, 1f)
                    : new Color(0.72f, 0.80f, 0.94f, 1f);
            }

            int pB = (bestBucket + Buckets - 1) % Buckets;
            int nB = (bestBucket + 1) % Buckets;
            float wSum = bucketWeight[bestBucket] + 0.4f * (bucketWeight[pB] + bucketWeight[nB]);
            float sinSum = bucketSinH[bestBucket] + 0.4f * (bucketSinH[pB] + bucketSinH[nB]);
            float cosSum = bucketCosH[bestBucket] + 0.4f * (bucketCosH[pB] + bucketCosH[nB]);
            float sAvg = (bucketS[bestBucket] + 0.4f * (bucketS[pB] + bucketS[nB])) / Mathf.Max(wSum, 1e-5f);
            float vAvg = (bucketV[bestBucket] + 0.4f * (bucketV[pB] + bucketV[nB])) / Mathf.Max(wSum, 1e-5f);

            float finalHue = Mathf.Repeat(Mathf.Atan2(sinSum, cosSum) / (Mathf.PI * 2f), 1f);
            float finalSat = Mathf.Clamp(sAvg * 1.12f, 0.52f, 0.88f);
            float finalVal = Mathf.Clamp(Mathf.Max(vAvg, 0.80f), 0.78f, 0.98f);

            Color res = Color.HSVToRGB(finalHue, finalSat, finalVal);
            res.a = 1f;
            return res;
        }

        private static Texture2DArray SaveOrReplaceAsset(Texture2DArray asset, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
            if (existing != null)
            {
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.CreateAsset(asset, path);
            return AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
        }

        private static void EnsureDirectory(string unityPath)
        {
            if (AssetDatabase.IsValidFolder(unityPath)) return;
            string[] parts = unityPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        private sealed class OffscreenCanvasRenderer : IDisposable
        {
            private readonly GameObject _root;
            private readonly Camera _cam;
            private readonly Canvas _canvas;
            private readonly RectTransform _canvasRect;
            private readonly Font _font;

            public OffscreenCanvasRenderer(Font font)
            {
                _font = font;
                _root = new GameObject("__AvatarMusicPlayer_OffscreenBaker__")
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    layer = OffscreenLayer
                };
                _root.transform.position = new Vector3(-6000f, -6000f, 0f);

                var camGo = new GameObject("Cam") { hideFlags = HideFlags.HideAndDontSave, layer = OffscreenLayer };
                camGo.transform.SetParent(_root.transform, false);
                camGo.transform.localPosition = new Vector3(0f, 0f, -100f);
                _cam = camGo.AddComponent<Camera>();
                _cam.orthographic = true;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = new Color(0f, 0f, 0f, 1f);
                _cam.cullingMask = 1 << OffscreenLayer;
                _cam.nearClipPlane = 1f;
                _cam.farClipPlane = 200f;
                _cam.enabled = false;
                _cam.allowHDR = false;
                _cam.allowMSAA = false;

                var canvasGo = new GameObject("Canvas") { hideFlags = HideFlags.HideAndDontSave, layer = OffscreenLayer };
                canvasGo.transform.SetParent(_root.transform, false);
                _canvas = canvasGo.AddComponent<Canvas>();
                _canvas.renderMode = RenderMode.WorldSpace;
                _canvas.worldCamera = _cam;
                _canvasRect = canvasGo.GetComponent<RectTransform>();
                _canvasRect.localPosition = Vector3.zero;
                _canvasRect.localScale = Vector3.one;
            }

            public Texture2D RenderTitleBanner(string title, string artist, int width, int height)
            {
                ClearCanvasChildren();
                _canvasRect.sizeDelta = new Vector2(width, height);

                var titleText = CreateText("Title", new Vector2(0f, 0.44f), new Vector2(1f, 0.94f), new Vector2(28f, 6f), new Vector2(-24f, -14f));
                titleText.text = title;
                titleText.fontStyle = FontStyle.Bold;
                titleText.fontSize = 144;
                titleText.resizeTextForBestFit = true;
                titleText.resizeTextMinSize = 58;
                titleText.resizeTextMaxSize = 148;
                titleText.alignment = TextAnchor.MiddleLeft;
                titleText.color = Color.white;
                titleText.horizontalOverflow = HorizontalWrapMode.Wrap;
                titleText.verticalOverflow = VerticalWrapMode.Truncate;

                var artistText = CreateText("Artist", new Vector2(0f, 0.08f), new Vector2(1f, 0.44f), new Vector2(28f, 10f), new Vector2(-24f, -4f));
                artistText.text = artist;
                artistText.fontStyle = FontStyle.Bold;
                artistText.fontSize = 96;
                artistText.resizeTextForBestFit = true;
                artistText.resizeTextMinSize = 44;
                artistText.resizeTextMaxSize = 102;
                artistText.alignment = TextAnchor.MiddleLeft;
                artistText.color = new Color(0.84f, 0.84f, 0.84f, 1f);
                artistText.horizontalOverflow = HorizontalWrapMode.Wrap;
                artistText.verticalOverflow = VerticalWrapMode.Truncate;

                return CaptureCleanAlphaText(width, height);
            }

            public Texture2D RenderLyricsSheet(List<LrcLine> lines, int size)
            {
                ClearCanvasChildren();
                _canvasRect.sizeDelta = new Vector2(size, size);

                int cols = MusicPlayerConstants.LyricsColumns;
                int rows = MusicPlayerConstants.LyricsRows;
                float cellH = size / (float)rows;

                if (lines != null && lines.Count > 0)
                {
                    int maxLines = Mathf.Min(lines.Count, cols * rows);
                    for (int idx = 0; idx < maxLines; idx++)
                    {
                        int col = idx / rows;
                        int row = idx % rows;

                        float xMin = col / (float)cols;
                        float xMax = (col + 1) / (float)cols;
                        float yMax = 1f - (row / (float)rows);
                        float yMin = 1f - ((row + 1) / (float)rows);

                        var line = lines[idx];
                        int padX = Mathf.Max(6, Mathf.RoundToInt(size * 0.012f));
                        int padY = Mathf.Max(2, Mathf.RoundToInt(cellH * 0.08f));
                        int minMainFont = size >= 2048 ? 16 : 10;
                        int minSubFont = size >= 2048 ? 14 : 9;
                        bool hasTrans = !string.IsNullOrWhiteSpace(line.translation);
                        if (!hasTrans)
                        {
                            var txt = CreateText($"L_{idx}", new Vector2(xMin, yMin), new Vector2(xMax, yMax), new Vector2(padX, padY), new Vector2(-padX, -padY));
                            txt.text = line.text;
                            txt.fontStyle = FontStyle.Bold;
                            txt.alignment = TextAnchor.MiddleCenter;
                            txt.color = Color.white;
                            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
                            txt.verticalOverflow = VerticalWrapMode.Truncate;
                            txt.resizeTextForBestFit = true;
                            txt.resizeTextMinSize = minMainFont;
                            txt.resizeTextMaxSize = Mathf.Max(minMainFont + 4, Mathf.RoundToInt(cellH * 0.56f));
                        }
                        else
                        {
                            float splitY = Mathf.Lerp(yMin, yMax, 0.44f);
                            var mainTxt = CreateText($"L_{idx}_M", new Vector2(xMin, splitY), new Vector2(xMax, yMax), new Vector2(padX, 1f), new Vector2(-padX, -padY));
                            mainTxt.text = line.text;
                            mainTxt.fontStyle = FontStyle.Bold;
                            mainTxt.alignment = TextAnchor.MiddleCenter;
                            mainTxt.color = Color.white;
                            mainTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
                            mainTxt.verticalOverflow = VerticalWrapMode.Truncate;
                            mainTxt.resizeTextForBestFit = true;
                            mainTxt.resizeTextMinSize = minMainFont;
                            mainTxt.resizeTextMaxSize = Mathf.Max(minMainFont + 2, Mathf.RoundToInt(cellH * 0.44f));

                            var subTxt = CreateText($"L_{idx}_T", new Vector2(xMin, yMin), new Vector2(xMax, splitY), new Vector2(padX, padY), new Vector2(-padX, -1f));
                            subTxt.text = line.translation;
                            subTxt.fontStyle = FontStyle.Normal;
                            subTxt.alignment = TextAnchor.MiddleCenter;
                            subTxt.color = new Color(0.80f, 0.80f, 0.80f, 1f);
                            subTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
                            subTxt.verticalOverflow = VerticalWrapMode.Truncate;
                            subTxt.resizeTextForBestFit = true;
                            subTxt.resizeTextMinSize = minSubFont;
                            subTxt.resizeTextMaxSize = Mathf.Max(minSubFont + 2, Mathf.RoundToInt(cellH * 0.32f));
                        }
                    }
                }

                return CaptureCleanAlphaText(size, size);
            }

            private Text CreateText(string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
            {
                var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave, layer = OffscreenLayer };
                go.transform.SetParent(_canvasRect, false);
                var rt = go.AddComponent<RectTransform>();
                rt.anchorMin = anchorMin;
                rt.anchorMax = anchorMax;
                rt.offsetMin = offsetMin;
                rt.offsetMax = offsetMax;
                var txt = go.AddComponent<Text>();
                txt.font = _font;
                return txt;
            }

            private void ClearCanvasChildren()
            {
                for (int i = _canvasRect.childCount - 1; i >= 0; i--)
                {
                    Object.DestroyImmediate(_canvasRect.GetChild(i).gameObject);
                }
            }

            private Texture2D CaptureCleanAlphaText(int width, int height)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_canvasRect);

                var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                _cam.targetTexture = rt;
                _cam.orthographicSize = height * 0.5f;
                _cam.aspect = width / (float)height;
                _cam.Render();

                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                // Linear + mipChain=true so Unity builds crisp linear mipmaps before BC4 single-channel compression
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, true);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);

                var px = tex.GetPixels32();
                for (int y = 0; y < height; y++)
                {
                    bool yBorder = (y < 2 || y >= height - 2);
                    int rowOff = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        int idx = rowOff + x;
                        if (yBorder || x < 2 || x >= width - 2)
                        {
                            px[idx] = new Color32(0, 0, 0, 255);
                            continue;
                        }
                        byte lum = px[idx].r;
                        if (px[idx].g > lum) lum = px[idx].g;
                        if (px[idx].b > lum) lum = px[idx].b;
                        if (lum > 4)
                        {
                            float f = Mathf.Clamp01(Mathf.Pow(lum / 255f, 0.82f) * 1.06f);
                            lum = (byte)Mathf.RoundToInt(f * 255f);
                        }
                        else
                        {
                            lum = 0;
                        }
                        // Store coverage in Red channel for BC4 (and mirror to G/B for clean Editor previews)
                        px[idx] = new Color32(lum, lum, lum, 255);
                    }
                }
                tex.SetPixels32(px);
                tex.Apply(true, false);

                _cam.targetTexture = null;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                return tex;
            }

            public void Dispose()
            {
                if (_root != null)
                {
                    Object.DestroyImmediate(_root);
                }
            }
        }
    }
}
