using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using VRC.SDKBase;

namespace MusicPlayer
{
    /// <summary>
    /// Non-destructive VRChat Avatar Music Player configuration component.
    /// Implements IEditorOnly so VRCSDK and NDMF strip it automatically on build/upload.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Avatar Music Player/Avatar Music Player")]
    public class AvatarMusicPlayer : MonoBehaviour, IEditorOnly
    {
        public List<MusicTrackEntry> tracks = new List<MusicTrackEntry>();
        public MusicPlayerSettings settings = new MusicPlayerSettings();

        [Header("Generated Assets (Auto-managed)")]
        public string generatedAssetFolder = "Assets/AvatarMusicPlayer/Generated";
        public string lastBuiltHash = string.Empty;

        [Header("Editor Preview")]
        public int previewTrackIndex = 0;
        [Range(0f, 1f)]
        public float previewProgress = 0.28f;
        public float previewLyricIndex = 1.0f;
        public bool previewPlaylistView = false;
        public float previewScrollOffset = 0f;

        // Cached references to runtime objects inside this prefab hierarchy
        [HideInInspector] public Material panelMaterial;
        [HideInInspector] public Material lyricsMaterial;
        [HideInInspector] public Material playlistMaterial;
        [HideInInspector] public Material frameMaterial;
        [HideInInspector] public Texture2DArray coverArray;
        [HideInInspector] public Texture2DArray titleArray;
        [HideInInspector] public Texture2DArray lyricsArray;

        public int MaxScrollOffset => Mathf.Max(0, tracks.Count - MusicPlayerConstants.PlaylistVisibleRows);

        public string ComputeConfigHash()
        {
            var sb = new StringBuilder(512);
            sb.Append("v3|");
            sb.Append((int)settings.themePreset).Append('|');
            sb.Append(settings.autoThemeFromCover).Append('|');
            sb.Append(settings.customThemeColor.ToString("F3")).Append('|');
            sb.Append(settings.themeTintStrength.ToString("F3")).Append('|');
            sb.Append(settings.panelScale.ToString("F3")).Append('|');
            sb.Append(settings.glassOpacity.ToString("F3")).Append('|');
            sb.Append(settings.coverBlurStrength.ToString("F3")).Append('|');
            sb.Append(settings.defaultOpenInPlayMode).Append('|');
            sb.Append(settings.followOffset.ToString("F3")).Append('|');
            sb.Append(settings.followEulerAngles.ToString("F2")).Append('|');
            sb.Append(settings.useChestBoneProxy).Append('|');
            sb.Append(settings.allowOthersByDefault).Append('|');
            sb.Append(settings.defaultLoopSingle).Append('|');
            sb.Append(settings.defaultShowPlaylist).Append('|');
            sb.Append(settings.buttonContactRadius.ToString("F4")).Append('|');
            sb.Append(settings.defaultVolume.ToString("F3")).Append('|');
            sb.Append(settings.enableSpatialAudio).Append('|');
            sb.Append(settings.audioMinDistance.ToString("F2")).Append('|');
            sb.Append(settings.audioMaxDistance.ToString("F2")).Append('|');
            sb.Append(settings.menuName).Append('|');
            sb.Append(settings.parameterPrefix).Append('|');
            sb.Append(settings.coverResolution).Append('|');
            sb.Append(settings.lyricsAtlasSize).Append('|');
            sb.Append(settings.preferredFontName).Append('|');
            sb.Append(tracks.Count).Append('|');

            for (int i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                if (t == null) continue;
                sb.Append(i).Append(':');
                sb.Append(t.title ?? "").Append('|');
                sb.Append(t.artist ?? "").Append('|');
                sb.Append(t.clip != null ? t.clip.name + "_" + t.clip.length.ToString("F2") : "null").Append('|');
                sb.Append(t.cover != null ? t.cover.name + "_" + t.cover.width : "null").Append('|');
                sb.Append(t.lyricOffset.ToString("F3")).Append('|');
                sb.Append(t.autoAccentColor).Append('|');
                sb.Append(t.accentColor.ToString("F3")).Append('|');
                sb.Append(t.GetEffectiveLrcText().GetHashCode()).Append(';');
            }

            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(bytes).Replace("-", "").Substring(0, 16);
            }
        }

        public bool IsDirty => string.IsNullOrEmpty(lastBuiltHash) || lastBuiltHash != ComputeConfigHash();
    }
}
