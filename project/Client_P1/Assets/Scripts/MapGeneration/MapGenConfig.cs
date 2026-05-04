using System;
using UnityEngine;

namespace AIGameDesign.MapGeneration
{
    [Serializable]
    public class MapGenConfig
    {
        [Header("全局")]
        [InspectorName("随机种子")]
        [Min(1)] public int seed = 42;
        [InspectorName("地图尺寸")]
        [Min(16)] public int mapSize = 256;
        [InspectorName("区块尺寸")]
        [Min(4)] public int chunkSize = 16;

        [Header("阶段 1：噪声")]
        [InspectorName("高度采样频率")]
        [Min(0.0001f)] public float heightScale = 0.02f;
        [InspectorName("高度噪声层数")]
        [Min(1)] public int heightOctaves = 6;
        [InspectorName("高度振幅衰减")]
        [Range(0.01f, 0.99f)] public float heightPersistence = 0.5f;
        [InspectorName("温度采样频率")]
        [Min(0.0001f)] public float tempScale = 0.015f;
        [InspectorName("温度噪声层数")]
        [Min(1)] public int tempOctaves = 4;
        [InspectorName("温度振幅衰减")]
        [Range(0.01f, 0.99f)] public float tempPersistence = 0.45f;
        [InspectorName("湿度采样频率")]
        [Min(0.0001f)] public float humidScale = 0.018f;
        [InspectorName("湿度噪声层数")]
        [Min(1)] public int humidOctaves = 4;
        [InspectorName("湿度振幅衰减")]
        [Range(0.01f, 0.99f)] public float humidPersistence = 0.5f;
        [InspectorName("边缘衰减宽度")]
        [Range(0, 128)] public int edgeDampWidth = 8;
        [InspectorName("海平面高度")]
        [Range(0f, 1f)] public float seaLevel = 0.35f;

        [Header("阶段 2：群系")]
        [InspectorName("邻域平滑次数")]
        [Range(0, 8)] public int consistencyPasses = 2;
        [InspectorName("群系比例")]
        public BiomeRatio[] biomeRatios =
        {
            new BiomeRatio(BiomeType.Grassland, 0.50f),
            new BiomeRatio(BiomeType.Water, 0.20f),
            new BiomeRatio(BiomeType.Forest, 0.10f),
            new BiomeRatio(BiomeType.Mountain, 0.08f),
            new BiomeRatio(BiomeType.Desert, 0.05f),
            new BiomeRatio(BiomeType.Swamp, 0.04f),
            new BiomeRatio(BiomeType.MineZone, 0.03f),
        };

        [Header("阶段 3：区块保底")]
        [InspectorName("区块规则")]
        public ChunkRule[] chunkRules =
        {
            new ChunkRule(BiomeType.Grassland, new Guarantee(POIType.MonsterCamp, 1), new Guarantee(POIType.BerryBush, 3)),
            new ChunkRule(BiomeType.Forest, new Guarantee(POIType.MonsterCamp, 2), new Guarantee(POIType.BerryBush, 5)),
            new ChunkRule(BiomeType.MineZone, new Guarantee(POIType.MonsterCamp, 1), new Guarantee(POIType.OreVein, 4)),
            new ChunkRule(BiomeType.Desert, new Guarantee(POIType.Cactus, 6)),
            new ChunkRule(BiomeType.Water, new Guarantee(POIType.ShoalCrossing, 1)),
            new ChunkRule(BiomeType.Mountain, new Guarantee(POIType.MineEntrance, 1)),
        };

        [Header("阶段 4：点位放置")]
        [InspectorName("默认点位最小间距")]
        [Min(0.5f)] public float defaultPoiMinDistance = 2f;
        [InspectorName("泊松每点尝试次数")]
        [Min(1)] public int poissonK = 30;
        [InspectorName("点位间距表")]
        public POISpacing[] poiSpacings =
        {
            new POISpacing(POIType.BerryBush, 2f),
            new POISpacing(POIType.Cactus, 2f),
            new POISpacing(POIType.OreVein, 4f),
            new POISpacing(POIType.MineEntrance, 6f),
            new POISpacing(POIType.ShoalCrossing, 6f),
            new POISpacing(POIType.MonsterCamp, 8f),
        };

        public float GetMinDistance(POIType poiType)
        {
            if (poiSpacings != null)
            {
                for (var i = 0; i < poiSpacings.Length; i++)
                {
                    if (poiSpacings[i].poiType == poiType)
                    {
                        return Mathf.Max(0.5f, poiSpacings[i].minDistance);
                    }
                }
            }

            return Mathf.Max(0.5f, defaultPoiMinDistance);
        }

        public void Normalize()
        {
            mapSize = Mathf.Max(16, mapSize);
            chunkSize = Mathf.Clamp(chunkSize, 4, mapSize);

            if (mapSize % chunkSize != 0)
            {
                mapSize = Mathf.CeilToInt(mapSize / (float)chunkSize) * chunkSize;
            }
        }
    }

    [Serializable]
    public struct BiomeRatio
    {
        [InspectorName("群系")]
        public BiomeType biome;
        [InspectorName("比例")]
        [Range(0f, 1f)] public float ratio;

        public BiomeRatio(BiomeType biome, float ratio)
        {
            this.biome = biome;
            this.ratio = ratio;
        }
    }

    [Serializable]
    public struct Guarantee
    {
        [InspectorName("点位类型")]
        public POIType poiType;
        [InspectorName("最少数量")]
        [Min(0)] public int minCount;

        public Guarantee(POIType poiType, int minCount)
        {
            this.poiType = poiType;
            this.minCount = minCount;
        }
    }

    [Serializable]
    public struct ChunkRule
    {
        [InspectorName("主导群系")]
        public BiomeType biome;
        [InspectorName("保底内容")]
        public Guarantee[] guarantees;

        public ChunkRule(BiomeType biome, params Guarantee[] guarantees)
        {
            this.biome = biome;
            this.guarantees = guarantees;
        }
    }

    [Serializable]
    public struct POISpacing
    {
        [InspectorName("点位类型")]
        public POIType poiType;
        [InspectorName("最小间距")]
        [Min(0.5f)] public float minDistance;

        public POISpacing(POIType poiType, float minDistance)
        {
            this.poiType = poiType;
            this.minDistance = minDistance;
        }
    }
}
