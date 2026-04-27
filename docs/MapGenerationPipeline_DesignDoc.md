# 地图生成管线 — 技术设计文档

> **项目**: 模拟经营 + 生存游戏  
> **引擎**: Unity + C#  
> **地图规模**: 可配置（默认 256×256 验证，可扩展至 2048×2048+）  
> **文档版本**: v1.0  
> **日期**: 2026-04-27

---

## 1. 总览

地图生成管线分为五个阶段，严格按序执行。每个阶段产出明确的数据结构，为下一阶段提供输入。整个管线是**离线生成**（进入游戏前一次性跑完），仅 Phase 5 的 WFC 在玩家靠近时**按需实时触发**。

```
Seed ──► Phase 1: Perlin Noise ──► Phase 2: Histogram EQ ──► Phase 3: Chunk Rules ──► Phase 4: Poisson Disk ──► Phase 5: WFC (runtime)
         (height/temp/humid)       (biome mapping)            (force guarantees)      (natural placement)      (camp detail)
```

### 配置总控结构

```csharp
[Serializable]
public class MapGenConfig
{
    // ─── 全局 ───
    public int   seed           = 42;
    public int   mapSize        = 256;      // 横纵相等，NxN tiles
    public int   chunkSize      = 16;       // 每个区块的 tile 边长

    // ─── Phase 1: Perlin Noise ───
    public float heightScale    = 0.02f;    // 噪声采样频率（越小越平滑）
    public int   heightOctaves  = 6;
    public float heightPersistence = 0.5f;
    public float tempScale      = 0.015f;
    public int   tempOctaves    = 4;
    public float tempPersistence = 0.45f;
    public float humidScale     = 0.018f;
    public int   humidOctaves   = 4;
    public float humidPersistence = 0.5f;

    // ─── Phase 2: Biome Mapping ───
    public BiomeRatio[] biomeRatios = new BiomeRatio[]
    {
        new BiomeRatio("grassland",  0.50f),
        new BiomeRatio("water",      0.20f),
        new BiomeRatio("forest",     0.10f),
        new BiomeRatio("mountain",   0.08f),
        new BiomeRatio("desert",     0.05f),
        new BiomeRatio("swamp",      0.04f),
        new BiomeRatio("mine_zone",  0.03f),
    };

    // ─── Phase 3: Chunk Guarantees ───
    public ChunkRule[] chunkRules = new ChunkRule[]
    {
        new ChunkRule("grassland",  new Guarantee("monster_camp", 1),  new Guarantee("berry_bush", 3)),
        new ChunkRule("forest",     new Guarantee("monster_camp", 2),  new Guarantee("berry_bush", 5)),
        new ChunkRule("mine_zone",  new Guarantee("monster_camp", 1),  new Guarantee("ore_vein",    4)),
        new ChunkRule("desert",     new Guarantee("monster_camp", 0),  new Guarantee("cactus",      6)),
        // water / swamp / mountain 不强制生成营地
    };

    // ─── Phase 4: Poisson Disk ───
    public float poissonMinDist  = 2.0f;    // 同类 POI 之间的最小 tile 距离
    public int   poissonK        = 30;       // 采样拒绝上限

    // ─── Phase 5: WFC ───
    public float  wfcTriggerRadius = 48f;    // 玩家距营地多少 tile 时触发
    public int    wfcGridSize      = 8;      // 营地 WFC 网格边长
    public string wfcTilesetPath   = "Tilesets/Camp";
}

[Serializable]
public struct BiomeRatio
{
    public string name;
    public float  ratio;       // 0~1，所有 ratio 之和必须 = 1.0
}

[Serializable]
public struct Guarantee
{
    public string poiType;     // "monster_camp", "berry_bush", "ore_vein" 等
    public int    minCount;    // 该区块内至少生成多少个
}

[Serializable]
public struct ChunkRule
{
    public string     biomeName;
    public Guarantee[] guarantees;
}
```

---

## 2. Phase 1 — 宏观定调：Perlin Noise

### 2.1 目标

为地图上每一个 tile 生成三个浮点通道：`elevation`（0~1）、`temperature`（0~1）、`humidity`（0~1）。这三个值是后续群系判定的原始素材。

### 2.2 算法：分形布朗运动（fBm）

fBm 是多层 Perlin Noise 的叠加。每一层叫一个 octave，频率翻倍、振幅衰减。

```
function fBm(x, y, seed, scale, octaves, persistence):
    value  = 0
    amp    = 1.0
    freq   = scale
    maxAmp = 0        // 用于归一化

    for i in 0..octaves:
        // Perlin 本身返回 -1~1，我们偏移到 0~1
        noise   = PerlinNoise_2D(x * freq, y * freq, seed + i * 1000)
        noise   = (noise + 1.0) / 2.0
        value  += noise * amp
        maxAmp += amp
        amp    *= persistence      // 0.5 → 每层减半
        freq   *= 2.0              // 频率翻倍，细节增加

    return value / maxAmp          // 归一化到 0~1
```

### 2.3 三个通道的独立性

三个通道不能共用同一个 seed 偏移，否则会出现"高海拔永远冷、永远湿"的死板关联。实际做法：

```csharp
// 每个通道使用不同的 seed 偏移 + 不同采样参数
float elevation = fBm(x, y, seed + 0,     config.heightScale,    config.heightOctaves,    config.heightPersistence);
float temperature = fBm(x, y, seed + 10000, config.tempScale,      config.tempOctaves,      config.tempPersistence);
float humidity   = fBm(x, y, seed + 20000, config.humidScale,     config.humidOctaves,     config.humidPersistence);
```

### 2.4 边界平滑处理

地图边缘容易出现噪声截断导致的突兀高差。有两种应对策略：

**方案 A — 环形衰减**：在距边缘 d tiles 内，对 elevation 值做线性衰减，强制降到 sea_level。

```
function edgeDamp(value, x, y, mapSize, dampWidth):
    distToEdge = min(x, y, mapSize-1-x, mapSize-1-y)
    if distToEdge < dampWidth:
        t = distToEdge / dampWidth          // 0→1
        value = lerp(seaLevel, value, t)    // 边缘→seaLevel，内部→原值
    return value
```

**方案 B — 环绕采样**（推荐，适用于岛图以外的场景）：在噪声坐标上做 `(x + mapSize) % mapSize` 式的环绕，让地图天然连续、可拼接。

### 2.5 输出数据结构

```csharp
public struct TileMeta
{
    public float elevation;
    public float temperature;
    public float humidity;
}

// mapSize × mapSize 的二维数组
public TileMeta[,] tileMetas;   // index: [x, y]
```

---

## 3. Phase 2 — 公平分配：直方图均衡

### 3.1 目标

把 Phase 1 的连续浮点值强行切割成精确比例的离散群系（50% 草地、20% 水等），保证不论噪声参数如何调整，群系比例永远命中设计意图。

### 3.2 核心算法：直方图均衡 + 比例映射

这不是图像处理里"拉伸对比度"那种直方图均衡，而是**排序映射**——把所有 tile 按 elevation 排序，然后按比例区间分段赋值群系。

```
function histogramBiomeAssign(tileMetas, biomeRatios, mapSize):
    // ─── Step 1: 构造复合排序键 ───
    // 单通道排序会把"低海拔沙漠"和"低海拔沼泽"混在一起。
    // 用三个通道的加权组合做排序键，权重可调。
    keys = array of (index, compositeKey)
    for each tile (x, y):
        compositeKey = elevation * 0.5 + temperature * 0.3 + humidity * 0.2
        keys.append((y * mapSize + x, compositeKey))

    // ─── Step 2: 排序 ───
    sort keys by compositeKey ascending

    // ─── Step 3: 按比例区间分配群系 ───
    total = mapSize * mapSize
    cumulative = 0
    for each biome in biomeRatios:
        count = round(total * biome.ratio)
        for i in cumulative .. cumulative + count:
            tileIndex = keys[i].index
            tileBiomes[tileIndex] = biome.name
        cumulative += count

    // ─── Step 4: 修正尾差 ───
    // round() 累计误差可能导致最后几个 tile 没有分配
    // 把余数 tile 分配给最后一个群系
    while cumulative < total:
        tileBiomes[keys[cumulative].index] = biomeRatios.last().name
        cumulative += 1

    return tileBiomes
```

### 3.3 为什么用排序而不是阈值切割？

阈值切割（`elevation < 0.3 → water`）简单，但有一个致命问题：噪声参数一调，比例就跑偏。比如 `heightScale` 从 0.02 改到 0.03，低于 0.3 的 tile 可能从 20% 变成 35%，整个游戏经济平衡全崩。

排序映射保证**比例是硬约束**，噪声参数只影响空间分布的纹理，不影响比例。

### 3.4 多通道联合排序的权重设计

权重 `(0.5, 0.3, 0.2)` 不是拍脑袋定的。逻辑如下：

- **elevation 权重最大 (0.5)**：海拔是最直观的物理分层——低地→水/沼泽，中地→草地/森林，高地→山脉。海拔应当主导排序。
- **temperature 权重次之 (0.3)**：温度决定"同样的海拔是沙漠还是草地"。低温→山脉/冻原，高温→沙漠。
- **humidity 权重最小 (0.2)**：湿度做微调——同样海拔+温度下，湿度高的变成沼泽，低的变成沙漠。

如果你的群系表更复杂（加入冻原、火山等），可以把权重也放进 `MapGenConfig`，让策划可调。

### 3.5 二次修正：邻域一致性

纯排序分配会导致"同一片区域内 1 个 tile 是水，旁边全是草地"的噪点式撕裂。需要在分配之后做一轮**邻域投票修正**：

```
function neighborhoodConsistency(tileBiomes, mapSize, passes=3):
    for pass in 0..passes:
        for each tile (x, y):
            neighbors = getBiomesOf8Neighbors(x, y)
            majority  = mostCommonBiome(neighbors)
            // 只修正"孤立点"：如果当前 biome 在 8 邻居中出现 ≤1 次
            if countInNeighbors(tileBiomes[x,y], neighbors) <= 1:
                tileBiomes[x,y] = majority

    return tileBiomes
```

**注意**：修正会轻微改变比例（通常 <2%）。如果比例是硬约束（比如竞技地图要求精确 50% 草地），需要在修正后做一轮**计数重平衡**——从溢出群系里随机取 tile 换回欠额群系。

### 3.6 输出数据结构

```csharp
public enum BiomeType
{
    Grassland, Water, Forest, Mountain, Desert, Swamp, MineZone
}

public BiomeType[,] tileBiomes;   // [x, y] → 群系枚举
```

---

## 4. Phase 3 — 区域保底：16×16 区块规则

### 4.1 目标

把地图切为 (mapSize/16) × (mapSize/16) 个区块。每个区块根据其主导群系，强制生成一定数量的 POI（怪物营地、浆果林、矿脉等），确保玩家在任何区域都能找到基本资源，不会出现"整片草地没吃的"的尴尬。

### 4.2 区块划分与主导群系判定

```
function partitionChunks(tileBiomes, mapSize, chunkSize):
    chunkCountX = mapSize / chunkSize
    chunkCountY = mapSize / chunkSize

    chunks = new Chunk[chunkCountX, chunkCountY]

    for cx in 0..chunkCountX:
        for cy in 0..chunkCountY:
            // 统计该区块内每种群系的 tile 数量
            histogram = map<BiomeType, int>
            for tx in cx*chunkSize .. (cx+1)*chunkSize:
                for ty in cy*chunkSize .. (cy+1)*chunkSize:
                    histogram[tileBiomes[tx, ty]] += 1

            // 主导群系 = 占比最高的
            dominantBiome = histogram.maxKey()

            // 查表获取该群系的保底规则
            rule = config.chunkRules.find(r => r.biomeName == dominantBiome.name)

            chunks[cx, cy] = new Chunk(
                cx, cy,
                dominantBiome,
                histogram,
                rule?.guarantees ?? []   // 无规则→空保底
            )

    return chunks
```

### 4.3 POI 保底生成逻辑

```
function applyGuarantees(chunks, config):
    for each chunk in chunks:
        for each guarantee in chunk.guarantees:
            // 如果区块内已有该类型 POI（可能由上一轮自然分布产生），只补差额
            existingCount = countPOIInChunk(chunk, guarantee.poiType)
            deficit = max(0, guarantee.minCount - existingCount)

            for i in 0..deficit:
                // 先随机选一个属于主导群系的 tile 作为锚点
                candidates = tilesInChunk(chunk).where(t => tileBiomes[t] == chunk.dominantBiome)
                anchor = randomFrom(candidates, seed + chunk.cx * 1000 + chunk.cy + i)

                // 创建 POI 记录（坐标将在 Phase 4 精确定位）
                pois.append(new POI(
                    poiType: guarantee.poiType,
                    chunkCoord: (chunk.cx, chunk.cy),
                    anchorTile: anchor,
                    status: "pending_placement"  // Phase 4 会更新此状态
                ))

    return pois
```

### 4.4 水域/山脉区块的处理

水域和山脉区块通常不设保底（没有浆果、没有营地）。但可以做特殊处理：

- **水域区块**：强制生成 1~2 个"浅滩渡口"，保证玩家能跨河。
- **山脉区块**：强制生成 1 个"矿洞入口"，作为唯一进山采矿的通路。

这些作为额外的 `ChunkRule` 条目配置即可，不需要单独的代码分支。

### 4.5 输出数据结构

```csharp
public class Chunk
{
    public int        cx, cy;           // 区块坐标
    public BiomeType  dominantBiome;
    public Dictionary<BiomeType, int> biomeHistogram;
    public Guarantee[] guarantees;
}

public class POI
{
    public string     poiType;          // "monster_camp", "berry_bush" 等
    public int        cx, cy;           // 所属区块坐标
    public int        anchorX, anchorY; // 锚点 tile（Phase 4 前的临时坐标）
    public string     status;           // "pending_placement" | "placed" | "wfc_expanded"
    public int        finalX, finalY;   // Phase 4 确定的精确坐标
}

public List<POI> pois;
public Chunk[,]   chunks;
```

---

## 5. Phase 4 — 自然排布：泊松圆盘采样

### 5.1 目标

Phase 3 只决定了"这个区块要有 3 处浆果林"，但没决定它们具体在哪。如果随机撒点，容易出现浆果丛互相重叠或挤成一团。泊松圆盘采样保证：

1. 任何两个同类 POI 之间距离 ≥ `poissonMinDist`（防穿模）
2. 分布看起来像自然簇群，不是棋盘格式的等距排列

### 5.2 算法：桥式泊松圆盘采样（Bridson's Algorithm）

经典且高效的 O(N) 实现。核心思路：维护一个"活跃列表"，每次从中随机取一个点，尝试在它周围环形区域生成新点；如果所有尝试都被拒绝（距已有最近点 < minDist），就把这个点从活跃列表移除。

```
function poissonDiskSample(region, minDist, k, seed, existingPoints):
    // region = 区块内的合法 tile 集合（属于主导群系的 tile）
    // existingPoints = 已有的同类 POI 坐标（跨区块也要考虑）

    cellSize    = minDist / sqrt(2)
    gridW       = ceil(region.width  / cellSize)
    gridH       = ceil(region.height / cellSize)
    grid        = 2D array of Point | null, size gridW × gridH

    // ─── 初始化 ───
    // 从区块锚点附近选起始点
    firstPoint  = region.randomPoint(seed)
    grid[cellIndex(firstPoint)] = firstPoint
    activeList  = [firstPoint]
    resultPoints = [firstPoint]

    // ─── 采样循环 ───
    while activeList is not empty:
        // 从活跃列表随机取一个点
        idx   = randomInt(0, activeList.length - 1)
        point = activeList[idx]
        found = false

        // 在 point 周围的环形区域尝试 k 次
        for attempt in 0..k:
            angle   = randomFloat(0, 2π, seed + attempt)
            radius  = randomFloat(minDist, 2 * minDist, seed + attempt + 1)
            candidate = point + (cos(angle)*radius, sin(angle)*radius)

            // ─── 检查候选点是否合法 ───
            if candidate not in region:          // 超出区块或不在主导群系 tile 上
                continue

            // 检查距已有最近点的距离
            neighborCell = grid[cellIndex(candidate)]
            tooClose = false
            for nearby in searchSurroundingCells(grid, cellIndex(candidate), 2):
                if nearby != null and distance(candidate, nearby) < minDist:
                    tooClose = true; break

            // 还要检查跨区块已有 POI（全局距离约束）
            for existing in existingPoints:
                if distance(candidate, existing) < minDist:
                    tooClose = true; break

            if not tooClose:
                grid[cellIndex(candidate)] = candidate
                activeList.append(candidate)
                resultPoints.append(candidate)
                found = true

        if not found:
            activeList.removeAt(idx)     // 这个点周围没有空间了，退役

    return resultPoints
```

### 5.3 区块内执行流程

```
function placePOIsInChunk(chunk, pois, config):
    // 找出该区块所有待放置的 POI，按类型分组
    pendingByType = groupBy(pois.where(p => p.cx == chunk.cx && p.cy == chunk.cy && p.status == "pending_placement"), p => p.poiType)

    regionTiles = tilesInChunk(chunk).where(t => tileBiomes[t] == chunk.dominantBiome)

    for each (poiType, pendingList) in pendingByType:
        // 该类型在本区块需要多少个 POI
        neededCount = pendingList.length

        // 先收集全局已有该类型 POI（用于跨区块距离约束）
        existingGlobal = pois.where(p => p.poiType == poiType && p.status == "placed")
                              .select(p => (p.finalX, p.finalY))

        // 泊松采样
        sampledPoints = poissonDiskSample(
            region = regionTiles,
            minDist = config.poissonMinDist,
            k = config.poissonK,
            seed = config.seed + chunk.cx * 100 + chunk.cy * 10 + hash(poiType),
            existingPoints = existingGlobal
        )

        // 取前 neededCount 个采样点，赋给 pendingList
        for i in 0..min(neededCount, sampledPoints.length):
            pendingList[i].finalX = sampledPoints[i].x
            pendingList[i].finalY = sampledPoints[i].y
            pendingList[i].status = "placed"

        // 如果采样点不够（极端情况：区块太小或 minDist 太大）
        // 退化为简单随机放置，接受轻微重叠
        if sampledPoints.length < neededCount:
            for i in sampledPoints.length .. neededCount:
                fallback = regionTiles.randomPoint(config.seed + i)
                pendingList[i].finalX = fallback.x
                pendingList[i].finalY = fallback.y
                pendingList[i].status = "placed_fallback"
```

### 5.4 跨区块距离约束的必要性

如果只在区块内部做泊松采样，可能出现"区块 A 右边缘有个浆果林，区块 B 左边缘也有一个，它们只隔 1 tile"的穿模。解决方案：采样时把**全局已放置的同类 POI** 也纳入距离检查（`existingGlobal` 参数）。

为了性能，实际实现可以用**空间哈希网格**（Spatial Hash Grid）加速距离查询，而非遍历所有全局 POI。

### 5.5 minDist 的类型差异化

不同 POI 类型的最小间距应该不同。可以在配置里为每种 POI 类型单独设 minDist：

```csharp
[Serializable]
public struct POISpacing
{
    public string poiType;
    public float  minDist;     // berry_bush: 2.0, monster_camp: 8.0, ore_vein: 4.0
}

public POISpacing[] poiSpacings;   // 加到 MapGenConfig 里
```

这样浆果丛密集成簇（minDist=2），营地之间拉开距离（minDist=8），更符合自然直觉。

---

## 6. Phase 5 — 细节坍缩：波函数坍缩（WFC）

### 6.1 目标

Phase 4 确定了怪物营地的 (x, y) 坐标，但营地内部是一片空白。当玩家走近时（距离 ≤ `wfcTriggerRadius`），WFC 引擎根据预制件拼接规则，实时生成一个结构严密的微缩营地——帐篷、篝火、围栏、瞭望塔等模块严丝合缝地拼接在一起。

### 6.2 WFC 基本原理

WFC 把生成区域看作一个网格，每个格子初始时"可能性坍缩前的量子态"——可以放置任何一种 tile。相邻格子之间有约束规则（比如"篝火必须挨着空地"、"围栏只能和围栏或空地相邻"）。算法不断随机选择一个格子，坍缩为一种确定的 tile，然后传播约束，把与它矛盾的相邻格子里的不兼容选项删掉。直到所有格子坍缩，或出现矛盾（回溯）。

### 6.3 营地预制件定义

```
// 一个 WFC tile 类型，携带四向邻接约束
struct WFCTileType:
    string   name           // "tent", "campfire", "fence_h", "fence_v", "empty", "watchtower"
    int      weight         // 生成概率权重：empty=10, tent=3, campfire=1, fence=2
    string[] upAllowed      // 上方可接的 tile 名列表
    string[] rightAllowed   // 右方可接的 tile 名列表
    string[] downAllowed    // 下方可接的 tile 名列表
    string[] leftAllowed    // 左方可接的 tile 名列表
```

**示例规则表**：

| Tile | up | right | down | left | weight |
|------|----|-------|------|------|--------|
| tent | empty, fence_v | empty, fence_v | empty, campfire | empty, fence_v | 3 |
| campfire | empty, tent | empty | empty, tent | empty | 1 |
| fence_h | fence_h, empty | fence_h, fence_corner, empty | fence_h, empty | fence_h, fence_corner, empty | 2 |
| fence_v | fence_v, fence_corner, empty | empty | fence_v, fence_corner, empty | empty | 2 |
| fence_corner | fence_h, fence_v, empty | fence_h, empty | fence_v, empty | fence_v, empty | 1 |
| watchtower | empty | empty, fence_v | empty, tent | empty, fence_v | 1 |
| empty | * | * | * | * | 10 |

`*` 表示可与任何 tile 相邻。`empty` 权重最高，保证营地不会塞满建筑——有呼吸空间。

### 6.4 WFC 生成流程

```
function wfcGenerateCamp(poi, config):
    gridSize = config.wfcGridSize      // 8×8 的营地网格
    center   = (poi.finalX, poi.finalY) // 营地中心 tile

    // ─── Step 1: 加载 tile 类型与约束表 ───
    tileTypes = loadWFCTileset(config.wfcTilesetPath)

    // ─── Step 2: 初始化网格 ───
    grid = new WFCCell[gridSize, gridSize]
    for each cell in grid:
        cell.possibleTiles = all tileTypes      // 初始：什么都可能
        cell.collapsed = false

    // ─── Step 3: 预约束（锚定营地核心） ───
    // 中心格子强制坍缩为 campfire，保证每个营地都有篝火
    centerCell = grid[gridSize/2, gridSize/2]
    centerCell.possibleTiles = [tileTypes.find("campfire")]
    centerCell.collapsed = true

    // ─── Step 4: 迭代坍缩 ───
    while not all cells collapsed:
        // 选"可能性最少"的未坍缩格子（最小熵启发式）
        cell = selectMinEntropyCell(grid)

        // 按权重随机坍缩
        chosenTile = weightedRandomSelect(cell.possibleTiles)
        cell.possibleTiles = [chosenTile]
        cell.collapsed = true

        // ─── Step 5: 约束传播 ───
        propagateConstraints(grid, cell)

    // ─── Step 6: 矛盾处理 ───
    // 如果传播导致某个格子的 possibleTiles 为空 → 矛盾
    // 方案 A: 回溯（复杂但质量高）
    // 方案 B: 重新从 Step 2 开始（简单，营地规模小，重跑代价低）
    // 推荐 B：营地只有 8×8=64 格，矛盾概率低，重跑即可

    // ─── Step 7: 映射到世界坐标 ───
    campTiles = new CampTile[gridSize, gridSize]
    for gx in 0..gridSize:
        for gy in 0..gridSize:
            worldX = center.x - gridSize/2 + gx
            worldY = center.y - gridSize/2 + gy
            campTiles[gx, gy] = new CampTile(
                worldX, worldY,
                grid[gx, gy].possibleTiles[0].name
            )

    poi.status = "wfc_expanded"
    return campTiles
```

### 6.5 约束传播细节

```
function propagateConstraints(grid, changedCell):
    // BFS 从 changedCell 向外传播
    queue = [changedCell]
    while queue not empty:
        current = queue.dequeue()
        for (direction, neighbor) in getNeighbors(current):
            if neighbor.collapsed: continue

            // 计算 neighbor 在该方向上还能保留哪些 tile
            allowedForNeighbor = []
            for tile in neighbor.possibleTiles:
                if any tile in current.possibleTiles allows tile in direction:
                    allowedForNeighbor.append(tile)

            // 如果 neighbor 的可能性集合缩小了，继续传播
            if allowedForNeighbor.length < neighbor.possibleTiles.length:
                neighbor.possibleTiles = allowedForNeighbor
                queue.enqueue(neighbor)

            // 如果可能性归零 → 矛盾，抛出异常让外层重跑
            if allowedForNeighbor.length == 0:
                throw WFCContradictionException()
```

### 6.6 按需触发机制

WFC 不是在地图生成时全部跑完——营地可能多达上百个，但玩家同一时刻只靠近其中 1~2 个。运行时触发逻辑：

```csharp
// 在 Unity 的 PlayerController.Update() 或 ChunkManager 中
void CheckWFCTriggers()
{
    foreach (var poi in pois)
    {
        if (poi.status == "placed" && !poi.wfcExpanded)
        {
            float dist = Vector2.Distance(
                new Vector2(playerPos.x, playerPos.y),
                new Vector2(poi.finalX, poi.finalY)
            );

            if (dist <= config.wfcTriggerRadius)
            {
                var campTiles = WFCGenerator.Generate(poi, config);
                InstantiateCampObjects(campTiles);    // 在 Unity 场景中实例化 GameObject
                poi.status = "wfc_expanded";
            }
        }
    }
}
```

### 6.7 WFC 生成结果的对象化

WFC 输出的是 tile 名字符串，需要映射到 Unity GameObject：

```csharp
[Serializable]
public struct CampTilePrefab
{
    public string tileTypeName;     // "tent", "campfire" 等
    public GameObject prefab;       // Unity 预制体引用
    public Vector3   worldOffset;   // 相对锚点的偏移
    public float     rotationY;     // Y轴旋转角度
}

// 配置表：tile名 → prefab 映射
public CampTilePrefab[] campPrefabMap;
```

---

## 7. 数据流全景

```
┌──────────────────────────────────────────────────────────────────────┐
│  Config (seed + params)                                              │
│       │                                                              │
│       ▼                                                              │
│  Phase 1: Perlin Noise                                               │
│       │  输出: TileMeta[,] (elevation, temperature, humidity)        │
│       ▼                                                              │
│  Phase 2: Histogram EQ + Neighborhood Consistency                    │
│       │  输出: BiomeType[,] tileBiomes                               │
│       ▼                                                              │
│  Phase 3: Chunk Partition + Guarantee Application                    │
│       │  输出: Chunk[,] chunks + List<POI> pois (status=pending)    │
│       ▼                                                              │
│  Phase 4: Poisson Disk Placement                                     │
│       │  输出: pois (status=placed, finalX/finalY 已定)             │
│       ▼                                                              │
│  Phase 5: WFC (runtime, per-player proximity)                        │
│       │  输出: CampTile[,] per monster_camp POI                      │
│       ▼                                                              │
│  最终: 地图完整数据 → Unity Scene Instantiation                      │
└──────────────────────────────────────────────────────────────────────┘
```

### 序列化与保存

生成结果应保存为二进制或 JSON，避免每次启动都重跑管线：

```csharp
[Serializable]
public class MapData
{
    public int            mapSize;
    public TileMeta[,]    tileMetas;      // Phase 1
    public BiomeType[,]   tileBiomes;     // Phase 2
    public Chunk[,]       chunks;         // Phase 3
    public List<POI>      pois;           // Phase 3-5
    public MapGenConfig   config;         // 保存配置以便复现
}

// 保存路径: Application.persistentDataPath / "maps" / "{seed}_{mapSize}.map"
```

---

## 8. 运行时管线编排

```csharp
public class MapGenerator
{
    public MapData Generate(MapGenConfig config)
    {
        MapData data = new MapData();
        data.config  = config;
        data.mapSize = config.mapSize;

        // Phase 1
        data.tileMetas = PerlinNoiseGenerator.Generate(config);

        // Phase 2
        data.tileBiomes = BiomeAssigner.Assign(data.tileMetas, config.biomeRatios, config.mapSize);
        data.tileBiomes = BiomeAssigner.NeighborhoodConsistency(data.tileBiomes, config.mapSize, passes: 3);

        // Phase 3
        data.chunks = ChunkPartitioner.Partition(data.tileBiomes, config);
        data.pois   = GuaranteeApplier.Apply(data.chunks, config);

        // Phase 4
        PoissonPlacer.PlaceAll(data.pois, data.chunks, data.tileBiomes, config);

        return data;
        // Phase 5 不在离线管线中——留给运行时 WFCManager
    }
}
```

---

## 9. 性能考量与优化

### 9.1 各阶段时间复杂度

| Phase | 算法 | 复杂度 | 256×256 预估 | 2048×2048 预估 |
|-------|------|--------|-------------|----------------|
| 1 | fBm (6 octaves) | O(N × octaves) | ~0.1s | ~2s |
| 2 | 排序 + 邻域修正 | O(N log N + N × passes) | ~0.05s | ~1s |
| 3 | 区块统计 + 保底 | O(N) | ~0.01s | ~0.1s |
| 4 | 泊松采样 (per chunk) | O(P × k × S) | ~0.05s | ~0.5s |
| 5 | WFC (per camp, runtime) | O(G² × T) | ~0.01s/camp | ~0.01s/camp |

N = total tiles, P = POIs per chunk, S = spatial grid lookup, G = WFC grid size, T = tile types.

### 9.2 大地图的分块流式生成

对于 2048×2048+ 的地图，不应该一次性生成整图。改为**按区块流式生成**：

1. Phase 1 的 Perlin Noise 是可分块的——每个区块只计算自己范围内的噪声值。
2. Phase 2 的排序需要全局数据，不能分块。**变通方案**：对整图做一次排序映射（这是离线预计算，只需跑一次），然后保存结果。
3. Phase 3-4 逐区块执行，天然可分块。
4. Phase 5 运行时触发，天然可分块。

**实际策略**：Phase 1-2 离线跑完保存到文件；Phase 3-4 在游戏启动时从文件加载，按玩家位置逐区块处理；Phase 5 运行时按需触发。

### 9.3 WFC 回溯 vs 重跑的取舍

8×8 的营地网格只有 64 格，tile 类型通常 6~10 种。矛盾概率很低（<5%）。重跑一次的成本 <1ms，远低于实现完整回溯栈的开发复杂度。

**建议**：营地级 WFC 用重跑策略；如果将来扩展到更大规模（如村庄 16×16），再考虑回溯。

### 9.4 泊松采样的加速网格

Bridson 算法本身已经用了加速网格（cellSize = minDist/√2），把距离查询从 O(P) 降到 O(1)（只查周围 3×3 个 cell）。跨区块全局距离查询可以用 Unity 的 `Physics.OverlapSphere` 或自定义空间哈希。

---

## 10. 可视化验证建议

开发期间需要肉眼确认每个阶段的结果。建议编写一套 `DebugVisualizer`：

```csharp
public class MapDebugVisualizer : MonoBehaviour
{
    // Phase 1: 用颜色渐变绘制 elevation / temperature / humidity 三张热力图
    public Texture2D RenderElevationMap(TileMeta[,] metas, int size);
    public Texture2D RenderTemperatureMap(TileMeta[,] metas, int size);
    public Texture2D RenderHumidityMap(TileMeta[,] metas, int size);

    // Phase 2: 用群系色块绘制群系分布图
    public Texture2D RenderBiomeMap(BiomeType[,] biomes, int size);

    // Phase 3: 在群系图上叠加区块网格 + 保底 POI 标记
    public Texture2D RenderChunkOverlay(BiomeType[,] biomes, Chunk[,] chunks, List<POI> pois, int size);

    // Phase 4: 绘制 POI 最终位置 + 泊松最小距离圆圈
    public Texture2D RenderPOIPlacement(List<POI> pois, float minDist, int size);

    // Phase 5: 实时在场景中渲染营地 WFC 结果
    public void InstantiateCampDebug(CampTile[,] campTiles, CampTilePrefab[] prefabMap);
}
```

每个方法输出一张 `Texture2D`，可以在 Unity Editor 的 Inspector 里直接查看，或保存为 PNG 做文档素材。

---

## 11. 扩展方向

以下是本管线在设计时预留的扩展接口，后续可根据需要实现：

1. **群系过渡带**：Phase 2 后在群系交界处生成 2~3 tile 宽的过渡群系（如草地→森林的"稀树草原"），避免硬切割。实现方式：对交界 tile 做 fBm 混合两种群系的 tile 资源。

2. **河流生成**：在 Phase 1 后对 elevation 做水文分析（从高点沿梯度下降），生成河道 tile 序列。河道会穿越多个群系，需要在 Phase 2 后修正沿线 tile 为 `river` 群系。

3. **POI 等级系统**：保底规则从 `(poiType, minCount)` 扩展为 `(poiType, minCount, levelRange)`。离地图中心越远，营地等级越高，WFC tileset 也不同（小帐篷 vs 巨型堡垒）。

4. **WFC 层级化**：Phase 5 的 WFC 可以做两层——先用大尺度 tile（"建筑区"、"空地区"、"围栏区"）做粗布局，再在每个建筑区内用细尺度 tile（帐篷内部摆设）做二次坍缩。

5. **异步生成**：Phase 1-2 放到后台线程，Phase 5 用 Unity 协程分帧执行，避免生成时卡顿主线程。

---

## 附录 A：群系判定逻辑伪代码（备选方案）

如果未来需要从三通道值直接判定群系（不使用直方图均衡），以下是 Whittaker 图式的温度-湿度二维分类逻辑：

```
function biomeFromWhittaker(elevation, temperature, humidity):
    // 先判定水
    if elevation < SEA_LEVEL:        return Water

    // 温度-湿度二维分类
    if temperature > 0.75:
        if humidity < 0.25:          return Desert
        if humidity < 0.50:          return Savanna
        else:                        return TropicalForest
    if temperature > 0.50:
        if humidity < 0.25:          return Grassland
        if humidity < 0.60:          return Forest
        else:                        return Swamp
    if temperature > 0.25:
        if humidity < 0.30:          return Grassland
        else:                        return TemperateForest
    else:
        if humidity < 0.30:          return Tundra
        else:                        return SnowMountain

    // 高海拔覆盖
    if elevation > 0.85:             return Mountain   // 覆盖以上判定
```

此方案简单直观但比例不可控。适合作为 Phase 2 的**初始分配**（先粗分），再由直方图均衡做比例修正。