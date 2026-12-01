Shader "AvatarMusicPlayer/Frame"
{
    Properties
    {
        _ThemePreset ("Theme Preset", Float) = 0
        _ThemeTintStrength ("Cover Theme Tint Strength", Range(0, 1)) = 0.48
        _AccentColor ("Accent Color", Color) = (0.35, 0.72, 1.0, 1.0)
        _PanelAlpha ("Panel Global Alpha", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags { "Queue"="Transparent-1" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite On
        Cull Back

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _ThemePreset;
            float _ThemeTintStrength;
            float4 _AccentColor;
            float _PanelAlpha;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDir = normalize(_WorldSpaceCameraPos - worldPos);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 N = normalize(i.worldNormal);
                float3 V = normalize(i.viewDir);
                float fresnel = pow(1.0 - saturate(abs(dot(N, V))), 2.6);

                bool isLight = (_ThemePreset > 0.5 && _ThemePreset < 1.5);
                bool isCyber = (_ThemePreset >= 1.5);
                float tintAmt = saturate(_ThemeTintStrength);

                float3 secondaryAccent = saturate(_AccentColor.gbr * 0.85 + float3(0.15, 0.10, 0.22));
                float3 baseCol = isLight
                    ? lerp(float3(0.84, 0.87, 0.92), lerp(float3(0.88, 0.90, 0.94), _AccentColor.rgb, 0.20), tintAmt)
                    : (isCyber
                        ? lerp(float3(0.05, 0.04, 0.12), _AccentColor.rgb * 0.20, tintAmt)
                        : lerp(float3(0.07, 0.08, 0.12), _AccentColor.rgb * 0.18 + float3(0.04, 0.045, 0.07), tintAmt));

                float3 rimCol = isCyber
                    ? lerp(_AccentColor.rgb, secondaryAccent, i.uv.x)
                    : lerp(float3(0.68, 0.74, 0.86), _AccentColor.rgb, 0.65);

                float3 col = baseCol + rimCol * fresnel * (isCyber ? 0.85 : 0.42);
                return fixed4(col, 0.94 * _PanelAlpha);
            }
            ENDCG
        }
    }
}
