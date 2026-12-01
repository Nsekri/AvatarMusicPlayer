Shader "AvatarMusicPlayer/Lyrics"
{
    Properties
    {
        _LyricsArray ("Lyrics Texture Array", 2DArray) = "" {}
        _TrackIndex ("Track Index", Float) = 0
        _TrackCount ("Track Count", Float) = 1
        _LyricIndex ("Current Lyric Index (Float)", Float) = 0
        _LyricCount ("Lyric Line Count", Float) = 0
        _HasLyrics ("Has Lyrics", Range(0, 1)) = 1
        _IsPlaying ("Is Playing", Range(0, 1)) = 1
        _ThemePreset ("Theme Preset", Float) = 0
        _AccentColor ("Accent Color", Color) = (0.35, 0.72, 1.0, 1.0)
        _PanelAlpha ("Panel Global Alpha", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+1" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_LyricsArray);

            float _TrackIndex;
            float _TrackCount;
            float _LyricIndex;
            float _LyricCount;
            float _HasLyrics;
            float _IsPlaying;
            float _ThemePreset;
            float4 _AccentColor;
            float _PanelAlpha;

            static const float COLS = 3.0;
            static const float ROWS = 24.0;
            static const float MAX_LINES = 72.0;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 SampleLyricCell(int lineIdx, float2 cellUV, float slice)
            {
                if (lineIdx < 0 || lineIdx >= (int)MAX_LINES) return float4(0, 0, 0, 0);
                if (cellUV.x < 0.0 || cellUV.x > 1.0 || cellUV.y < 0.0 || cellUV.y > 1.0) return float4(0, 0, 0, 0);

                float colIdx = floor((float)lineIdx / ROWS);
                float rowIdx = fmod((float)lineIdx, ROWS);

                float uMin = colIdx / COLS;
                float vMax = 1.0 - (rowIdx / ROWS);
                float vMin = 1.0 - ((rowIdx + 1.0) / ROWS);

                float2 safeUV = lerp(float2(0.008, 0.04), float2(0.992, 0.96), cellUV);
                float2 atlasUV = float2(uMin + safeUV.x / COLS, lerp(vMin, vMax, safeUV.y));
                return UNITY_SAMPLE_TEX2DARRAY(_LyricsArray, float3(atlasUV, slice));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float2 uv = i.uv;
                bool isLight = (_ThemePreset > 0.5 && _ThemePreset < 1.5);
                bool isCyber = (_ThemePreset >= 1.5);
                float3 secondaryAccent = saturate(_AccentColor.gbr * 0.85 + float3(0.15, 0.10, 0.22));
                float3 accent = isCyber ? lerp(_AccentColor.rgb, secondaryAccent, uv.x) : _AccentColor.rgb;

                float edgeFade = smoothstep(0.0, 0.14, uv.y) * smoothstep(1.0, 0.86, uv.y)
                               * smoothstep(0.0, 0.03, uv.x) * smoothstep(1.0, 0.97, uv.x);

                if (_HasLyrics < 0.5)
                {
                    float2 p = uv - 0.5;
                    float wave = sin(uv.x * 22.0 - _Time.y * 3.5 * _IsPlaying) * 0.055 * (0.25 + 0.75 * _IsPlaying);
                    float lineD = abs(p.y - wave);
                    float glowLine = exp(-lineD * 55.0) * smoothstep(0.42, 0.05, abs(p.x));
                    float3 waveCol = lerp(accent, float3(1, 1, 1), 0.45);
                    return fixed4(waveCol, glowLine * 0.85 * edgeFade * _PanelAlpha);
                }

                float maxSlice = max(0.0, _TrackCount - 1.0);
                float slice = clamp(round(_TrackIndex), 0.0, maxSlice);

                float baseIdx = floor(_LyricIndex);
                float fracIdx = frac(_LyricIndex);

                float slotHeight = 0.180;
                float centerY = 0.52;

                float3 outRGB = float3(0, 0, 0);
                float outA = 0.0;

                [unroll]
                for (int offset = -2; offset <= 3; offset++)
                {
                    int lineIdx = (int)baseIdx + offset;
                    if (lineIdx < 0 || lineIdx >= (int)MAX_LINES) continue;
                    if (_LyricCount > 0.5 && lineIdx >= (int)round(_LyricCount)) continue;

                    float rel = (float)offset - fracIdx;
                    float dist = abs(rel);

                    float activeWeight = 1.0 - smoothstep(0.0, 0.78, dist);
                    float scale = lerp(0.75, 0.87, activeWeight);

                    float slotCenterY = centerY - rel * slotHeight;
                    float2 cellUV;
                    cellUV.x = (uv.x - 0.5) / scale + 0.5;
                    cellUV.y = (uv.y - slotCenterY) / (slotHeight * 0.90 * scale) + 0.5;

                    if (cellUV.x >= 0.0 && cellUV.x <= 1.0 && cellUV.y >= 0.0 && cellUV.y <= 1.0)
                    {
                        float4 samp = SampleLyricCell(lineIdx, cellUV, slice);
                        float lineAlpha = samp.a * lerp(0.42, 1.0, activeWeight);

                        float3 inactiveCol = isLight ? float3(0.28, 0.32, 0.40) : float3(0.75, 0.80, 0.88);
                        float3 activeCol = isLight ? lerp(float3(0.05, 0.08, 0.14), accent, 0.32) : lerp(float3(1.0, 1.0, 1.0), accent, 0.22);
                        float3 finalLineCol = lerp(inactiveCol, activeCol, activeWeight);

                        if (activeWeight > 0.2)
                        {
                            finalLineCol += accent * activeWeight * 0.20;
                        }

                        outRGB = lerp(outRGB, finalLineCol, lineAlpha);
                        outA = max(outA, lineAlpha);
                    }
                }

                float pillDist = abs(uv.y - centerY);
                float pillMask = (1.0 - smoothstep(0.062, 0.095, pillDist)) * smoothstep(0.05, 0.12, uv.x) * smoothstep(0.95, 0.88, uv.x);
                float3 pillCol = lerp(accent, float3(1, 1, 1), isLight ? 0.5 : 0.15);
                float pillAlpha = pillMask * (isLight ? 0.14 : 0.11);

                float finalAlpha = saturate(outA + pillAlpha * (1.0 - outA));
                float3 finalCol = (outRGB * outA + pillCol * pillAlpha * (1.0 - outA)) / max(finalAlpha, 1e-4);

                return fixed4(finalCol, finalAlpha * edgeFade * _PanelAlpha);
            }
            ENDCG
        }
    }
}
