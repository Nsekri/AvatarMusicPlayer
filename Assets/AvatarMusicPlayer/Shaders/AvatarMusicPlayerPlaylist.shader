Shader "AvatarMusicPlayer/Playlist"
{
    Properties
    {
        _CoverArray ("Cover Texture Array", 2DArray) = "" {}
        _TitleArray ("Title Texture Array", 2DArray) = "" {}

        _TrackIndex ("Current Track Index", Float) = 0
        _TrackCount ("Track Count", Float) = 1
        _ScrollOffset ("Vertical Scroll Offset (Tracks)", Float) = 0
        _IsPlaying ("Is Playing", Range(0, 1)) = 1
        _ThemePreset ("Theme Preset", Float) = 0
        _AccentColor ("Accent Color", Color) = (0.35, 0.72, 1.0, 1.0)
        _PanelAlpha ("Panel Global Alpha", Range(0, 1)) = 1.0

        _Row0 ("Row 0 Touch Highlight", Range(0, 1)) = 0
        _Row1 ("Row 1 Touch Highlight", Range(0, 1)) = 0
        _Row2 ("Row 2 Touch Highlight", Range(0, 1)) = 0
        _Row3 ("Row 3 Touch Highlight", Range(0, 1)) = 0
        _ScrollTouch ("Scrollbar Touch Highlight", Range(0, 1)) = 0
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

            UNITY_DECLARE_TEX2DARRAY(_CoverArray);
            UNITY_DECLARE_TEX2DARRAY(_TitleArray);

            float _TrackIndex;
            float _TrackCount;
            float _ScrollOffset;
            float _IsPlaying;
            float _ThemePreset;
            float4 _AccentColor;
            float _PanelAlpha;

            float _Row0, _Row1, _Row2, _Row3;
            float _ScrollTouch;

            // RightPane aspect ratio: (0.472*0.52) / (0.540*0.30) = 1.51506
            static const float PANE_ASPECT = 1.51506;
            static const float ROW_PITCH = 0.228;
            static const float TOP_CENTER_Y = 0.848;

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

            float sdRoundedBox(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float2 uv = i.uv;
                float2 p = float2((uv.x - 0.5) * PANE_ASPECT, uv.y - 0.5);
                float aa = fwidth(p.y) * 1.4 + 0.0025;

                bool isLight = (_ThemePreset > 0.5 && _ThemePreset < 1.5);
                bool isCyber = (_ThemePreset >= 1.5);
                float3 secondaryAccent = saturate(_AccentColor.gbr * 0.85 + float3(0.15, 0.10, 0.22));
                float3 accent = isCyber ? lerp(_AccentColor.rgb, secondaryAccent, uv.x) : _AccentColor.rgb;

                float3 outRGB = float3(0, 0, 0);
                float outA = 0.0;

                int totalTracks = max(1, (int)round(_TrackCount));
                float maxScroll = max(0.0, (float)totalTracks - 4.0);
                float scroll = clamp(_ScrollOffset, 0.0, maxScroll);
                int baseIdx = (int)floor(scroll);
                float fracScroll = frac(scroll);
                int activeTrack = (int)round(_TrackIndex);

                // Soft vertical viewport clip mask for smooth scrolling cards
                float listEdgeFade = smoothstep(0.012, 0.062, uv.y) * smoothstep(0.988, 0.938, uv.y);

                float rowHighlights[4] = { _Row0, _Row1, _Row2, _Row3 };

                // Card column centered at u = 0.462 (compact cards with sleek right lane for scrollbar at u = 0.950)
                float cardCenterX = (0.462 - 0.5) * PANE_ASPECT;
                float2 cardHalf = float2(PANE_ASPECT * 0.422, 0.088);

                // Render up to 5 overlapping slots so cards glide smoothly across top/bottom edges
                [unroll]
                for (int s = 0; s < 5; s++)
                {
                    int trackIdx = baseIdx + s;
                    if (trackIdx < 0 || trackIdx >= totalTracks) continue;

                    float cy = TOP_CENTER_Y - ((float)s - fracScroll) * ROW_PITCH;
                    if (cy < -0.15 || cy > 1.15) continue;

                    float2 cardCenter = float2(cardCenterX, cy - 0.5);
                    float cardD = sdRoundedBox(p - cardCenter, cardHalf, 0.028);
                    float cardMask = (1.0 - smoothstep(-aa, aa, cardD)) * listEdgeFade;

                    if (cardMask > 0.001)
                    {
                        bool isCurrent = (trackIdx == activeTrack);
                        int visRow = clamp((int)round((float)s - fracScroll), 0, 3);
                        float hi = rowHighlights[visRow];

                        float3 cardBg = isLight
                            ? (isCurrent ? lerp(float3(0.92, 0.95, 1.0), accent, 0.24) : float3(0.96, 0.97, 0.99))
                            : (isCurrent ? lerp(float3(0.14, 0.17, 0.24), accent, 0.34) : float3(0.11, 0.13, 0.19));
                        cardBg = lerp(cardBg, accent, hi * 0.42);
                        float cardAlpha = isCurrent ? 0.88 : (0.60 + hi * 0.28);

                        // Crisp border highlight for active or touched row
                        float border = 1.0 - smoothstep(0.0, 0.009, abs(cardD));
                        if (isCurrent || hi > 0.1)
                        {
                            cardBg = lerp(cardBg, accent, border * 0.88);
                        }
                        else
                        {
                            cardBg += (isLight ? -0.05 : 0.12) * border;
                        }

                        // Mini Rounded Album Cover inside left of row card
                        float2 covCenter = float2(cardCenterX - cardHalf.x + 0.094, cy - 0.5);
                        float2 covHalf = float2(0.066, 0.066);
                        float covD = sdRoundedBox(p - covCenter, covHalf, 0.016);
                        float covMask = 1.0 - smoothstep(-aa, aa, covD);
                        if (covMask > 0.001)
                        {
                            float2 covUV = (p - covCenter) / (covHalf * 2.0) + 0.5;
                            float3 covTex = UNITY_SAMPLE_TEX2DARRAY(_CoverArray, float3(saturate(covUV), (float)trackIdx)).rgb;
                            cardBg = lerp(cardBg, covTex, covMask);
                        }

                        // Song Title + Artist sampled from BC4 _TitleArray (single-channel Red mask)
                        float2 tMin = float2(0.186, cy - 0.070);
                        float2 tMax = float2(0.778, cy + 0.070);
                        if (uv.x >= tMin.x && uv.x <= tMax.x && uv.y >= tMin.y && uv.y <= tMax.y)
                        {
                            float2 tUV = (uv - tMin) / (tMax - tMin);
                            float tAlpha = UNITY_SAMPLE_TEX2DARRAY(_TitleArray, float3(tUV, (float)trackIdx)).r;
                            float edgeClean = smoothstep(0.005, 0.018, tUV.x) * smoothstep(0.995, 0.982, tUV.x)
                                            * smoothstep(0.01, 0.03, tUV.y) * smoothstep(0.99, 0.97, tUV.y);
                            float3 tCol = isLight ? float3(0.08, 0.10, 0.16) : (isCurrent ? float3(1.0, 1.0, 1.0) : float3(0.92, 0.92, 0.92));
                            cardBg = lerp(cardBg, tCol, tAlpha * edgeClean);
                        }

                        // Animated 3-bar equalizer on currently playing song
                        if (isCurrent)
                        {
                            float2 eqMin = float2(0.806, cy - 0.032);
                            float2 eqMax = float2(0.858, cy + 0.032);
                            if (uv.x >= eqMin.x && uv.x <= eqMax.x && uv.y >= eqMin.y && uv.y <= eqMax.y)
                            {
                                float2 eUV = (uv - eqMin) / (eqMax - eqMin);
                                float bIdx = floor(eUV.x * 3.0);
                                float bLx = frac(eUV.x * 3.0);
                                if (bLx > 0.22 && bLx < 0.78)
                                {
                                    float bh = lerp(0.32, 0.35 + 0.60 * abs(sin(_Time.y * 5.2 + bIdx * 1.45)), _IsPlaying);
                                    float bm = 1.0 - smoothstep(bh - 0.08, bh + 0.05, eUV.y);
                                    cardBg = lerp(cardBg, isLight ? accent : float3(1.0, 1.0, 1.0), bm);
                                }
                            }
                        }

                        outRGB = lerp(outRGB, cardBg, cardMask);
                        outA = max(outA, cardMask * cardAlpha);
                    }
                }

                // Vertical Finger-Draggable Scrollbar Rail on right edge (u = 0.950, v in [0.07, 0.93])
                {
                    float railX = (0.950 - 0.5) * PANE_ASPECT;
                    float railHalfW = lerp(0.012, 0.018, _ScrollTouch);
                    float railHalfH = 0.43;
                    float railD = sdRoundedBox(p - float2(railX, 0.0), float2(railHalfW, railHalfH), railHalfW);
                    float railMask = 1.0 - smoothstep(-aa, aa, railD);
                    if (railMask > 0.001)
                    {
                        float3 railCol = isLight ? float3(0.72, 0.76, 0.84) : float3(0.24, 0.28, 0.36);
                        railCol = lerp(railCol, accent, _ScrollTouch * 0.25);
                        outRGB = lerp(outRGB, railCol, railMask);
                        outA = max(outA, railMask * (0.48 + _ScrollTouch * 0.22));
                    }

                    // Scroll Thumb (scales proportionally to visible 4 / totalTracks)
                    float thumbFrac = clamp(4.0 / max(4.0, (float)totalTracks), 0.18, 1.0);
                    float thumbH = 0.86 * thumbFrac;
                    float normScroll = maxScroll > 0.001 ? saturate(scroll / maxScroll) : 0.0;
                    float thumbCenterV = lerp(0.93 - thumbH * 0.5, 0.07 + thumbH * 0.5, normScroll);

                    float thumbHalfW = lerp(0.013, 0.020, _ScrollTouch);
                    float thumbHalfH = max(thumbHalfW, thumbH * 0.5);
                    float thumbD = sdRoundedBox(p - float2(railX, thumbCenterV - 0.5), float2(thumbHalfW, thumbHalfH), thumbHalfW);
                    float thumbMask = 1.0 - smoothstep(-aa, aa, thumbD);
                    float thumbGlow = exp(-max(thumbD, 0.0) * 42.0) * (0.28 + _ScrollTouch * 0.48);

                    float3 thumbCol = lerp(accent, float3(1.0, 1.0, 1.0), 0.22 + _ScrollTouch * 0.25);
                    if (thumbMask > 0.001)
                    {
                        outRGB = lerp(outRGB, thumbCol, thumbMask);
                        outA = max(outA, thumbMask * 0.95);
                    }
                    else if (thumbGlow > 0.01)
                    {
                        outRGB = lerp(outRGB, accent, saturate(thumbGlow));
                        outA = max(outA, saturate(thumbGlow) * 0.55);
                    }
                }

                return fixed4(outRGB, outA * _PanelAlpha);
            }
            ENDCG
        }
    }
}
