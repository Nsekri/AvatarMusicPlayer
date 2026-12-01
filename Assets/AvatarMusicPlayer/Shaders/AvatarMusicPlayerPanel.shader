Shader "AvatarMusicPlayer/Panel"
{
    Properties
    {
        _CoverArray ("Cover Texture Array", 2DArray) = "" {}
        _TitleArray ("Title Texture Array", 2DArray) = "" {}

        _TrackIndex ("Track Index", Float) = 0
        _TrackCount ("Track Count", Float) = 1
        _Progress ("Playback Progress", Range(0, 1)) = 0.25
        _SongDuration ("Song Duration (sec)", Float) = 180
        _IsPlaying ("Is Playing", Range(0, 1)) = 1
        _Volume ("Volume", Range(0, 1)) = 0.7
        _LoopMode ("Loop Single", Range(0, 1)) = 0
        _WorldPin ("World Pin", Range(0, 1)) = 0
        _LockOthers ("Lock Others", Range(0, 1)) = 0
        _PlaylistOpen ("Playlist Open", Range(0, 1)) = 0

        _ThemePreset ("Theme Preset (0=Dark,1=Light,2=Cyber)", Float) = 0
        _ThemeTintStrength ("Cover Theme Tint Strength", Range(0, 1)) = 0.48
        _GlassOpacity ("Glass Opacity", Range(0, 1)) = 0.88
        _BlurStrength ("Cover Blur Strength", Range(0, 1)) = 0.75
        _AccentColor ("Accent Color", Color) = (0.35, 0.72, 1.0, 1.0)
        _PanelAlpha ("Panel Global Alpha", Range(0, 1)) = 1.0

        _Btn0 ("Btn PlayPause Highlight", Range(0, 1)) = 0
        _Btn1 ("Btn Prev Highlight", Range(0, 1)) = 0
        _Btn2 ("Btn Next Highlight", Range(0, 1)) = 0
        _Btn3 ("Btn VolDown Highlight", Range(0, 1)) = 0
        _Btn4 ("Btn VolUp Highlight", Range(0, 1)) = 0
        _Btn5 ("Btn Loop Highlight", Range(0, 1)) = 0
        _Btn6 ("Btn Pin Highlight", Range(0, 1)) = 0
        _Btn7 ("Btn Playlist Highlight", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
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
            float _Progress;
            float _SongDuration;
            float _IsPlaying;
            float _Volume;
            float _LoopMode;
            float _WorldPin;
            float _LockOthers;
            float _PlaylistOpen;

            float _ThemePreset;
            float _ThemeTintStrength;
            float _GlassOpacity;
            float _BlurStrength;
            float4 _AccentColor;
            float _PanelAlpha;

            float _Btn0, _Btn1, _Btn2, _Btn3, _Btn4, _Btn5, _Btn6, _Btn7;

            static const float ASPECT = 1.733333; // 0.52 / 0.30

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

            float sdSegment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a, ba = b - a;
                float h = clamp(dot(pa, ba) / max(dot(ba, ba), 1e-6), 0.0, 1.0);
                return length(pa - ba * h);
            }

            float sdEquilateralTriangleRight(float2 p, float r)
            {
                p.x += r * 0.15;
                float d1 = -p.x - r * 0.55;
                float d2 = dot(p, normalize(float2(0.55, 0.85))) - r * 0.45;
                float d3 = dot(p, normalize(float2(0.55, -0.85))) - r * 0.45;
                return max(d1, max(d2, d3));
            }

            float SampleDigit3x5(int digit, float2 cellUV)
            {
                if (cellUV.x < 0.0 || cellUV.x > 1.0 || cellUV.y < 0.0 || cellUV.y > 1.0) return 0.0;
                int x = clamp((int)floor(cellUV.x * 3.0), 0, 2);
                int y = clamp((int)floor((1.0 - cellUV.y) * 5.0), 0, 4);
                int bitIndex = y * 3 + x;
                int masks[11] = {
                    31599, 11415, 29671, 29647, 23497,
                    31183, 31215, 29257, 31727, 31695,
                    1040
                };
                int idx = clamp(digit, 0, 10);
                return (masks[idx] >> (14 - bitIndex)) & 1;
            }

            float DrawTimeMMSS(float seconds, float2 uv, float2 origin, float2 charSize)
            {
                int totalSec = max(0, (int)floor(seconds + 0.001));
                int mins = min(99, totalSec / 60);
                int secs = totalSec % 60;
                int d[5];
                d[0] = mins / 10;
                d[1] = mins % 10;
                d[2] = 10;
                d[3] = secs / 10;
                d[4] = secs % 10;

                float alpha = 0.0;
                float stepX = charSize.x * 1.32;
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float2 local = (uv - float2(origin.x + i * stepX, origin.y)) / charSize;
                    alpha = max(alpha, SampleDigit3x5(d[i], local));
                }
                return alpha;
            }

            float3 SampleBlurredCover(float2 uv, float slice, float blurAmt)
            {
                float r = lerp(0.01, 0.085, blurAmt);
                float3 acc = UNITY_SAMPLE_TEX2DARRAY(_CoverArray, float3(uv, slice)).rgb * 0.20;
                static const float2 dirs[8] = {
                    float2(1.0, 0.0), float2(-1.0, 0.0), float2(0.0, 1.0), float2(0.0, -1.0),
                    float2(0.707, 0.707), float2(-0.707, 0.707), float2(0.707, -0.707), float2(-0.707, -0.707)
                };
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float2 suv = saturate(uv + dirs[i] * r);
                    acc += UNITY_SAMPLE_TEX2DARRAY(_CoverArray, float3(suv, slice)).rgb * 0.10;
                }
                return acc;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float2 uv = i.uv;
                float2 p = float2((uv.x - 0.5) * ASPECT, uv.y - 0.5);
                float aa = fwidth(p.y) * 1.35 + 0.0018;

                float outerDist = sdRoundedBox(p, float2(ASPECT * 0.5 - 0.0033, 0.5 - 0.0033), 0.055);
                float outerMask = 1.0 - smoothstep(-aa, aa, outerDist);
                if (outerMask < 0.001) discard;

                float maxSlice = max(0.0, _TrackCount - 1.0);
                float slice = clamp(round(_TrackIndex), 0.0, maxSlice);

                bool isLight = (_ThemePreset > 0.5 && _ThemePreset < 1.5);
                bool isCyber = (_ThemePreset >= 1.5);

                float3 primaryAccent = _AccentColor.rgb;
                // Complementary shifted neon color derived dynamically from the cover-sampled accent
                float3 secondaryAccent = saturate(primaryAccent.gbr * 0.85 + float3(0.15, 0.10, 0.22));
                float3 accent = isCyber ? lerp(primaryAccent, secondaryAccent, saturate(uv.x)) : primaryAccent;
                float tintAmt = saturate(_ThemeTintStrength);

                // 1. Dynamic frosted-glass cover backdrop tinted by sampled theme color
                float2 bgUV = (uv - 0.5) * 0.82 + 0.5;
                float3 blurred = SampleBlurredCover(bgUV, slice, _BlurStrength);

                float3 baseGlass;
                float3 fgColor;
                float3 subFgColor;
                if (isLight)
                {
                    float3 pastelTint = lerp(float3(0.92, 0.94, 0.97), lerp(float3(0.95, 0.96, 0.98), primaryAccent, 0.28), tintAmt);
                    baseGlass = lerp(pastelTint, blurred * 0.52 + 0.48, 0.50);
                    fgColor = float3(0.10, 0.12, 0.18);
                    subFgColor = float3(0.32, 0.36, 0.44);
                }
                else if (isCyber)
                {
                    float3 deepCyber = lerp(float3(0.04, 0.03, 0.10), primaryAccent * 0.24, tintAmt);
                    baseGlass = lerp(deepCyber, blurred * 0.42, 0.46);
                    float scan = sin(uv.y * 190.0 + _Time.y * 2.0) * 0.018;
                    float grid = (smoothstep(0.96, 1.0, abs(sin(p.x * 26.0))) + smoothstep(0.96, 1.0, abs(sin(p.y * 26.0)))) * 0.04;
                    baseGlass += accent * grid + scan;
                    fgColor = float3(0.96, 0.98, 1.0);
                    subFgColor = float3(0.68, 0.78, 0.92);
                }
                else
                {
                    // Modern Dark Glass harmonized with cover-sampled theme tint
                    float3 darkTint = lerp(float3(0.06, 0.07, 0.11), primaryAccent * 0.26 + float3(0.03, 0.035, 0.055), tintAmt);
                    baseGlass = lerp(darkTint, blurred * 0.54, 0.56);
                    baseGlass *= lerp(0.84, 1.12, 1.0 - uv.y * 0.45);
                    fgColor = float3(0.96, 0.97, 1.0);
                    subFgColor = float3(0.70, 0.74, 0.82);
                }

                // Subtle specular glass sheen & top-left theme glow
                float sheen = smoothstep(0.8, -0.4, p.x * 0.5 - p.y) * 0.06;
                float ambientCorner = smoothstep(1.15, 0.1, length(p - float2(-0.55, 0.35))) * 0.10 * tintAmt;
                float3 col = baseGlass + sheen + primaryAccent * ambientCorner;

                // 2. Rounded Square Album Cover on left
                float2 covCenter = float2((0.2375 - 0.5) * ASPECT, 0.611 - 0.5);
                float2 covHalf = float2(0.308, 0.308);
                float covDist = sdRoundedBox(p - covCenter, covHalf, 0.038);

                float pulse = 1.0 + sin(_Time.y * 2.8) * 0.18 * _IsPlaying;
                float shadow = exp(-max(covDist, 0.0) * 26.0) * 0.55;
                col = lerp(col, isLight ? float3(0.15, 0.18, 0.25) : float3(0.0, 0.0, 0.0), shadow * (1.0 - smoothstep(-aa, 0.0, covDist)));
                float glow = exp(-max(covDist, 0.0) * 14.0) * 0.25 * pulse * _IsPlaying;
                col += accent * glow;

                float covMask = 1.0 - smoothstep(-aa, aa, covDist);
                if (covMask > 0.001)
                {
                    float2 covUV = (p - covCenter) / (covHalf * 2.0) + 0.5;
                    float3 covSample = UNITY_SAMPLE_TEX2DARRAY(_CoverArray, float3(saturate(covUV), slice)).rgb;
                    float covRim = (1.0 - smoothstep(0.0, 0.008, abs(covDist))) * 0.25;
                    col = lerp(col, covSample + covRim, covMask);
                }

                // 3. Title & Artist header (BC4 single-channel Red alpha mask)
                float2 titleMin = float2(0.455, 0.835);
                float2 titleMax = float2(0.745, 0.960);
                if (uv.x >= titleMin.x && uv.x <= titleMax.x && uv.y >= titleMin.y && uv.y <= titleMax.y)
                {
                    float2 tUV = (uv - titleMin) / (titleMax - titleMin);
                    float tAlpha = UNITY_SAMPLE_TEX2DARRAY(_TitleArray, float3(tUV, slice)).r;
                    float edgeClean = smoothstep(0.004, 0.016, tUV.x) * smoothstep(0.996, 0.984, tUV.x)
                                    * smoothstep(0.01, 0.03, tUV.y) * smoothstep(0.99, 0.97, tUV.y);
                    float3 textCol = isLight ? float3(0.10, 0.12, 0.16) : float3(1.0, 1.0, 1.0);
                    col = lerp(col, textCol, tAlpha * edgeClean);
                }

                // 4. Animated Audio Equalizer Visualizer
                if (uv.x >= 0.060 && uv.x <= 0.415 && uv.y >= 0.244 && uv.y <= 0.286)
                {
                    float normX = (uv.x - 0.060) / (0.415 - 0.060);
                    float normY = (uv.y - 0.244) / (0.286 - 0.244);
                    float bars = 16.0;
                    float barIdx = floor(normX * bars);
                    float barLocalX = frac(normX * bars);
                    if (barLocalX > 0.22 && barLocalX < 0.78)
                    {
                        float t = _Time.y * 4.2;
                        float h = 0.22 + 0.35 * sin(t + barIdx * 0.92) + 0.25 * sin(t * 1.73 - barIdx * 1.41) + 0.18 * cos(t * 2.3 + barIdx * 0.5);
                        h = saturate(abs(h));
                        float env = 1.0 - abs(barIdx / (bars - 1.0) - 0.5) * 0.75;
                        float barHeight = lerp(0.14, clamp(h * env, 0.18, 0.98), _IsPlaying);
                        float barMask = 1.0 - smoothstep(barHeight - 0.08, barHeight + 0.04, normY);
                        float3 barCol = lerp(accent, fgColor, normY * 0.55);
                        col = lerp(col, barCol, barMask * 0.88);
                    }
                }

                // 5. Progress Bar
                float2 progA = float2((0.060 - 0.5) * ASPECT, 0.214 - 0.5);
                float2 progB = float2((0.415 - 0.5) * ASPECT, 0.214 - 0.5);
                float progDist = sdSegment(p, progA, progB) - 0.0055;
                float progBgMask = 1.0 - smoothstep(-aa, aa, progDist);
                col = lerp(col, isLight ? float3(0.75, 0.78, 0.84) : float3(0.28, 0.31, 0.38), progBgMask * 0.75);

                float clampedProg = saturate(_Progress);
                float2 progCur = lerp(progA, progB, clampedProg);
                float progFillDist = sdSegment(p, progA, progCur) - 0.0055;
                float progFillMask = 1.0 - smoothstep(-aa, aa, progFillDist);
                col = lerp(col, accent, progFillMask);

                float knobDist = length(p - progCur) - 0.012;
                float knobMask = 1.0 - smoothstep(-aa, aa, knobDist);
                col = lerp(col, float3(1.0, 1.0, 1.0), knobMask);
                col += accent * exp(-max(knobDist, 0.0) * 65.0) * 0.45;

                float elapsed = clampedProg * max(1.0, _SongDuration);
                float tElapsed = DrawTimeMMSS(elapsed, uv, float2(0.060, 0.174), float2(0.0075, 0.022));
                float tTotal = DrawTimeMMSS(max(1.0, _SongDuration), uv, float2(0.360, 0.174), float2(0.0075, 0.022));
                col = lerp(col, subFgColor, max(tElapsed, tTotal) * 0.92);

                // 6. Interactive Buttons (8 Core Controls)
                // Button 0: Play / Pause
                {
                    float2 c = float2((0.245 - 0.5) * ASPECT, 0.125 - 0.5);
                    float r = lerp(0.044, 0.049, _Btn0);
                    float d = length(p - c) - r;
                    float m = 1.0 - smoothstep(-aa, aa, d);
                    float3 btnCol = lerp(accent, float3(1.0, 1.0, 1.0), _Btn0 * 0.35);
                    col = lerp(col, btnCol, m);
                    col += accent * exp(-max(d, 0.0) * 28.0) * (0.28 + _Btn0 * 0.45);

                    float2 lp = p - c;
                    float playIcon = 1.0 - smoothstep(-aa, aa, sdEquilateralTriangleRight(lp, 0.024));
                    float pauseL = sdRoundedBox(lp - float2(-0.0085, 0.0), float2(0.0045, 0.015), 0.002);
                    float pauseR = sdRoundedBox(lp - float2(0.0085, 0.0), float2(0.0045, 0.015), 0.002);
                    float pauseIcon = 1.0 - smoothstep(-aa, aa, min(pauseL, pauseR));
                    float iconMask = lerp(playIcon, pauseIcon, smoothstep(0.3, 0.7, _IsPlaying));
                    col = lerp(col, isLight ? float3(1, 1, 1) : float3(0.05, 0.06, 0.10), iconMask * m);
                }

                // Button 1: Prev
                {
                    float2 c = float2((0.145 - 0.5) * ASPECT, 0.125 - 0.5);
                    float d = length(p - c) - 0.032;
                    float m = 1.0 - smoothstep(-aa, aa, d);
                    float3 bg = lerp(isLight ? float3(0.84, 0.87, 0.92) : float3(0.20, 0.23, 0.30), accent, _Btn1 * 0.85);
                    col = lerp(col, bg, m * (0.45 + _Btn1 * 0.45));
                    float2 lp = p - c;
                    float tri = sdEquilateralTriangleRight(float2(-lp.x, lp.y) - float2(-0.003, 0.0), 0.016);
                    float bar = sdRoundedBox(lp - float2(-0.012, 0.0), float2(0.0028, 0.011), 0.001);
                    float icon = 1.0 - smoothstep(-aa, aa, min(tri, bar));
                    col = lerp(col, fgColor, icon);
                }

                // Button 2: Next
                {
                    float2 c = float2((0.345 - 0.5) * ASPECT, 0.125 - 0.5);
                    float d = length(p - c) - 0.032;
                    float m = 1.0 - smoothstep(-aa, aa, d);
                    float3 bg = lerp(isLight ? float3(0.84, 0.87, 0.92) : float3(0.20, 0.23, 0.30), accent, _Btn2 * 0.85);
                    col = lerp(col, bg, m * (0.45 + _Btn2 * 0.45));
                    float2 lp = p - c;
                    float tri = sdEquilateralTriangleRight(lp - float2(-0.003, 0.0), 0.016);
                    float bar = sdRoundedBox(lp - float2(0.012, 0.0), float2(0.0028, 0.011), 0.001);
                    float icon = 1.0 - smoothstep(-aa, aa, min(tri, bar));
                    col = lerp(col, fgColor, icon);
                }

                // Button 5: Loop Mode
                {
                    float2 c = float2((0.068 - 0.5) * ASPECT, 0.125 - 0.5);
                    float active = saturate(_LoopMode + _Btn5);
                    float d = length(p - c) - 0.028;
                    float m = 1.0 - smoothstep(-aa, aa, d);
                    col = lerp(col, lerp(float3(0.20, 0.23, 0.30), accent, active * 0.8), m * (0.35 + active * 0.45));
                    float2 lp = p - c;
                    float ring = abs(sdRoundedBox(lp, float2(0.012, 0.009), 0.005)) - 0.0022;
                    float icon = 1.0 - smoothstep(-aa, aa, ring);
                    col = lerp(col, lerp(subFgColor, float3(1, 1, 1), active), icon);
                }

                // Volume Cluster
                {
                    float2 cM = float2((0.560 - 0.5) * ASPECT, 0.125 - 0.5);
                    float dM = length(p - cM) - 0.028;
                    float mM = 1.0 - smoothstep(-aa, aa, dM);
                    col = lerp(col, lerp(float3(0.20, 0.23, 0.30), accent, _Btn3 * 0.85), mM * (0.40 + _Btn3 * 0.45));
                    float minusIcon = 1.0 - smoothstep(-aa, aa, sdRoundedBox(p - cM, float2(0.010, 0.0024), 0.001));
                    col = lerp(col, fgColor, minusIcon);

                    float2 cP = float2((0.840 - 0.5) * ASPECT, 0.125 - 0.5);
                    float dP = length(p - cP) - 0.028;
                    float mP = 1.0 - smoothstep(-aa, aa, dP);
                    col = lerp(col, lerp(float3(0.20, 0.23, 0.30), accent, _Btn4 * 0.85), mP * (0.40 + _Btn4 * 0.45));
                    float plusH = sdRoundedBox(p - cP, float2(0.010, 0.0024), 0.001);
                    float plusV = sdRoundedBox(p - cP, float2(0.0024, 0.010), 0.001);
                    float plusIcon = 1.0 - smoothstep(-aa, aa, min(plusH, plusV));
                    col = lerp(col, fgColor, plusIcon);

                    float2 vA = float2((0.605 - 0.5) * ASPECT, 0.125 - 0.5);
                    float2 vB = float2((0.795 - 0.5) * ASPECT, 0.125 - 0.5);
                    float vBg = 1.0 - smoothstep(-aa, aa, sdSegment(p, vA, vB) - 0.005);
                    col = lerp(col, isLight ? float3(0.75, 0.78, 0.84) : float3(0.26, 0.29, 0.36), vBg * 0.8);
                    float2 vCur = lerp(vA, vB, saturate(_Volume));
                    float vFill = 1.0 - smoothstep(-aa, aa, sdSegment(p, vA, vCur) - 0.005);
                    col = lerp(col, accent, vFill);
                    float vKnob = 1.0 - smoothstep(-aa, aa, length(p - vCur) - 0.010);
                    col = lerp(col, float3(1, 1, 1), vKnob);
                }

                // Top-Right Status & Pills
                {
                    float2 cL = float2((0.780 - 0.5) * ASPECT, 0.900 - 0.5);
                    float dL = sdRoundedBox(p - cL, float2(0.028, 0.028), 0.012);
                    float mL = 1.0 - smoothstep(-aa, aa, dL);
                    float3 lockBg = lerp(float3(0.14, 0.42, 0.34), float3(0.92, 0.42, 0.22), _LockOthers);
                    col = lerp(col, lockBg, mL * 0.72);
                    float2 lp = p - cL;
                    float body = sdRoundedBox(lp - float2(0.0, -0.005), float2(0.009, 0.007), 0.002);
                    float shackle = abs(length(lp - float2(0.0, 0.005)) - 0.0065) - 0.002;
                    shackle = max(shackle, -(lp.y - 0.003));
                    float lockIcon = 1.0 - smoothstep(-aa, aa, min(body, shackle));
                    col = lerp(col, float3(1, 1, 1), lockIcon);

                    float2 cPl = float2((0.840 - 0.5) * ASPECT, 0.900 - 0.5);
                    float activePl = saturate(_PlaylistOpen + _Btn7);
                    float dPl = sdRoundedBox(p - cPl, float2(0.044, 0.030), 0.014);
                    float mPl = 1.0 - smoothstep(-aa, aa, dPl);
                    col = lerp(col, lerp(float3(0.20, 0.23, 0.30), accent, activePl * 0.9), mPl * (0.50 + activePl * 0.42));
                    float2 pp = p - cPl;
                    float l1 = sdRoundedBox(pp - float2(0.0, 0.0085), float2(0.015, 0.0022), 0.001);
                    float l2 = sdRoundedBox(pp - float2(0.0, 0.0), float2(0.015, 0.0022), 0.001);
                    float l3 = sdRoundedBox(pp - float2(0.0, -0.0085), float2(0.015, 0.0022), 0.001);
                    float plIcon = 1.0 - smoothstep(-aa, aa, min(l1, min(l2, l3)));
                    col = lerp(col, float3(1, 1, 1), plIcon);

                    float2 cPin = float2((0.922 - 0.5) * ASPECT, 0.900 - 0.5);
                    float activePin = saturate(_WorldPin + _Btn6);
                    float dPin = sdRoundedBox(p - cPin, float2(0.044, 0.030), 0.014);
                    float mPin = 1.0 - smoothstep(-aa, aa, dPin);
                    col = lerp(col, lerp(float3(0.20, 0.23, 0.30), accent, activePin * 0.9), mPin * (0.50 + activePin * 0.42));
                    float2 qp = p - cPin;
                    float pinHead = length(qp - float2(0.0, 0.005)) - 0.008;
                    float pinNeedle = sdSegment(qp, float2(0.0, -0.002), float2(0.0, -0.014)) - 0.0022;
                    float pinIcon = 1.0 - smoothstep(-aa, aa, min(pinHead, pinNeedle));
                    col = lerp(col, float3(1, 1, 1), pinIcon);
                }

                // Crisp Outer Rim Highlight tinted by cover theme
                float rimMask = (1.0 - smoothstep(0.0, 0.010, abs(outerDist))) * outerMask;
                float3 rimCol = isCyber ? accent : lerp(float3(0.85, 0.90, 1.0), primaryAccent, 0.55);
                col += rimCol * rimMask * (isCyber ? 0.65 : 0.38);

                return fixed4(col, outerMask * _GlassOpacity * _PanelAlpha);
            }
            ENDCG
        }
    }
}
