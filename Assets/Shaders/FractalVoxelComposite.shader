Shader "Hidden/FractalVoxelComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "FractalVoxelComposite"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_VoxelColorTex);
            TEXTURE2D(_VoxelDepthTex);

            struct Attributes
            {
                uint vertexID : SV_VertexID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            struct FragOutput
            {
                half4 color : SV_Target;
                float depth : SV_Depth;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                return output;
            }

            FragOutput Frag(Varyings input)
            {
                uint texW, texH;
                _VoxelColorTex.GetDimensions(texW, texH);

                int2 pixelCoord = int2(input.positionCS.xy);
#if UNITY_UV_STARTS_AT_TOP
                // When rendering directly to non-flipped backbuffer (_ProjectionParams.x > 0),
                // positionCS.y = 0 is top of screen while _VoxelColorTex y = 0 is bottom.
                if (_ProjectionParams.x > 0.0)
                {
                    pixelCoord.y = (int)texH - 1 - pixelCoord.y;
                }
#endif
                pixelCoord = clamp(pixelCoord, int2(0, 0), int2((int)texW - 1, (int)texH - 1));

                float4 col = LOAD_TEXTURE2D(_VoxelColorTex, pixelCoord);
                if (col.a < 0.5)
                    discard;

                FragOutput output;
                output.color = half4(col.rgb, 1.0h);
                output.depth = LOAD_TEXTURE2D(_VoxelDepthTex, pixelCoord).r;
                return output;
            }
            ENDHLSL
        }
    }
}