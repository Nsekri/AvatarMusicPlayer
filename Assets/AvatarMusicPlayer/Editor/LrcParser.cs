using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MusicPlayer.Editor
{
    public struct ParsedLrcResult
    {
        public string title;
        public string artist;
        public float offsetSeconds;
        public List<LrcLine> lines;
    }

    public static class LrcParser
    {
        private static readonly Regex TimeTagRegex = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[\.:](\d{1,3}))?\]", RegexOptions.Compiled);
        private static readonly Regex MetaTagRegex = new Regex(@"^\[(ti|ar|al|offset):(.*?)\]$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static ParsedLrcResult Parse(string lrcText, float extraOffsetSeconds = 0f)
        {
            var result = new ParsedLrcResult
            {
                title = string.Empty,
                artist = string.Empty,
                offsetSeconds = 0f,
                lines = new List<LrcLine>()
            };

            if (string.IsNullOrWhiteSpace(lrcText))
            {
                return result;
            }

            var rawEntries = new List<(float time, string text)>();
            string[] splitLines = lrcText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            foreach (string rawLine in splitLines)
            {
                string trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                var metaMatch = MetaTagRegex.Match(trimmed);
                if (metaMatch.Success)
                {
                    string key = metaMatch.Groups[1].Value.ToLowerInvariant();
                    string val = metaMatch.Groups[2].Value.Trim();
                    if (key == "ti" && !string.IsNullOrEmpty(val)) result.title = val;
                    else if (key == "ar" && !string.IsNullOrEmpty(val)) result.artist = val;
                    else if (key == "offset" && float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float ms))
                    {
                        result.offsetSeconds = ms / 1000f;
                    }
                    continue;
                }

                var matches = TimeTagRegex.Matches(trimmed);
                if (matches.Count == 0) continue;

                string lyricBody = TimeTagRegex.Replace(trimmed, string.Empty).Trim();
                if (string.IsNullOrEmpty(lyricBody)) continue;

                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    float frac = 0f;
                    if (m.Groups[3].Success)
                    {
                        string fracStr = m.Groups[3].Value;
                        if (fracStr.Length == 1) frac = int.Parse(fracStr, CultureInfo.InvariantCulture) / 10f;
                        else if (fracStr.Length == 2) frac = int.Parse(fracStr, CultureInfo.InvariantCulture) / 100f;
                        else frac = int.Parse(fracStr.Substring(0, 3), CultureInfo.InvariantCulture) / 1000f;
                    }
                    float time = min * 60f + sec + frac;
                    rawEntries.Add((time, lyricBody));
                }
            }

            float totalOffset = result.offsetSeconds + extraOffsetSeconds;
            for (int i = 0; i < rawEntries.Count; i++)
            {
                rawEntries[i] = (Mathf.Max(0f, rawEntries[i].time + totalOffset), rawEntries[i].text);
            }

            rawEntries.Sort((a, b) => a.time.CompareTo(b.time));

            // Merge same-timestamp lines (bilingual translation support, e.g. JP + CN)
            for (int i = 0; i < rawEntries.Count; i++)
            {
                var cur = rawEntries[i];
                if (result.lines.Count > 0 && Mathf.Abs(result.lines[result.lines.Count - 1].time - cur.time) < 0.08f)
                {
                    var prev = result.lines[result.lines.Count - 1];
                    if (string.IsNullOrEmpty(prev.translation))
                    {
                        prev.translation = cur.text;
                        result.lines[result.lines.Count - 1] = prev;
                    }
                    else
                    {
                        prev.translation += " / " + cur.text;
                        result.lines[result.lines.Count - 1] = prev;
                    }
                }
                else
                {
                    result.lines.Add(new LrcLine(cur.time, cur.text));
                }
            }

            if (result.lines.Count > MusicPlayerConstants.MaxLyricsPerTrack)
            {
                result.lines.RemoveRange(MusicPlayerConstants.MaxLyricsPerTrack, result.lines.Count - MusicPlayerConstants.MaxLyricsPerTrack);
            }

            return result;
        }
    }
}
