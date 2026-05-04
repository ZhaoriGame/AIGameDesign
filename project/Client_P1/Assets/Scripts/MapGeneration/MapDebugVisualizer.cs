using System.Collections.Generic;
using UnityEngine;

namespace AIGameDesign.MapGeneration
{
    public static class MapDebugVisualizer
    {
        private static readonly Dictionary<BiomeType, Color> BiomeColors = new Dictionary<BiomeType, Color>
        {
            { BiomeType.Grassland, new Color(0.36f, 0.68f, 0.31f) },
            { BiomeType.Water, new Color(0.12f, 0.38f, 0.78f) },
            { BiomeType.Forest, new Color(0.08f, 0.34f, 0.18f) },
            { BiomeType.Mountain, new Color(0.52f, 0.52f, 0.50f) },
            { BiomeType.Desert, new Color(0.86f, 0.70f, 0.36f) },
            { BiomeType.Swamp, new Color(0.28f, 0.36f, 0.22f) },
            { BiomeType.MineZone, new Color(0.36f, 0.30f, 0.42f) },
        };

        private static readonly Dictionary<POIType, Color> PoiColors = new Dictionary<POIType, Color>
        {
            { POIType.MonsterCamp, Color.red },
            { POIType.BerryBush, new Color(0.9f, 0.1f, 0.75f) },
            { POIType.OreVein, Color.white },
            { POIType.Cactus, new Color(0.2f, 0.9f, 0.35f) },
            { POIType.ShoalCrossing, Color.cyan },
            { POIType.MineEntrance, Color.black },
        };

        public static Texture2D RenderElevationMap(TileMeta[,] metas, int size)
        {
            var texture = CreateTexture(size);
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var v = metas[x, y].elevation;
                    texture.SetPixel(x, y, Color.Lerp(new Color(0.05f, 0.12f, 0.25f), Color.white, v));
                }
            }

            texture.Apply();
            return texture;
        }

        public static Texture2D RenderBiomeMap(BiomeType[,] biomes, int size)
        {
            var texture = CreateTexture(size);
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    texture.SetPixel(x, y, BiomeColors[biomes[x, y]]);
                }
            }

            texture.Apply();
            return texture;
        }

        public static Texture2D RenderChunkOverlay(BiomeType[,] biomes, Chunk[,] chunks, List<POI> pois, int size, int chunkSize)
        {
            var texture = RenderBiomeMap(biomes, size);

            for (var i = 0; i <= size; i += chunkSize)
            {
                DrawLine(texture, i, 0, i, size - 1, Color.black);
                DrawLine(texture, 0, i, size - 1, i, Color.black);
            }

            for (var i = 0; i < pois.Count; i++)
            {
                var poi = pois[i];
                var color = PoiColors.TryGetValue(poi.poiType, out var poiColor) ? poiColor : Color.magenta;
                if (poi.status == POIStatus.PlacedFallback)
                {
                    color = Color.Lerp(color, Color.black, 0.45f);
                }

                DrawCross(texture, poi.finalX, poi.finalY, 2, color);
            }

            texture.Apply();
            return texture;
        }

        private static Texture2D CreateTexture(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "地图生成调试"
            };
            return texture;
        }

        private static void DrawCross(Texture2D texture, int x, int y, int radius, Color color)
        {
            DrawLine(texture, x - radius, y, x + radius, y, color);
            DrawLine(texture, x, y - radius, x, y + radius, color);
        }

        private static void DrawLine(Texture2D texture, int x0, int y0, int x1, int y1, Color color)
        {
            x0 = Mathf.Clamp(x0, 0, texture.width - 1);
            x1 = Mathf.Clamp(x1, 0, texture.width - 1);
            y0 = Mathf.Clamp(y0, 0, texture.height - 1);
            y1 = Mathf.Clamp(y1, 0, texture.height - 1);

            var dx = Mathf.Abs(x1 - x0);
            var sx = x0 < x1 ? 1 : -1;
            var dy = -Mathf.Abs(y1 - y0);
            var sy = y0 < y1 ? 1 : -1;
            var error = dx + dy;

            while (true)
            {
                texture.SetPixel(x0, y0, color);
                if (x0 == x1 && y0 == y1)
                {
                    break;
                }

                var e2 = 2 * error;
                if (e2 >= dy)
                {
                    error += dy;
                    x0 += sx;
                }

                if (e2 <= dx)
                {
                    error += dx;
                    y0 += sy;
                }
            }
        }
    }
}
