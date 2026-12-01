using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;

namespace MusicPlayer.Editor
{
    public struct AudioClipStats
    {
        public bool valid;
        public string assetPath;
        public long sourceFileBytes;
        public long buildBytes;
        public int channels;
        public int frequency;
        public AudioCompressionFormat compressionFormat;
        public float quality;
        public AudioClipLoadType loadType;
        public bool forceToMono;
    }

    public struct BatchCompressionReport
    {
        public int processedCount;
        public long totalBeforeBytes;
        public long totalAfterBytes;

        public float SavedPercent => totalBeforeBytes > 0
            ? Mathf.Clamp((1f - totalAfterBytes / (float)totalBeforeBytes) * 100f, -999f, 100f)
            : 0f;
    }

    /// <summary>
    /// Non-destructive Unity AudioImporter compressor for VRChat Avatar Music Player.
    /// Compresses the AssetBundle audio representation (Vorbis quality, sample rate, Force To Mono, Load Type)
    /// without altering the original source audio file on disk.
    /// </summary>
    public static class AudioCompressor
    {
        public static void ApplyPresetToSettings(MusicPlayerSettings s, AudioCompressionPreset preset)
        {
            if (s == null) return;
            s.audioCompressionPreset = preset;
            switch (preset)
            {
                case AudioCompressionPreset.BalancedVRChat:
                    s.audioVorbisQuality = 0.35f;
                    s.audioMaxSampleRate = 22050;
                    s.audioForceToMono = true;
                    s.audioLoadType = AudioClipLoadType.CompressedInMemory;
                    break;
                case AudioCompressionPreset.HighQuality:
                    s.audioVorbisQuality = 0.60f;
                    s.audioMaxSampleRate = 44100;
                    s.audioForceToMono = false;
                    s.audioLoadType = AudioClipLoadType.CompressedInMemory;
                    break;
                case AudioCompressionPreset.UltraCompact:
                    s.audioVorbisQuality = 0.15f;
                    s.audioMaxSampleRate = 22050;
                    s.audioForceToMono = true;
                    s.audioLoadType = AudioClipLoadType.CompressedInMemory;
                    break;
                case AudioCompressionPreset.Original:
                case AudioCompressionPreset.Custom:
                default:
                    break;
            }
        }

        public static AudioClipStats GetClipStats(AudioClip clip)
        {
            var stats = new AudioClipStats();
            if (clip == null) return stats;

            string assetPath = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(assetPath)) return stats;

            stats.valid = true;
            stats.assetPath = assetPath;
            stats.channels = clip.channels;
            stats.frequency = clip.frequency;

            try
            {
                string fullPath = Path.GetFullPath(assetPath);
                if (File.Exists(fullPath))
                {
                    stats.sourceFileBytes = new FileInfo(fullPath).Length;
                }
            }
            catch
            {
                stats.sourceFileBytes = 0;
            }

            // Read exact compiled Unity AssetBundle stream size from m_Resource.m_Size
            long resSize = 0;
            try
            {
                using (var so = new SerializedObject(clip))
                {
                    var prop = so.FindProperty("m_Resource.m_Size");
                    if (prop != null) resSize = prop.longValue;
                }
            }
            catch
            {
                resSize = 0;
            }

            stats.buildBytes = resSize > 0 ? resSize : Profiler.GetRuntimeMemorySizeLong(clip);

            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer != null)
            {
                var sample = importer.defaultSampleSettings;
                stats.compressionFormat = sample.compressionFormat;
                stats.quality = sample.quality;
                stats.loadType = sample.loadType;
                stats.forceToMono = importer.forceToMono;
            }

            return stats;
        }

        public static long GetTotalBuildBytes(List<MusicTrackEntry> tracks)
        {
            if (tracks == null || tracks.Count == 0) return 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var tr in tracks)
            {
                if (tr?.clip == null) continue;
                string path = AssetDatabase.GetAssetPath(tr.clip);
                if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;
                total += GetClipStats(tr.clip).buildBytes;
            }
            return total;
        }

        public static bool CompressClip(AudioClip clip, MusicPlayerSettings settings, out long beforeBytes, out long afterBytes)
        {
            beforeBytes = 0;
            afterBytes = 0;
            if (clip == null || settings == null) return false;
            if (settings.audioCompressionPreset == AudioCompressionPreset.Original) return false;

            string assetPath = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(assetPath)) return false;

            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer == null) return false;

            beforeBytes = GetClipStats(clip).buildBytes;

            // Ensure preset values are synced unless Custom
            if (settings.audioCompressionPreset != AudioCompressionPreset.Custom)
            {
                ApplyPresetToSettings(settings, settings.audioCompressionPreset);
            }

            importer.forceToMono = settings.audioForceToMono;
            importer.loadInBackground = (settings.audioLoadType == AudioClipLoadType.Streaming);

            var sample = importer.defaultSampleSettings;
            sample.compressionFormat = AudioCompressionFormat.Vorbis;
            sample.quality = Mathf.Clamp(settings.audioVorbisQuality, 0.01f, 1f);
            sample.loadType = settings.audioLoadType;

            if (settings.audioMaxSampleRate > 0)
            {
                sample.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
                sample.sampleRateOverride = (uint)Mathf.Clamp(settings.audioMaxSampleRate, 8000, 48000);
            }
            else
            {
                sample.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            }

            importer.defaultSampleSettings = sample;
            // Clear stale Standalone override so defaultSampleSettings takes effect consistently on PC
            importer.ClearSampleSettingOverride("Standalone");
            importer.SaveAndReimport();

            var reloaded = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            afterBytes = GetClipStats(reloaded != null ? reloaded : clip).buildBytes;
            return true;
        }

        public static BatchCompressionReport CompressTracks(List<MusicTrackEntry> tracks, MusicPlayerSettings settings)
        {
            var report = new BatchCompressionReport();
            if (tracks == null || tracks.Count == 0 || settings == null) return report;
            if (settings.audioCompressionPreset == AudioCompressionPreset.Original) return report;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < tracks.Count; i++)
            {
                var tr = tracks[i];
                if (tr?.clip == null) continue;
                string path = AssetDatabase.GetAssetPath(tr.clip);
                if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;

                EditorUtility.DisplayProgressBar("音频体积压缩", $"正在压缩 ({i + 1}/{tracks.Count}): {tr.title}", (i + 1f) / tracks.Count);
                try
                {
                    if (CompressClip(tr.clip, settings, out long before, out long after))
                    {
                        report.processedCount++;
                        report.totalBeforeBytes += before;
                        report.totalAfterBytes += after;
                    }
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
            }

            return report;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 KB";
            if (bytes >= 1024L * 1024L)
            {
                return $"{bytes / (1024f * 1024f):F2} MB";
            }
            return $"{bytes / 1024f:F0} KB";
        }
    }
}
