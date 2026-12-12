Shader "JunkRace/WorldGroundBase"
{
    Properties
    {
        _TerrainHolesTexture ("Holes", 2D) = "white" {}
        _MainTex ("Ground", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _MetallicTex ("Metallic", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue"="Geometry-100" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "TerrainCompatible"="True" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #define TERRAIN_SPLAT_BASEPASS 1
            #include_with_pragmas "WorldGround.hlsl"
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Terrain/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Terrain/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Terrain/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Terrain/Lit/SceneSelectionPass"
        UsePass "Universal Render Pipeline/Terrain/Lit/Meta"
        UsePass "Hidden/Nature/Terrain/Utilities/PICKING"
    }
}
