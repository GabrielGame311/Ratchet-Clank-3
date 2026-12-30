// The sky of a Ratchet & Clank level: layered shells that follow the camera, drawn before
// everything else. Used by the materials that RCSceneBuilder creates.
//
// Kept outside the Editor folder on purpose; shaders in there are left out of builds.
Shader "RatchetImport/Sky"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Textured ("Textured", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }

        Pass
        {
            Cull Off
            ZWrite On
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            Texture2D _MainTex;
            SamplerState sampler_linear_clamp;
            float _Textured;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 world = mul((float3x3) unity_ObjectToWorld, v.vertex.xyz) + _WorldSpaceCameraPos;
                o.pos = mul(UNITY_MATRIX_VP, float4(world, 1));

                // Pinned just in front of the far plane: everything else covers it, while
                // the scene's own skybox, which is drawn at the far plane, does not.
                #if UNITY_REVERSED_Z
                o.pos.z = o.pos.w * 0.000002;
                #else
                o.pos.z = o.pos.w * 0.999998;
                #endif
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 tex = _MainTex.Sample(sampler_linear_clamp, i.uv);
                #ifndef UNITY_COLORSPACE_GAMMA
                tex.rgb = LinearToGammaSpace(tex.rgb);
                #endif

                // Same mix as the game: plain layers use half the vertex colour.
                float3 rgb = saturate(1.5 * lerp(i.color.rgb * 0.5, tex.rgb, _Textured));
                float alpha = saturate(lerp(1, tex.a, _Textured) * i.color.a * 2);

                #ifndef UNITY_COLORSPACE_GAMMA
                rgb = GammaToLinearSpace(rgb);
                #endif
                return float4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
