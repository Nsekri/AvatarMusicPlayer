using System;
using UnityEngine;

namespace MusicPlayer
{
    public enum PlayerThemePreset
    {
        DarkGlass = 0,
        LightGlass = 1,
        CyberNeon = 2
    }

    public enum AudioCompressionPreset
    {
        BalancedVRChat = 0,
        HighQuality = 1,
        UltraCompact = 2,
        Custom = 3,
        Original = 4
    }

    [Serializable]
    public struct LrcLine
    {
        public float time;
        public string text;
        public string translation;

        public LrcLine(float time, string text, string translation = "")
        {
            this.time = time;
            this.text = text ?? string.Empty;
            this.translation = translation ?? string.Empty;
        }
    }

    [Serializable]
    public class MusicTrackEntry
    {
        public string title = "Untitled Track";
        public string artist = "Unknown Artist";
        public AudioClip clip;
        public Texture2D cover;
        public TextAsset lrcAsset;
        [TextArea(3, 10)]
        public string inlineLrc = string.Empty;
        public float lyricOffset = 0f;
        public bool autoAccentColor = true;
        public Color accentColor = new Color(0.35f, 0.72f, 1.0f, 1.0f);

        public float Duration => clip != null ? Mathf.Max(1f, clip.length) : 10f;

        public string GetEffectiveLrcText()
        {
            if (!string.IsNullOrWhiteSpace(inlineLrc))
            {
                return inlineLrc;
            }
            return lrcAsset != null ? lrcAsset.text : string.Empty;
        }
    }

    [Serializable]
    public class MusicPlayerSettings
    {
        [Header("Visual Theme")]
        public PlayerThemePreset themePreset = PlayerThemePreset.DarkGlass;
        public bool autoThemeFromCover = true;
        public Color customThemeColor = new Color(0.35f, 0.72f, 1.0f, 1.0f);
        [Range(0f, 1f)]
        public float themeTintStrength = 0.48f;
        [Range(0.4f, 2.0f)]
        public float panelScale = 1.0f;
        [Range(0f, 1f)]
        public float glassOpacity = 0.86f;
        [Range(0f, 1f)]
        public float coverBlurStrength = 0.75f;
        public bool defaultOpenInPlayMode = false;

        [Header("Placement (Relative to Avatar Chest/Root)")]
        public Vector3 followOffset = new Vector3(0.36f, 1.12f, 0.44f);
        public Vector3 followEulerAngles = new Vector3(4f, -18f, 0f);
        public bool useChestBoneProxy = false;

        [Header("Interaction & Permissions")]
        public bool allowOthersByDefault = true;
        public bool defaultLoopSingle = false;
        public bool defaultShowPlaylist = false;
        [Range(0.015f, 0.06f)]
        public float buttonContactRadius = 0.024f;

        [Header("Audio")]
        [Range(0f, 1f)]
        public float defaultVolume = 0.7f;
        public bool enableSpatialAudio = true;
        public float audioMinDistance = 1.5f;
        public float audioMaxDistance = 14.0f;

        [Header("Audio Compression (VRChat Size Optimization)")]
        public bool autoCompressOnImport = true;
        public AudioCompressionPreset audioCompressionPreset = AudioCompressionPreset.BalancedVRChat;
        [Range(0.01f, 1f)]
        public float audioVorbisQuality = 0.35f;
        public int audioMaxSampleRate = 22050; // 0 = preserve original
        public bool audioForceToMono = true;
        public AudioClipLoadType audioLoadType = AudioClipLoadType.CompressedInMemory;

        [Header("Modular Avatar Menu")]
        public string menuName = "音乐播放器";
        public string parameterPrefix = "MP_";

        [Header("Atlas Quality")]
        public int coverResolution = 512;
        public int lyricsAtlasSize = 1024; // 1024 = 轻量推荐 (BC4 ~0.67MB/曲), 2048 = 超清 (BC4 ~2.67MB/曲)
        public string preferredFontName = "Microsoft YaHei UI";
    }

    public static class MusicPlayerConstants
    {
        public const int LyricsColumns = 3;
        public const int LyricsRows = 24;
        public const int MaxLyricsPerTrack = LyricsColumns * LyricsRows; // 72 lines per track, exact 1:1 glyph aspect
        public const int PlaylistVisibleRows = 4;

        // Core panel dimensions in meters (16:9.2 wide floating glass card)
        public const float PanelWidth = 0.52f;
        public const float PanelHeight = 0.30f;
        public const float PanelThickness = 0.008f;

        // Standardized button UV centers (u in [0,1], v in [0,1], bottom-left origin)
        // Core 8 buttons:
        // 0: PlayPause, 1: Prev, 2: Next, 3: VolDown, 4: VolUp, 5: LoopMode, 6: WorldPin, 7: PlaylistToggle
        public static readonly Vector2[] CoreButtonUVs = new[]
        {
            new Vector2(0.245f, 0.125f), // 0: Play/Pause (main circular button under cover)
            new Vector2(0.145f, 0.125f), // 1: Prev
            new Vector2(0.345f, 0.125f), // 2: Next
            new Vector2(0.560f, 0.125f), // 3: Vol-
            new Vector2(0.840f, 0.125f), // 4: Vol+
            new Vector2(0.068f, 0.125f), // 5: Loop
            new Vector2(0.922f, 0.900f), // 6: WorldPin (top-right pill)
            new Vector2(0.840f, 0.900f), // 7: PlaylistToggle (top-right pill)
        };

        // Right pane UV rect on panel: refined compact proportions with generous margins
        // x in [0.470, 0.942] (width 0.472), y in [0.245, 0.785] (height 0.540)
        public static readonly Vector4 RightPaneUVRect = new Vector4(0.470f, 0.245f, 0.942f, 0.785f);

        // Scrollable playlist 4 visible row centers in Panel UV space
        // Aligned with Playlist shader pane localV = (0.848, 0.620, 0.392, 0.164), localU = 0.462
        public static readonly Vector2[] PlaylistRowUVs = new[]
        {
            new Vector2(0.6881f, 0.7029f), // Row 0 (top)
            new Vector2(0.6881f, 0.5798f), // Row 1
            new Vector2(0.6881f, 0.4567f), // Row 2
            new Vector2(0.6881f, 0.3336f), // Row 3 (bottom)
        };

        // Vertical Scrollbar Rail (right edge of playlist pane: localU = 0.950, localV in [0.07, 0.93])
        public static readonly Vector2 PlaylistScrollRailCenterUV = new Vector2(0.9184f, 0.5150f);
        public static readonly Vector2 PlaylistScrollRailBottomUV = new Vector2(0.9184f, 0.2828f);
        public const float PlaylistScrollRailHeightMeters = 0.1393f; // 0.86 * 0.540 * 0.30m

        public static Vector3 PanelUVToLocalPos(Vector2 uv, float zOffset = -0.012f)
        {
            float x = (uv.x - 0.5f) * PanelWidth;
            float y = (uv.y - 0.5f) * PanelHeight;
            return new Vector3(x, y, zOffset);
        }
    }
}
