// The shine on Ratchet & Clank's metal: a picture looked up by which way the surface faces
// the camera, added on top of the painted surface underneath. Used by the chrome materials
// that the Moby Importer creates.
Shader "RatchetImport/Chrome"
{
    Properties
    {
        _MainTex ("Reflection", 2D) = "black" {}
        _Strength ("Strength", Range(0, 2)) = 1
    }

    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend SrcAlpha One
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            Texture2D _MainTex;
            SamplerState sampler_linear_clamp;
            float _Strength;

            // Filled in by the Universal Render Pipeline.
            float4 _MainLightPosition;
            float4 _MainLightColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 normal = normalize(i.normal);
                float2 uv = 0.5 + 0.5 * mul((float3x3) UNITY_MATRIX_V, normal).xy;

                float4 color = _MainTex.Sample(sampler_linear_clamp, uv);
                color.rgb *= max(0, ShadeSH9(float4(normal, 1))) + saturate(dot(normal, _MainLightPosition.xyz)) * _MainLightColor.rgb;
                color.rgb *= _Strength;

                // Added light fades to nothing in fog instead of to the fog's colour.
                UNITY_APPLY_FOG_COLOR(i.fogCoord, color, float4(0, 0, 0, 0));
                return color;
            }
            ENDHLSL
        }
    }
}
