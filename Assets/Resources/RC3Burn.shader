// Kroppen brinner i sin egen form och tonar ut. Med _Heat 0 tonar den bara ut. Ligger i Resources så att den följer med i bygget.
Shader "Ratchet/RC3Burn"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Heat ("Heat", Range(0, 1)) = 0
        _Fade ("Fade", Range(0, 1)) = 1
        _Size ("Flame size", Float) = 1
        _Dark ("Dark", Vector) = (0.85, 0.13, 0.01, 0)
        _Middle ("Middle", Vector) = (1.25, 0.5, 0.06, 0)
        _Hot ("Hot", Vector) = (1.5, 1.15, 0.45, 0)
        _Solid ("Solid", Range(0, 1)) = 0.55
        _Shows ("Body shows", Range(0, 1)) = 0.25
        _Lick ("Lick", Float) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        // Djupet först, så att insidan inte syns genom kroppen när den tonar ut
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZWrite On
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _Color;
            float _Heat, _Fade, _Size, _Solid, _Shows, _Lick;
            float4 _Dark, _Middle, _Hot;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
                float3 normal : TEXCOORD2;
            };

            float hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float noise(float3 x)
            {
                float3 i = floor(x), f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1, 0, 0)), f.x), lerp(hash(i + float3(0, 1, 0)), hash(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0, 0, 1)), hash(i + float3(1, 0, 1)), f.x), lerp(hash(i + float3(0, 1, 1)), hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float flames(float3 world)
            {
                float3 p = world * (3.2 / _Size) - float3(0, _Time.y * 3.4, 0);
                return noise(p) * 0.65 + noise(p * 2.3) * 0.35;
            }

            v2f vert(appdata_base v)
            {
                v2f o;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                // Lågorna slickar utanpå kroppen
                o.world += (o.normal * 0.05 + float3(0, 0.12, 0)) * flames(o.world) * _Heat * _Size * _Lick;
                o.pos = mul(UNITY_MATRIX_VP, float4(o.world, 1));
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float n = flames(i.world);
                float3 view = normalize(_WorldSpaceCameraPos - i.world), normal = normalize(i.normal);
                float rim = 1 - abs(dot(view, normal));
                float light = 0.55 + 0.45 * saturate(dot(normal, normalize(float3(0.3, 1, 0.2))) * 0.5 + 0.5);
                float3 body = tex2D(_MainTex, i.uv).rgb * _Color.rgb * light;
                float hot = saturate(n * 1.25 + rim * 0.35 - 0.1);
                float3 fire = lerp(_Dark.rgb, lerp(_Middle.rgb, _Hot.rgb, saturate(hot * 2 - 1)), saturate(hot * 2));
                float3 color = lerp(body, fire + body * _Shows, _Heat);
                // Brinner upp i fläckar samtidigt som allt tonar ut
                float left = saturate((_Fade * 1.35 - n * 0.35 * _Heat) / max(0.05, 1.35 - 0.35 * _Heat)) ;
                left = saturate(left * (1 + 0.35 * _Heat));
                clip(left - 0.004);
                return float4(color * left, left * lerp(1, _Solid, _Heat));
            }
            ENDHLSL
        }
    }
}
