using System;
using System.Collections.Generic;
using UnityEngine;

namespace AIGameDesign.MapGeneration
{
    public enum BiomeType
    {
        [InspectorName("草地")]
        Grassland,
        [InspectorName("水域")]
        Water,
        [InspectorName("森林")]
        Forest,
        [InspectorName("山地")]
        Mountain,
        [InspectorName("沙漠")]
        Desert,
        [InspectorName("沼泽")]
        Swamp,
        [InspectorName("矿区")]
        MineZone
    }

    public enum POIType
    {
        [InspectorName("怪物营地")]
        MonsterCamp,
        [InspectorName("浆果丛")]
        BerryBush,
        [InspectorName("矿脉")]
        OreVein,
        [InspectorName("仙人掌")]
        Cactus,
        [InspectorName("浅滩渡口")]
        ShoalCrossing,
        [InspectorName("矿洞入口")]
        MineEntrance
    }

    public enum POIStatus
    {
        [InspectorName("等待放置")]
        PendingPlacement,
        [InspectorName("已放置")]
        Placed,
        [InspectorName("兜底放置")]
        PlacedFallback
    }

    [Serializable]
    public struct TileMeta
    {
        public float elevation;
        public float temperature;
        public float humidity;
    }

    [Serializable]
    public class Chunk
    {
        public int cx;
        public int cy;
        public BiomeType dominantBiome;
        public int[] biomeHistogram;
        public Guarantee[] guarantees;

        public Chunk(int cx, int cy, BiomeType dominantBiome, int[] biomeHistogram, Guarantee[] guarantees)
        {
            this.cx = cx;
            this.cy = cy;
            this.dominantBiome = dominantBiome;
            this.biomeHistogram = biomeHistogram;
            this.guarantees = guarantees ?? Array.Empty<Guarantee>();
        }
    }

    [Serializable]
    public class POI
    {
        public POIType poiType;
        public int cx;
        public int cy;
        public int anchorX;
        public int anchorY;
        public POIStatus status;
        public int finalX;
        public int finalY;
    }

    public class MapData
    {
        public int mapSize;
        public int chunkSize;
        public TileMeta[,] tileMetas;
        public BiomeType[,] tileBiomes;
        public Chunk[,] chunks;
        public List<POI> pois = new List<POI>();
        public MapGenConfig config;
    }
}
