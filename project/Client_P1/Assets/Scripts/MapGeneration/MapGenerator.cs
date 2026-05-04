using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace AIGameDesign.MapGeneration
{
    public static class MapGenerator
    {
        private struct SortKey
        {
            public int x;
            public int y;
            public float key;
        }

        private struct GridPoint
        {
            public bool occupied;
            public Vector2 point;

            public GridPoint(Vector2 point)
            {
                occupied = true;
                this.point = point;
            }
        }

        public static MapData Generate(MapGenConfig sourceConfig)
        {
            var config = sourceConfig ?? new MapGenConfig();
            config.Normalize();

            var data = new MapData
            {
                config = config,
                mapSize = config.mapSize,
                chunkSize = config.chunkSize
            };

            data.tileMetas = GenerateNoise(config);
            data.tileBiomes = AssignBiomes(data.tileMetas, config);
            data.tileBiomes = ApplyNeighborhoodConsistency(data.tileBiomes, config.mapSize, config.consistencyPasses);
            data.chunks = PartitionChunks(data.tileBiomes, config);
            data.pois = ApplyGuarantees(data.chunks, data.tileBiomes, config);
            PlacePOIs(data.pois, data.chunks, data.tileBiomes, config);
            return data;
        }

        private static TileMeta[,] GenerateNoise(MapGenConfig config)
        {
            var result = new TileMeta[config.mapSize, config.mapSize];

            for (var y = 0; y < config.mapSize; y++)
            {
                for (var x = 0; x < config.mapSize; x++)
                {
                    var elevation = FractalNoise(x, y, config.seed, config.heightScale, config.heightOctaves, config.heightPersistence);
                    elevation = EdgeDamp(elevation, x, y, config);

                    result[x, y] = new TileMeta
                    {
                        elevation = elevation,
                        temperature = FractalNoise(x, y, config.seed + 10000, config.tempScale, config.tempOctaves, config.tempPersistence),
                        humidity = FractalNoise(x, y, config.seed + 20000, config.humidScale, config.humidOctaves, config.humidPersistence)
                    };
                }
            }

            return result;
        }

        private static float FractalNoise(int x, int y, int seed, float scale, int octaves, float persistence)
        {
            var value = 0f;
            var amplitude = 1f;
            var frequency = scale;
            var maxAmplitude = 0f;
            var offset = SeedOffset(seed);

            for (var i = 0; i < octaves; i++)
            {
                var sampleX = x * frequency + offset.x + i * 37.719f;
                var sampleY = y * frequency + offset.y + i * 19.371f;
                value += Mathf.PerlinNoise(sampleX, sampleY) * amplitude;
                maxAmplitude += amplitude;
                amplitude *= persistence;
                frequency *= 2f;
            }

            return maxAmplitude > 0f ? Mathf.Clamp01(value / maxAmplitude) : 0f;
        }

        private static Vector2 SeedOffset(int seed)
        {
            var random = new Random(seed);
            return new Vector2(random.Next(-100000, 100000), random.Next(-100000, 100000));
        }

        private static float EdgeDamp(float value, int x, int y, MapGenConfig config)
        {
            if (config.edgeDampWidth <= 0)
            {
                return value;
            }

            var distToEdge = Mathf.Min(x, y, config.mapSize - 1 - x, config.mapSize - 1 - y);
            if (distToEdge >= config.edgeDampWidth)
            {
                return value;
            }

            var t = Mathf.Clamp01(distToEdge / (float)config.edgeDampWidth);
            return Mathf.Lerp(config.seaLevel, value, t);
        }

        private static BiomeType[,] AssignBiomes(TileMeta[,] metas, MapGenConfig config)
        {
            var size = config.mapSize;
            var total = size * size;
            var keys = new SortKey[total];
            var index = 0;

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var meta = metas[x, y];
                    keys[index++] = new SortKey
                    {
                        x = x,
                        y = y,
                        key = meta.elevation * 0.5f + meta.temperature * 0.3f + meta.humidity * 0.2f
                    };
                }
            }

            Array.Sort(keys, (a, b) => a.key.CompareTo(b.key));

            var biomes = new BiomeType[size, size];
            var cursor = 0;
            var ratios = config.biomeRatios ?? Array.Empty<BiomeRatio>();

            for (var i = 0; i < ratios.Length; i++)
            {
                var count = i == ratios.Length - 1 ? total - cursor : Mathf.RoundToInt(total * Mathf.Max(0f, ratios[i].ratio));
                count = Mathf.Clamp(count, 0, total - cursor);

                for (var n = 0; n < count; n++)
                {
                    var item = keys[cursor++];
                    biomes[item.x, item.y] = ratios[i].biome;
                }
            }

            while (cursor < total)
            {
                var item = keys[cursor++];
                biomes[item.x, item.y] = BiomeType.Grassland;
            }

            return biomes;
        }

        private static BiomeType[,] ApplyNeighborhoodConsistency(BiomeType[,] source, int size, int passes)
        {
            var current = source;
            var biomeCount = Enum.GetValues(typeof(BiomeType)).Length;

            for (var pass = 0; pass < passes; pass++)
            {
                var next = (BiomeType[,])current.Clone();

                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        var counts = new int[biomeCount];
                        var own = current[x, y];
                        var ownNeighborCount = 0;

                        for (var oy = -1; oy <= 1; oy++)
                        {
                            for (var ox = -1; ox <= 1; ox++)
                            {
                                if (ox == 0 && oy == 0)
                                {
                                    continue;
                                }

                                var nx = x + ox;
                                var ny = y + oy;
                                if (nx < 0 || nx >= size || ny < 0 || ny >= size)
                                {
                                    continue;
                                }

                                var biome = current[nx, ny];
                                counts[(int)biome]++;
                                if (biome == own)
                                {
                                    ownNeighborCount++;
                                }
                            }
                        }

                        if (ownNeighborCount <= 1)
                        {
                            next[x, y] = MostCommonBiome(counts);
                        }
                    }
                }

                current = next;
            }

            return current;
        }

        private static BiomeType MostCommonBiome(int[] counts)
        {
            var bestIndex = 0;
            var bestCount = counts[0];
            for (var i = 1; i < counts.Length; i++)
            {
                if (counts[i] > bestCount)
                {
                    bestIndex = i;
                    bestCount = counts[i];
                }
            }

            return (BiomeType)bestIndex;
        }

        private static Chunk[,] PartitionChunks(BiomeType[,] biomes, MapGenConfig config)
        {
            var chunkCount = config.mapSize / config.chunkSize;
            var chunks = new Chunk[chunkCount, chunkCount];
            var biomeCount = Enum.GetValues(typeof(BiomeType)).Length;

            for (var cy = 0; cy < chunkCount; cy++)
            {
                for (var cx = 0; cx < chunkCount; cx++)
                {
                    var histogram = new int[biomeCount];
                    for (var y = cy * config.chunkSize; y < (cy + 1) * config.chunkSize; y++)
                    {
                        for (var x = cx * config.chunkSize; x < (cx + 1) * config.chunkSize; x++)
                        {
                            histogram[(int)biomes[x, y]]++;
                        }
                    }

                    var dominant = MostCommonBiome(histogram);
                    chunks[cx, cy] = new Chunk(cx, cy, dominant, histogram, FindGuarantees(config, dominant));
                }
            }

            return chunks;
        }

        private static Guarantee[] FindGuarantees(MapGenConfig config, BiomeType biome)
        {
            if (config.chunkRules == null)
            {
                return Array.Empty<Guarantee>();
            }

            for (var i = 0; i < config.chunkRules.Length; i++)
            {
                if (config.chunkRules[i].biome == biome)
                {
                    return config.chunkRules[i].guarantees ?? Array.Empty<Guarantee>();
                }
            }

            return Array.Empty<Guarantee>();
        }

        private static List<POI> ApplyGuarantees(Chunk[,] chunks, BiomeType[,] biomes, MapGenConfig config)
        {
            var pois = new List<POI>();
            var chunkCount = chunks.GetLength(0);

            for (var cy = 0; cy < chunkCount; cy++)
            {
                for (var cx = 0; cx < chunkCount; cx++)
                {
                    var chunk = chunks[cx, cy];
                    for (var i = 0; i < chunk.guarantees.Length; i++)
                    {
                        var guarantee = chunk.guarantees[i];
                        for (var n = 0; n < guarantee.minCount; n++)
                        {
                            var anchor = RandomTileInChunk(chunk, biomes, config, config.seed + cx * 1009 + cy * 9176 + i * 31 + n);
                            pois.Add(new POI
                            {
                                poiType = guarantee.poiType,
                                cx = cx,
                                cy = cy,
                                anchorX = anchor.x,
                                anchorY = anchor.y,
                                finalX = anchor.x,
                                finalY = anchor.y,
                                status = POIStatus.PendingPlacement
                            });
                        }
                    }
                }
            }

            return pois;
        }

        private static Vector2Int RandomTileInChunk(Chunk chunk, BiomeType[,] biomes, MapGenConfig config, int seed)
        {
            var candidates = TilesInChunk(chunk, biomes, config, chunk.dominantBiome);
            if (candidates.Count == 0)
            {
                candidates = TilesInChunk(chunk, biomes, config, null);
            }

            var random = new Random(seed);
            return candidates[random.Next(0, candidates.Count)];
        }

        private static List<Vector2Int> TilesInChunk(Chunk chunk, BiomeType[,] biomes, MapGenConfig config, BiomeType? requiredBiome)
        {
            var tiles = new List<Vector2Int>(config.chunkSize * config.chunkSize);

            for (var y = chunk.cy * config.chunkSize; y < (chunk.cy + 1) * config.chunkSize; y++)
            {
                for (var x = chunk.cx * config.chunkSize; x < (chunk.cx + 1) * config.chunkSize; x++)
                {
                    if (!requiredBiome.HasValue || biomes[x, y] == requiredBiome.Value)
                    {
                        tiles.Add(new Vector2Int(x, y));
                    }
                }
            }

            return tiles;
        }

        private static void PlacePOIs(List<POI> pois, Chunk[,] chunks, BiomeType[,] biomes, MapGenConfig config)
        {
            var chunkCount = chunks.GetLength(0);
            var placedByType = new Dictionary<POIType, List<Vector2Int>>();

            for (var cy = 0; cy < chunkCount; cy++)
            {
                for (var cx = 0; cx < chunkCount; cx++)
                {
                    var chunk = chunks[cx, cy];
                    var pendingByType = GroupPendingByType(pois, cx, cy);

                    foreach (var pair in pendingByType)
                    {
                        if (!placedByType.TryGetValue(pair.Key, out var existing))
                        {
                            existing = new List<Vector2Int>();
                            placedByType[pair.Key] = existing;
                        }

                        var region = TilesInChunk(chunk, biomes, config, chunk.dominantBiome);
                        if (region.Count == 0)
                        {
                            region = TilesInChunk(chunk, biomes, config, null);
                        }

                        var minDist = config.GetMinDistance(pair.Key);
                        var sampled = PoissonDiskSample(region, minDist, config.poissonK, config.seed + cx * 73856093 + cy * 19349663 + (int)pair.Key * 83492791, existing);
                        var random = new Random(config.seed + cx * 397 + cy * 101 + (int)pair.Key);

                        for (var i = 0; i < pair.Value.Count; i++)
                        {
                            var poi = pair.Value[i];
                            var hasSample = i < sampled.Count;
                            var point = hasSample ? sampled[i] : region[random.Next(0, region.Count)];

                            poi.finalX = point.x;
                            poi.finalY = point.y;
                            poi.status = hasSample ? POIStatus.Placed : POIStatus.PlacedFallback;
                            existing.Add(point);
                        }
                    }
                }
            }
        }

        private static Dictionary<POIType, List<POI>> GroupPendingByType(List<POI> pois, int cx, int cy)
        {
            var result = new Dictionary<POIType, List<POI>>();
            for (var i = 0; i < pois.Count; i++)
            {
                var poi = pois[i];
                if (poi.cx != cx || poi.cy != cy || poi.status != POIStatus.PendingPlacement)
                {
                    continue;
                }

                if (!result.TryGetValue(poi.poiType, out var list))
                {
                    list = new List<POI>();
                    result[poi.poiType] = list;
                }

                list.Add(poi);
            }

            return result;
        }

        private static List<Vector2Int> PoissonDiskSample(List<Vector2Int> region, float minDist, int k, int seed, List<Vector2Int> existingPoints)
        {
            var results = new List<Vector2Int>();
            if (region.Count == 0)
            {
                return results;
            }

            var random = new Random(seed);
            var legalTiles = new HashSet<Vector2Int>(region);
            var bounds = GetBounds(region);
            var cellSize = minDist / Mathf.Sqrt(2f);
            var gridWidth = Mathf.CeilToInt(bounds.width / cellSize) + 1;
            var gridHeight = Mathf.CeilToInt(bounds.height / cellSize) + 1;
            var grid = new GridPoint[gridWidth, gridHeight];
            var active = new List<Vector2>();

            var firstTile = FindFirstPoissonTile(region, legalTiles, existingPoints, minDist, random);
            if (!firstTile.HasValue)
            {
                return results;
            }

            AddPoissonPoint(firstTile.Value, bounds, cellSize, grid, active, results);

            while (active.Count > 0)
            {
                var activeIndex = random.Next(0, active.Count);
                var source = active[activeIndex];
                var found = false;

                for (var attempt = 0; attempt < k; attempt++)
                {
                    var angle = NextFloat(random, 0f, Mathf.PI * 2f);
                    var radius = NextFloat(random, minDist, minDist * 2f);
                    var candidate = source + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    var tile = new Vector2Int(Mathf.RoundToInt(candidate.x), Mathf.RoundToInt(candidate.y));

                    if (!legalTiles.Contains(tile))
                    {
                        continue;
                    }

                    var tileCenter = new Vector2(tile.x, tile.y);
                    if (!IsInsideBounds(tileCenter, bounds) ||
                        !IsFarEnough(tileCenter, grid, bounds, cellSize, minDist) ||
                        !IsFarEnough(tile, existingPoints, minDist))
                    {
                        continue;
                    }

                    AddPoissonPoint(tileCenter, bounds, cellSize, grid, active, results);
                    found = true;
                    break;
                }

                if (!found)
                {
                    active.RemoveAt(activeIndex);
                }
            }

            return results;
        }

        private static Rect GetBounds(List<Vector2Int> region)
        {
            var minX = region[0].x;
            var maxX = region[0].x;
            var minY = region[0].y;
            var maxY = region[0].y;

            for (var i = 1; i < region.Count; i++)
            {
                var point = region[i];
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minY = Mathf.Min(minY, point.y);
                maxY = Mathf.Max(maxY, point.y);
            }

            return Rect.MinMaxRect(minX - 0.5f, minY - 0.5f, maxX + 0.5f, maxY + 0.5f);
        }

        private static Vector2? FindFirstPoissonTile(List<Vector2Int> region, HashSet<Vector2Int> legalTiles, List<Vector2Int> existingPoints, float minDist, Random random)
        {
            var candidates = new List<Vector2Int>(region);
            Shuffle(candidates, random);

            for (var i = 0; i < candidates.Count; i++)
            {
                var tile = candidates[i];
                if (legalTiles.Contains(tile) && IsFarEnough(tile, existingPoints, minDist))
                {
                    return new Vector2(tile.x, tile.y);
                }
            }

            return null;
        }

        private static void AddPoissonPoint(Vector2 point, Rect bounds, float cellSize, GridPoint[,] grid, List<Vector2> active, List<Vector2Int> results)
        {
            var cell = CellIndex(point, bounds, cellSize);
            if (cell.x < 0 || cell.x >= grid.GetLength(0) || cell.y < 0 || cell.y >= grid.GetLength(1))
            {
                return;
            }

            grid[cell.x, cell.y] = new GridPoint(point);
            active.Add(point);
            results.Add(new Vector2Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y)));
        }

        private static bool IsInsideBounds(Vector2 point, Rect bounds)
        {
            return point.x >= bounds.xMin && point.x <= bounds.xMax && point.y >= bounds.yMin && point.y <= bounds.yMax;
        }

        private static bool IsFarEnough(Vector2 candidate, GridPoint[,] grid, Rect bounds, float cellSize, float minDist)
        {
            var cell = CellIndex(candidate, bounds, cellSize);
            var sqr = minDist * minDist;

            for (var y = cell.y - 2; y <= cell.y + 2; y++)
            {
                if (y < 0 || y >= grid.GetLength(1))
                {
                    continue;
                }

                for (var x = cell.x - 2; x <= cell.x + 2; x++)
                {
                    if (x < 0 || x >= grid.GetLength(0) || !grid[x, y].occupied)
                    {
                        continue;
                    }

                    if ((candidate - grid[x, y].point).sqrMagnitude < sqr)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static Vector2Int CellIndex(Vector2 point, Rect bounds, float cellSize)
        {
            return new Vector2Int(
                Mathf.FloorToInt((point.x - bounds.xMin) / cellSize),
                Mathf.FloorToInt((point.y - bounds.yMin) / cellSize));
        }

        private static float NextFloat(Random random, float min, float max)
        {
            return Mathf.Lerp(min, max, (float)random.NextDouble());
        }

        private static bool IsFarEnough(Vector2Int candidate, List<Vector2Int> points, float minDist)
        {
            var sqr = minDist * minDist;
            for (var i = 0; i < points.Count; i++)
            {
                if ((candidate - points[i]).sqrMagnitude < sqr)
                {
                    return false;
                }
            }

            return true;
        }

        private static void Shuffle<T>(IList<T> list, Random random)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
