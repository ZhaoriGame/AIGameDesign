#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace AIGameDesign.MapGeneration.Editor
{
    public class MapGenerationPreviewWindow : EditorWindow
    {
        private const string WindowTitle = "地图预览";

        [HideInInspector] [SerializeField] private MapGenConfig config = new MapGenConfig();
        [SerializeField] private Texture2D elevationPreview;
        [SerializeField] private Texture2D biomePreview;
        [SerializeField] private Texture2D chunkPoiPreview;
        [SerializeField] private int selectedPreview;
        [SerializeField] private int poiCount;
        [SerializeField] private int fallbackPoiCount;

        private readonly string[] previewTabs = { "高度图", "群系图", "区块与点位" };
        private Vector2 configScroll;
        private Vector2 previewScroll;
        private MapData lastGeneratedData;

        [MenuItem("地图工具/地图生成预览")]
        public static void Open()
        {
            var window = GetWindow<MapGenerationPreviewWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.minSize = new Vector2(520f, 560f);
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent(WindowTitle);
        }

        private void OnGUI()
        {
            DrawToolbar();

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawConfigPanel();
                DrawPreviewPanel();
            }
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("生成", EditorStyles.toolbarButton, GUILayout.Width(90f)))
                {
                    GeneratePreview();
                }

                using (new EditorGUI.DisabledScope(lastGeneratedData == null))
                {
                    if (GUILayout.Button("清空", EditorStyles.toolbarButton, GUILayout.Width(70f)))
                    {
                        ClearPreview();
                    }
                }

                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField($"点位：{poiCount}", EditorStyles.miniLabel, GUILayout.Width(80f));
                EditorGUILayout.LabelField($"兜底：{fallbackPoiCount}", EditorStyles.miniLabel, GUILayout.Width(100f));
            }
        }

        private void DrawConfigPanel()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(260f)))
            {
                EditorGUILayout.LabelField("生成配置", EditorStyles.boldLabel);

                configScroll = EditorGUILayout.BeginScrollView(configScroll);
                if (MapGenerationConfigEditorGUI.DrawConfig(config))
                {
                    Repaint();
                }
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawPreviewPanel()
        {
            using (new EditorGUILayout.VerticalScope())
            {
                selectedPreview = GUILayout.Toolbar(selectedPreview, previewTabs);

                var texture = GetSelectedPreview();
                if (texture == null)
                {
                    EditorGUILayout.HelpBox("点击“生成”创建地图调试预览。", MessageType.Info);
                    return;
                }

                previewScroll = EditorGUILayout.BeginScrollView(previewScroll);
                DrawTexturePreview(texture);
                EditorGUILayout.EndScrollView();

                DrawStats();
            }
        }

        private Texture2D GetSelectedPreview()
        {
            switch (selectedPreview)
            {
                case 0:
                    return elevationPreview;
                case 1:
                    return biomePreview;
                default:
                    return chunkPoiPreview;
            }
        }

        private void DrawTexturePreview(Texture2D texture)
        {
            var availableWidth = Mathf.Max(256f, position.width - 310f);
            var size = Mathf.Min(availableWidth, Mathf.Max(256f, position.height - 150f));
            var rect = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false), GUILayout.ExpandHeight(false));
            EditorGUI.DrawPreviewTexture(rect, texture, null, ScaleMode.ScaleToFit);
        }

        private void DrawStats()
        {
            if (lastGeneratedData == null)
            {
                return;
            }

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("上次生成", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("地图尺寸", $"{lastGeneratedData.mapSize} x {lastGeneratedData.mapSize}");
                EditorGUILayout.LabelField("区块尺寸", lastGeneratedData.chunkSize.ToString());
                EditorGUILayout.LabelField("点位数量", poiCount.ToString());
                EditorGUILayout.LabelField("兜底放置", fallbackPoiCount.ToString());
            }
        }

        private void GeneratePreview()
        {
            lastGeneratedData = MapGenerator.Generate(config);
            ReplaceTexture(ref elevationPreview, MapDebugVisualizer.RenderElevationMap(lastGeneratedData.tileMetas, lastGeneratedData.mapSize));
            ReplaceTexture(ref biomePreview, MapDebugVisualizer.RenderBiomeMap(lastGeneratedData.tileBiomes, lastGeneratedData.mapSize));
            ReplaceTexture(
                ref chunkPoiPreview,
                MapDebugVisualizer.RenderChunkOverlay(
                    lastGeneratedData.tileBiomes,
                    lastGeneratedData.chunks,
                    lastGeneratedData.pois,
                    lastGeneratedData.mapSize,
                    lastGeneratedData.chunkSize));

            poiCount = lastGeneratedData.pois.Count;
            fallbackPoiCount = 0;
            for (var i = 0; i < lastGeneratedData.pois.Count; i++)
            {
                if (lastGeneratedData.pois[i].status == POIStatus.PlacedFallback)
                {
                    fallbackPoiCount++;
                }
            }

            Repaint();
            Debug.Log($"已生成地图预览：{lastGeneratedData.mapSize}x{lastGeneratedData.mapSize}，点位={poiCount}，兜底放置={fallbackPoiCount}");
        }

        private void ClearPreview()
        {
            lastGeneratedData = null;
            poiCount = 0;
            fallbackPoiCount = 0;
            ReplaceTexture(ref elevationPreview, null);
            ReplaceTexture(ref biomePreview, null);
            ReplaceTexture(ref chunkPoiPreview, null);
            Repaint();
        }

        private static void ReplaceTexture(ref Texture2D target, Texture2D replacement)
        {
            if (target != null)
            {
                DestroyImmediate(target);
            }

            target = replacement;
        }
    }
}
#endif
