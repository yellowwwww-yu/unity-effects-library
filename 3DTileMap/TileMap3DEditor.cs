using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

/// <summary>
/// Tilemap3D 的自定义 Inspector + Scene 视图瓦片绘制工具
/// </summary>
[CustomEditor(typeof(Tilemap3D))]
public class Tilemap3DEditor : Editor
{
    private Tilemap3D tilemap;
    private static bool s_PaintMode = false;
    private static int s_CurrentLayer = 0; // 当前编辑的 Y 层

    // 预览用
    private Vector3Int? m_PreviewCell;
    private bool m_IsDeleteMode = false;

    // 快捷键切换层的键
    private const KeyCode LayerUpKey = KeyCode.RightBracket;   // ]
    private const KeyCode LayerDownKey = KeyCode.LeftBracket;  // [

    // SessionState key 用于跨重载保持状态
    private const string PAINT_MODE_KEY = "Tilemap3D_PaintMode";
    private const string CURRENT_LAYER_KEY = "Tilemap3D_CurrentLayer";

    private void OnEnable()
    {
        tilemap = (Tilemap3D)target;
        s_PaintMode = SessionState.GetBool(PAINT_MODE_KEY, false);
        s_CurrentLayer = SessionState.GetInt(CURRENT_LAYER_KEY, 0);
    }

    // ==================== Inspector GUI ====================

    public override void OnInspectorGUI()
    {
        // 绘制默认 Inspector（显示 tile count 等序列化信息）
        DrawDefaultInspector();

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("3D Tilemap 工具", EditorStyles.boldLabel);

        // 绘制模式切换
        EditorGUI.BeginChangeCheck();
        s_PaintMode = EditorGUILayout.Toggle("启用绘制模式", s_PaintMode);
        if (EditorGUI.EndChangeCheck())
        {
            SessionState.SetBool(PAINT_MODE_KEY, s_PaintMode);
            SceneView.RepaintAll();
        }

        if (s_PaintMode)
        {
            EditorGUILayout.HelpBox(
                "绘制模式已启用\n" +
                "? 左键点击：放置瓦片\n" +
                "? Shift + 左键：删除瓦片\n" +
                "? [ / ]：切换编辑层\n" +
                "? 选中 Tilemap3D 后在 Scene 视图中操作",
                MessageType.Info);
        }

        // 当前编辑层
        EditorGUI.BeginChangeCheck();
        string axisName = GetHeightAxisIndex() switch { 0 => "X", 1 => "Y", 2 => "Z", _ => "Y" };
        s_CurrentLayer = EditorGUILayout.IntField($"当前编辑层 ({axisName})", s_CurrentLayer);
        if (EditorGUI.EndChangeCheck())
        {
            SessionState.SetInt(CURRENT_LAYER_KEY, s_CurrentLayer);
            SceneView.RepaintAll();
        }

        EditorGUILayout.Space(10);

        // 操作按钮
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("刷新所有瓦片", GUILayout.Height(30)))
        {
            Undo.RecordObject(tilemap, "Refresh Tiles");
            tilemap.RefreshAllInstances();
            EditorUtility.SetDirty(tilemap);
        }
        GUI.backgroundColor = Color.red;
        if (GUILayout.Button("清除所有瓦片", GUILayout.Height(30)))
        {
            if (EditorUtility.DisplayDialog("确认清除",
                $"确定要删除所有 {tilemap.TileCount} 个瓦片吗？此操作可撤销。",
                "确定", "取消"))
            {
                Undo.RecordObject(tilemap, "Clear All Tiles");
                tilemap.ClearAllTiles();
                EditorUtility.SetDirty(tilemap);
                SceneView.RepaintAll();
            }
        }
        GUI.backgroundColor = Color.white;
        EditorGUILayout.EndHorizontal();

        // 快捷按钮
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("上一层 ↑", GUILayout.Height(25)))
        {
            s_CurrentLayer++;
            SessionState.SetInt(CURRENT_LAYER_KEY, s_CurrentLayer);
            SceneView.RepaintAll();
        }
        if (GUILayout.Button("下一层 ↓", GUILayout.Height(25)))
        {
            s_CurrentLayer--;
            SessionState.SetInt(CURRENT_LAYER_KEY, s_CurrentLayer);
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndHorizontal();

        // 统计信息
        EditorGUILayout.Space(5);
        EditorGUILayout.LabelField($"瓦片总数: {tilemap.TileCount}");
    }

    // ==================== Scene 视图 ====================

    private void OnSceneGUI()
    {
        if (!s_PaintMode) return;

        // 确保只有在 Tilemap3D 被选中时才处理
        if (Selection.activeGameObject != tilemap.gameObject &&
            !IsSelectedInMulti())
            return;

        Event e = Event.current;
        int controlID = GUIUtility.GetControlID(FocusType.Passive);

        // 处理快捷键
        if (e.type == EventType.KeyDown && e.keyCode == LayerUpKey)
        {
            s_CurrentLayer++;
            SessionState.SetInt(CURRENT_LAYER_KEY, s_CurrentLayer);
            e.Use();
            SceneView.RepaintAll();
            return;
        }
        if (e.type == EventType.KeyDown && e.keyCode == LayerDownKey)
        {
            s_CurrentLayer--;
            SessionState.SetInt(CURRENT_LAYER_KEY, s_CurrentLayer);
            e.Use();
            SceneView.RepaintAll();
            return;
        }
        // Escape 退出绘制模式
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            s_PaintMode = false;
            SessionState.SetBool(PAINT_MODE_KEY, false);
            e.Use();
            SceneView.RepaintAll();
            Repaint(); // 刷新 Inspector
            return;
        }

        // 计算当前鼠标在网格上的位置
        Ray worldRay = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        Vector3? hitPoint = RaycastGridPlane(worldRay, s_CurrentLayer);

        m_PreviewCell = null;
        m_IsDeleteMode = e.shift;

        if (hitPoint.HasValue)
        {
            Vector3Int cell = tilemap.WorldToCell(hitPoint.Value);
            m_PreviewCell = cell;

            // 绘制预览
            DrawPreview(cell, m_IsDeleteMode);

            // 处理点击
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button == 0 && !e.alt)
                    {
                        if (m_IsDeleteMode)
                        {
                            // 删除瓦片
                            if (tilemap.HasTile(cell))
                            {
                                Undo.RecordObject(tilemap, "Erase 3D Tile");
                                tilemap.ClearTile(cell);
                                EditorUtility.SetDirty(tilemap);
                            }
                        }
                        else
                        {
                            // 放置瓦片
                            Tile3DAsset selectedTile = Tile3DPaletteWindow.SelectedTile;
                            if (selectedTile != null && !tilemap.HasTile(cell))
                            {
                                Undo.RecordObject(tilemap, "Paint 3D Tile");
                                int rotation = Tile3DPaletteWindow.SelectedRotation;
                                tilemap.SetTile(cell, selectedTile, rotation);
                                EditorUtility.SetDirty(tilemap);
                            }
                        }
                        e.Use();
                        SceneView.RepaintAll();
                    }
                    break;

                case EventType.Layout:
                    HandleUtility.AddDefaultControl(controlID);
                    break;
            }
        }

        // 不断重绘 Scene 视图以更新预览
        if (e.type == EventType.MouseMove)
            SceneView.RepaintAll();

        // 绘制当前层指示器
        DrawLayerIndicator(s_CurrentLayer);
    }

    private bool IsSelectedInMulti()
    {
        foreach (var go in Selection.gameObjects)
        {
            if (go == tilemap.gameObject) return true;
        }
        return false;
    }

    /// <summary>
    /// 计算射线与当前编辑层水平面的交点
    /// </summary>
    private Vector3? RaycastGridPlane(Ray ray, int layerY)
    {
        // 使用自动适配的 cell 坐标来定位水平面
        Vector3Int sampleCell = GetSampleCellForLayer(layerY);
        Vector3 planePoint = tilemap.CellToWorld(sampleCell);
        Vector3 planeNormal = tilemap.Grid.transform.up;

        float denom = Vector3.Dot(ray.direction, planeNormal);
        if (Mathf.Abs(denom) < 1e-6f)
            return null;

        float t = Vector3.Dot(planePoint - ray.origin, planeNormal) / denom;
        if (t <= 0)
            return null;

        return ray.origin + ray.direction * t;
}

    /// <summary>
    /// 绘制瓦片预览（半透明或线框）
    /// </summary>
    private void DrawPreview(Vector3Int cell, bool isDelete)
    {
        Vector3 center = tilemap.CellToWorld(cell);  // 现在正确返回 cell 中心
        Vector3 cellSize = tilemap.Grid.cellSize;
        Vector3 size = cellSize * 0.9f;

        // 选择颜色
        Color faceColor;
        Color wireColor;
        if (isDelete)
        {
            faceColor = new Color(1f, 0.2f, 0.2f, 0.25f);
            wireColor = new Color(1f, 0.2f, 0.2f, 0.8f);
        }
        else if (tilemap.HasTile(cell))
        {
            faceColor = new Color(1f, 1f, 0.2f, 0.2f);
            wireColor = new Color(1f, 1f, 0.2f, 0.6f);
        }
        else
        {
            Tile3DAsset selected = Tile3DPaletteWindow.SelectedTile;
            if (selected != null)
            {
                faceColor = new Color(0.3f, 0.8f, 0.3f, 0.3f);
                wireColor = new Color(0.3f, 0.8f, 0.3f, 0.9f);
            }
            else
            {
                faceColor = new Color(0.5f, 0.5f, 0.5f, 0.15f);
                wireColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            }
        }

        // 绘制半透明面
        Handles.color = faceColor;
        Handles.CubeHandleCap(0, center, Quaternion.identity, size.x, EventType.Repaint);

        // 绘制线框
        Handles.color = wireColor;
        Handles.DrawWireCube(center, size);

        // 如果该位置已有瓦片，绘制其资产名称
        if (tilemap.HasTile(cell))
        {
            Tile3DAsset existing = tilemap.GetTile(cell);
            if (existing != null)
            {
                GUIStyle style = new GUIStyle(EditorStyles.label);
                style.normal.textColor = Color.yellow;
                style.fontSize = 11;
                Handles.Label(center + Vector3.up * size.y * 0.6f,
                    $"{existing.displayName}\n[Shift+点击删除]",
                    style);
            }
        }
    }

    /// <summary>
    /// 在 Scene 视图中绘制当前编辑层的水平参考面
    /// </summary>
    private void DrawLayerIndicator(int layerY)
    {
        Vector3Int sampleCell = GetSampleCellForLayer(layerY);
        Vector3 center = tilemap.CellToWorld(sampleCell);
        Vector3 planeNormal = tilemap.Grid.transform.up;
        Vector3 right = tilemap.Grid.transform.right;
        Vector3 forward = tilemap.Grid.transform.forward;

        float extent = 10f;
        Vector3[] verts = new Vector3[4]
        {
            center - right * extent - forward * extent,
            center + right * extent - forward * extent,
            center + right * extent + forward * extent,
            center - right * extent + forward * extent,
        };

        Handles.color = new Color(0.4f, 0.7f, 1f, 0.3f);
        Handles.DrawSolidRectangleWithOutline(verts,
            new Color(0.4f, 0.7f, 1f, 0.1f),
            new Color(0.4f, 0.7f, 1f, 0.3f));

        // 标签
        string axisName = GetHeightAxisIndex() switch { 0 => "X", 1 => "Y", 2 => "Z", _ => "Y" };
        GUIStyle labelStyle = new GUIStyle(EditorStyles.boldLabel);
        labelStyle.normal.textColor = new Color(0.4f, 0.8f, 1f, 0.9f);
        Handles.Label(center + forward * extent, $"编辑层 {axisName}={layerY}", labelStyle);
    }

    /// <summary>
    /// 自动检测 Grid 中哪个 cell 坐标轴对应世界 Y 轴（高度）
    /// 返回 0 (X), 1 (Y), 2 (Z)
    /// </summary>
    private int GetHeightAxisIndex()
    {
        Grid grid = tilemap.Grid;
        Vector3 origin = grid.CellToWorld(Vector3Int.zero);
        float bestDot = -1f;
        int bestAxis = 1; // 默认 Y

        for (int i = 0; i < 3; i++)
        {
            Vector3Int offset = Vector3Int.zero;
            offset[i] = 1;
            Vector3 dir = (grid.CellToWorld(offset) - origin).normalized;
            float dot = Mathf.Abs(Vector3.Dot(dir, grid.transform.up));
            if (dot > bestDot)
            {
                bestDot = dot;
                bestAxis = i;
            }
        }
        return bestAxis;
    }

    /// <summary>
    /// 构造一个 cell 坐标，其高度分量等于给定层，其余分量为 0（用于平面定位）
    /// </summary>
    private Vector3Int GetSampleCellForLayer(int layer)
    {
        int heightAxis = GetHeightAxisIndex();
        Vector3Int cell = Vector3Int.zero;
        cell[heightAxis] = layer;
        return cell;
    }
}