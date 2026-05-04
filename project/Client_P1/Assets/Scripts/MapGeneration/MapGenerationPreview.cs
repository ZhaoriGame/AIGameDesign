using UnityEngine;

namespace AIGameDesign.MapGeneration
{
    public class MapGenerationPreview : MonoBehaviour
    {
        [HideInInspector]
        public MapGenConfig config = new MapGenConfig();

        [Header("生成结果")]
        [SerializeField] private Texture2D elevationPreview;
        [SerializeField] private Texture2D biomePreview;
        [SerializeField] private Texture2D chunkPoiPreview;
        [SerializeField] private int poiCount;
        [SerializeField] private int fallbackPoiCount;

        public MapData LastGeneratedData { get; private set; }
        public Texture2D ElevationPreview => elevationPreview;
        public Texture2D BiomePreview => biomePreview;
        public Texture2D ChunkPoiPreview => chunkPoiPreview;
        public int PoiCount => poiCount;
        public int FallbackPoiCount => fallbackPoiCount;

        [ContextMenu("生成地图预览")]
        public void GeneratePreview()
        {
            LastGeneratedData = MapGenerator.Generate(config);
            elevationPreview = MapDebugVisualizer.RenderElevationMap(LastGeneratedData.tileMetas, LastGeneratedData.mapSize);
            biomePreview = MapDebugVisualizer.RenderBiomeMap(LastGeneratedData.tileBiomes, LastGeneratedData.mapSize);
            chunkPoiPreview = MapDebugVisualizer.RenderChunkOverlay(
                LastGeneratedData.tileBiomes,
                LastGeneratedData.chunks,
                LastGeneratedData.pois,
                LastGeneratedData.mapSize,
                LastGeneratedData.chunkSize);

            poiCount = LastGeneratedData.pois.Count;
            fallbackPoiCount = 0;
            for (var i = 0; i < LastGeneratedData.pois.Count; i++)
            {
                if (LastGeneratedData.pois[i].status == POIStatus.PlacedFallback)
                {
                    fallbackPoiCount++;
                }
            }

            Debug.Log($"已生成地图预览：{LastGeneratedData.mapSize}x{LastGeneratedData.mapSize}，点位={poiCount}，兜底放置={fallbackPoiCount}", this);
        }
    }
}
