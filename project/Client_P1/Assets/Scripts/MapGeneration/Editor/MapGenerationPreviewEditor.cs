#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace AIGameDesign.MapGeneration.Editor
{
    [CustomEditor(typeof(MapGenerationPreview))]
    public class MapGenerationPreviewEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var preview = (MapGenerationPreview)target;
            Undo.RecordObject(preview, "修改地图生成预览配置");

            EditorGUILayout.LabelField("生成配置", EditorStyles.boldLabel);
            if (MapGenerationConfigEditorGUI.DrawConfig(preview.config))
            {
                EditorUtility.SetDirty(preview);
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("生成结果", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("高度图", preview.ElevationPreview, typeof(Texture2D), false);
                EditorGUILayout.ObjectField("群系图", preview.BiomePreview, typeof(Texture2D), false);
                EditorGUILayout.ObjectField("区块与点位", preview.ChunkPoiPreview, typeof(Texture2D), false);
                EditorGUILayout.IntField("点位数量", preview.PoiCount);
                EditorGUILayout.IntField("兜底放置", preview.FallbackPoiCount);
            }

            if (GUILayout.Button("打开编辑器窗口"))
            {
                MapGenerationPreviewWindow.Open();
            }

            if (GUILayout.Button("生成地图预览"))
            {
                preview.GeneratePreview();
                EditorUtility.SetDirty(preview);
            }

            DrawPreview("高度图", preview.ElevationPreview);
            DrawPreview("群系图", preview.BiomePreview);
            DrawPreview("区块与点位", preview.ChunkPoiPreview);

            if (preview.PoiCount > 0)
            {
                EditorGUILayout.HelpBox($"点位：{preview.PoiCount} | 兜底放置：{preview.FallbackPoiCount}", MessageType.Info);
            }
        }

        private static void DrawPreview(string label, Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            var rect = GUILayoutUtility.GetAspectRect(1f, GUILayout.MinWidth(128), GUILayout.MaxHeight(256));
            EditorGUI.DrawPreviewTexture(rect, texture, null, ScaleMode.ScaleToFit);
        }
    }
}
#endif
