#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace AIGameDesign.MapGeneration.Editor
{
    public static class MapGenerationConfigEditorGUI
    {
        private static readonly string[] BiomeLabels =
        {
            "草地",
            "水域",
            "森林",
            "山地",
            "沙漠",
            "沼泽",
            "矿区"
        };

        private static readonly string[] PoiLabels =
        {
            "怪物营地",
            "浆果丛",
            "矿脉",
            "仙人掌",
            "浅滩渡口",
            "矿洞入口"
        };

        public static bool DrawConfig(MapGenConfig config)
        {
            if (config == null)
            {
                return false;
            }

            EditorGUI.BeginChangeCheck();

            DrawSection("全局");
            config.seed = EditorGUILayout.IntField("随机种子", config.seed);
            config.mapSize = EditorGUILayout.IntField("地图尺寸", config.mapSize);
            config.chunkSize = EditorGUILayout.IntField("区块尺寸", config.chunkSize);

            DrawSection("阶段 1：噪声");
            config.heightScale = EditorGUILayout.FloatField("高度采样频率", config.heightScale);
            config.heightOctaves = EditorGUILayout.IntField("高度噪声层数", config.heightOctaves);
            config.heightPersistence = EditorGUILayout.Slider("高度振幅衰减", config.heightPersistence, 0.01f, 0.99f);
            config.tempScale = EditorGUILayout.FloatField("温度采样频率", config.tempScale);
            config.tempOctaves = EditorGUILayout.IntField("温度噪声层数", config.tempOctaves);
            config.tempPersistence = EditorGUILayout.Slider("温度振幅衰减", config.tempPersistence, 0.01f, 0.99f);
            config.humidScale = EditorGUILayout.FloatField("湿度采样频率", config.humidScale);
            config.humidOctaves = EditorGUILayout.IntField("湿度噪声层数", config.humidOctaves);
            config.humidPersistence = EditorGUILayout.Slider("湿度振幅衰减", config.humidPersistence, 0.01f, 0.99f);
            config.edgeDampWidth = EditorGUILayout.IntSlider("边缘衰减宽度", config.edgeDampWidth, 0, 128);
            config.seaLevel = EditorGUILayout.Slider("海平面高度", config.seaLevel, 0f, 1f);

            DrawSection("阶段 2：群系");
            config.consistencyPasses = EditorGUILayout.IntSlider("邻域平滑次数", config.consistencyPasses, 0, 8);
            DrawBiomeRatios(config);

            DrawSection("阶段 3：区块保底");
            DrawChunkRules(config);

            DrawSection("阶段 4：点位放置");
            config.defaultPoiMinDistance = Mathf.Max(0.5f, EditorGUILayout.FloatField("默认点位最小间距", config.defaultPoiMinDistance));
            config.poissonK = Mathf.Max(1, EditorGUILayout.IntField("泊松每点尝试次数", config.poissonK));
            DrawPoiSpacings(config);

            return EditorGUI.EndChangeCheck();
        }

        private static void DrawSection(string label)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        }

        private static void DrawBiomeRatios(MapGenConfig config)
        {
            if (config.biomeRatios == null)
            {
                config.biomeRatios = Array.Empty<BiomeRatio>();
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("群系比例", EditorStyles.boldLabel);
                for (var i = 0; i < config.biomeRatios.Length; i++)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField($"第 {i + 1} 项", EditorStyles.boldLabel);
                            if (GUILayout.Button("删除", GUILayout.Width(52f)))
                            {
                                RemoveAt(ref config.biomeRatios, i);
                                break;
                            }
                        }

                        var item = config.biomeRatios[i];
                        item.biome = DrawBiomePopup("群系", item.biome);
                        item.ratio = EditorGUILayout.Slider("比例", item.ratio, 0f, 1f);
                        config.biomeRatios[i] = item;
                    }
                }

                if (GUILayout.Button("添加群系比例"))
                {
                    Add(ref config.biomeRatios, new BiomeRatio(BiomeType.Grassland, 0.1f));
                }
            }
        }

        private static void DrawChunkRules(MapGenConfig config)
        {
            if (config.chunkRules == null)
            {
                config.chunkRules = Array.Empty<ChunkRule>();
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("区块规则", EditorStyles.boldLabel);
                for (var i = 0; i < config.chunkRules.Length; i++)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.LabelField($"第 {i + 1} 条规则", EditorStyles.boldLabel);
                            if (GUILayout.Button("删除", GUILayout.Width(52f)))
                            {
                                RemoveAt(ref config.chunkRules, i);
                                break;
                            }
                        }

                        var rule = config.chunkRules[i];
                        rule.biome = DrawBiomePopup("主导群系", rule.biome);
                        if (rule.guarantees == null)
                        {
                            rule.guarantees = Array.Empty<Guarantee>();
                        }
                        DrawGuarantees(ref rule.guarantees);
                        config.chunkRules[i] = rule;
                    }
                }

                if (GUILayout.Button("添加区块规则"))
                {
                    Add(ref config.chunkRules, new ChunkRule(BiomeType.Grassland));
                }
            }
        }

        private static void DrawGuarantees(ref Guarantee[] guarantees)
        {
            if (guarantees == null)
            {
                guarantees = Array.Empty<Guarantee>();
            }
            EditorGUILayout.LabelField("保底内容", EditorStyles.miniBoldLabel);

            for (var i = 0; i < guarantees.Length; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var item = guarantees[i];
                    item.poiType = DrawPoiPopup("类型", item.poiType);
                    item.minCount = Mathf.Max(0, EditorGUILayout.IntField("数量", item.minCount, GUILayout.Width(96f)));
                    guarantees[i] = item;

                    if (GUILayout.Button("删除", GUILayout.Width(52f)))
                    {
                        RemoveAt(ref guarantees, i);
                        break;
                    }
                }
            }

            if (GUILayout.Button("添加保底内容"))
            {
                Add(ref guarantees, new Guarantee(POIType.MonsterCamp, 1));
            }
        }

        private static void DrawPoiSpacings(MapGenConfig config)
        {
            if (config.poiSpacings == null)
            {
                config.poiSpacings = Array.Empty<POISpacing>();
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("点位间距表", EditorStyles.boldLabel);
                for (var i = 0; i < config.poiSpacings.Length; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var item = config.poiSpacings[i];
                        item.poiType = DrawPoiPopup("类型", item.poiType);
                        item.minDistance = Mathf.Max(0.5f, EditorGUILayout.FloatField("间距", item.minDistance, GUILayout.Width(112f)));
                        config.poiSpacings[i] = item;

                        if (GUILayout.Button("删除", GUILayout.Width(52f)))
                        {
                            RemoveAt(ref config.poiSpacings, i);
                            break;
                        }
                    }
                }

                if (GUILayout.Button("添加点位间距"))
                {
                    Add(ref config.poiSpacings, new POISpacing(POIType.MonsterCamp, 8f));
                }
            }
        }

        private static BiomeType DrawBiomePopup(string label, BiomeType value)
        {
            var index = Mathf.Clamp((int)value, 0, BiomeLabels.Length - 1);
            return (BiomeType)EditorGUILayout.Popup(label, index, BiomeLabels);
        }

        private static POIType DrawPoiPopup(string label, POIType value)
        {
            var index = Mathf.Clamp((int)value, 0, PoiLabels.Length - 1);
            return (POIType)EditorGUILayout.Popup(label, index, PoiLabels);
        }

        private static void Add<T>(ref T[] array, T item)
        {
            var oldLength = array?.Length ?? 0;
            Array.Resize(ref array, oldLength + 1);
            array[oldLength] = item;
        }

        private static void RemoveAt<T>(ref T[] array, int index)
        {
            if (array == null || index < 0 || index >= array.Length)
            {
                return;
            }

            for (var i = index; i < array.Length - 1; i++)
            {
                array[i] = array[i + 1];
            }

            Array.Resize(ref array, array.Length - 1);
        }
    }
}
#endif
