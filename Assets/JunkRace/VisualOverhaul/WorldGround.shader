Shader "JunkRace/WorldGround"
{
    Properties
    {
        _TerrainHolesTexture ("Holes", 2D) = "white" {}
        _MainTex ("Ground", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _Control ("Layer weights", 2D) = "red" {}
        _EnableInstancedPerPixelNormal ("Terrain normals", Float) = 1
        _Splat0 ("Ground 0", 2D) = "grey" {}
        _Metallic0 ("Metal 0", Float) = 0
        _Smoothness0 ("Gloss 0", Float) = 0
        _Splat1 ("Ground 1", 2D) = "grey" {}
        _Metallic1 ("Metal 1", Float) = 0
        _Smoothness1 ("Gloss 1", Float) = 0
        _Splat2 ("Ground 2", 2D) = "grey" {}
        _Metallic2 ("Metal 2", Float) = 0
        _Smoothness2 ("Gloss 2", Float) = 0
        _Splat3 ("Ground 3", 2D) = "grey" {}
        _Metallic3 ("Metal 3", Float) = 0
        _Smoothness3 ("Gloss 3", Float) = 0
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
    Dependency "AddPassShader" = "JunkRace/WorldGroundAdd"
    Dependency "BaseMapShader" = "JunkRace/WorldGroundBase"
    Dependency "BaseMapGenShader" = "Hidden/Universal Render Pipeline/Terrain/Lit (Basemap Gen)"
}
