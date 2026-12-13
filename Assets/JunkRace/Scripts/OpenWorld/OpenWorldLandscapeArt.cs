using UnityEngine;

namespace JunkRace
{
    public sealed class OpenWorldLandscapeArt : ScriptableObject
    {
        public Texture2D[] Grounds;
        public Texture2D[] Roads;
        public Texture2D Yard;
        public Texture2D YardRoad;
        public GameObject YardFence;
        public GameObject YardArch;
        public GameObject FinishArch;
        public GameObject[] Forest;
        public GameObject[] Snow;
        public GameObject[] Desert;
        public GameObject[] Mountains;
        public GameObject[] SnowMountains;
        public Shader SurfaceShader;
        public Shader BenchmarkRoadShader;
        public Shader AlpineShader;
        public Shader AlpineLakeShader;
        public Shader BenchmarkWaterShader;
        public GameObject BenchmarkPine;
        public GameObject BenchmarkBoulder;
        public Shader LitShader;
        public Shader TerrainShader;
        public Material SkyPanorama;
        [Min(1f)] public float DayCycleMinutes = 30f;

        public GameObject Hangar;
        public GameObject HaulingCart;
        public GameObject BridgeSpan;
        public GameObject BridgeTrestle;
        public GameObject BridgeApproach;
        public GameObject BridgeGuardrail;
        public GameObject BridgeEndPost;
        public GameObject RiverStones;
        public GameObject WinterRiverStones;
        public GameObject Boulder;
        public GameObject Cliff;
        public GameObject DesertRock;
        public GameObject DesertCliff;
        public GameObject DesertWash;
        public GameObject WoodenJumpRamp;
        public GameObject DesertJumpRamp;
        public GameObject WinterBoulder;
        public GameObject WinterCliff;
        public GameObject[] ForestFloor;
        public GameObject ForesterShelter;
    }
}
