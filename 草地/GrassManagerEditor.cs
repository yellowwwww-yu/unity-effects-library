using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

[CustomEditor(typeof(GrassManager))]
public class GrassManagerEditor : Editor
{
    // ─── Inspector 绘制 ───
    public override void OnInspectorGUI()
    {
        GrassManager mgr = (GrassManager)target;

        // 基础序列化属性
        DrawDefaultInspector();

        EditorGUILayout.Space(10);

        // ★ 多边形工具按钮
        if (mgr.areaMode == GrassManager.GenerationArea.Polygon)
        {
            EditorGUILayout.LabelField("多边形工具", EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                $"当前多边形顶点：{mgr.transform.childCount} 个\n需要至少 3 个顶点（子物体）",
                mgr.transform.childCount >= 3 ? MessageType.Info : MessageType.Warning
            );

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("刷新多边形", GUILayout.Height(30)))
            {
                mgr.RefreshPolygonFromChildren();
                SceneView.RepaintAll();
            }
            if (GUILayout.Button("重新生成草地", GUILayout.Height(30)))
            {
                if (Application.isPlaying)
                {
                    mgr.Regenerate();
                }
                else
                {
                    EditorUtility.DisplayDialog(
                        "仅在运行模式下",
                        "重新生成草地需要在运行模式下执行。\n请点击 Play 按钮后重试。",
                        "确定"
                    );
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(5);

            // 选中所有子物体按钮
            if (GUILayout.Button("选中所有顶点物体", GUILayout.Height(20)))
            {
                List<GameObject> children = new List<GameObject>();
                foreach (Transform t in mgr.transform)
                    children.Add(t.gameObject);
                Selection.objects = children.ToArray();
            }
        }

        // 辅助线开关
        EditorGUILayout.Space(5);
        EditorGUILayout.LabelField("场景辅助线", EditorStyles.boldLabel);
        mgr.showHelperLines = EditorGUILayout.Toggle("显示辅助线", mgr.showHelperLines);
        if (mgr.showHelperLines)
        {
            mgr.helperMode = (GrassManager.HelperLineMode)EditorGUILayout.EnumPopup(
                "辅助线模式", mgr.helperMode);
            if (mgr.helperMode == GrassManager.HelperLineMode.Grid)
            {
                mgr.gridSpacing = EditorGUILayout.FloatField("网格间距", mgr.gridSpacing);
            }
            mgr.helperLineColor = EditorGUILayout.ColorField("辅助线颜色", mgr.helperLineColor);
        }
    }

    // ─── Scene 视图绘制 ───
    void OnSceneGUI()
    {
        GrassManager mgr = (GrassManager)target;

        if (!mgr.showHelperLines) return;

        Handles.color = mgr.helperLineColor;

        if (mgr.areaMode == GrassManager.GenerationArea.Polygon
            && mgr.transform.childCount >= 3)
        {
            DrawPolygon(mgr);
        }
        else
        {
            DrawRectangle(mgr);
        }
    }

    // ════════ 绘制矩形辅助 ════════
    void DrawRectangle(GrassManager mgr)
    {
        Transform t = mgr.transform;
        Vector3 center = t.position;
        float hw = mgr.areaSize.x * 0.5f;
        float hd = mgr.areaSize.y * 0.5f;

        // 四个角
        Vector3[] corners = new Vector3[5];
        corners[0] = center + new Vector3(-hw, 0, -hd);
        corners[1] = center + new Vector3( hw, 0, -hd);
        corners[2] = center + new Vector3( hw, 0,  hd);
        corners[3] = center + new Vector3(-hw, 0,  hd);
        corners[4] = corners[0]; // 闭合

        Color c = mgr.helperLineColor;

        // 填充
        if (mgr.helperMode >= GrassManager.HelperLineMode.Filled)
        {
            Handles.color = new Color(c.r, c.g, c.b, 0.15f);
            Handles.DrawSolidRectangleWithOutline(
                corners,
                new Color(c.r, c.g, c.b, 0.15f),
                Color.clear
            );
        }

        // 边框
        Handles.color = new Color(c.r, c.g, c.b, 0.8f);
        Handles.DrawAAPolyLine(4f, corners);

        // 网格
        if (mgr.helperMode == GrassManager.HelperLineMode.Grid)
        {
            DrawRectGrid(mgr, center, hw, hd, c);
        }

        // 顶点小球 + 标签
        Handles.color = Color.yellow;
        for (int i = 0; i < 4; i++)
        {
            float size = HandleUtility.GetHandleSize(corners[i]) * 0.08f;
            Handles.SphereHandleCap(0, corners[i], Quaternion.identity, size, EventType.Repaint);
            Handles.Label(corners[i] + Vector3.up * 0.3f, $"V{i}");
        }
    }

    void DrawRectGrid(GrassManager mgr, Vector3 center, float hw, float hd, Color c)
    {
        Handles.color = new Color(c.r, c.g, c.b, 0.2f);
        float spacing = mgr.gridSpacing;

        // 横向线（沿 X）
        for (float z = -hd; z <= hd; z += spacing)
        {
            Vector3 a = center + new Vector3(-hw, 0, z);
            Vector3 b = center + new Vector3( hw, 0, z);
            Handles.DrawLine(a, b);
        }
        // 纵向线（沿 Z）
        for (float x = -hw; x <= hw; x += spacing)
        {
            Vector3 a = center + new Vector3(x, 0, -hd);
            Vector3 b = center + new Vector3(x, 0,  hd);
            Handles.DrawLine(a, b);
        }
    }

    // ════════ 绘制多边形辅助 ════════
    void DrawPolygon(GrassManager mgr)
    {
        Transform t = mgr.transform;

        // 收集子物体位置（世界空间 XZ，Y 来自父物体）
        List<Vector3> worldVerts = new List<Vector3>();
        foreach (Transform child in t)
        {
            Vector3 local = child.localPosition;
            worldVerts.Add(t.TransformPoint(new Vector3(local.x, 0, local.z)));
        }

        int n = worldVerts.Count;
        Color c = mgr.helperLineColor;

        // ── 填充 ──
        if (mgr.helperMode >= GrassManager.HelperLineMode.Filled)
        {
            Handles.color = new Color(c.r, c.g, c.b, 0.12f);
            // 三角扇填充（仅凸多边形适用，凹多边形会出错但总比没有好）
            Vector3 v0 = worldVerts[0];
            for (int i = 1; i < n - 1; i++)
            {
                Handles.DrawAAConvexPolygon(v0, worldVerts[i], worldVerts[i + 1]);
            }
        }

        // ── 边框 ──
        Vector3[] border = new Vector3[n + 1];
        for (int i = 0; i < n; i++)
            border[i] = worldVerts[i];
        border[n] = worldVerts[0];

        Handles.color = new Color(c.r, c.g, c.b, 0.85f);
        Handles.DrawAAPolyLine(4f, border);

        // ── 网格（在多边形包围盒内） ──
        if (mgr.helperMode == GrassManager.HelperLineMode.Grid)
        {
            DrawPolygonGrid(mgr, worldVerts, c);
        }

        // ── 顶点处理 ──
        // ★ 关键：顶点可拖拽
        EditorGUI.BeginChangeCheck();

        List<Vector3> newWorldVerts = new List<Vector3>();
        for (int i = 0; i < n; i++)
        {
            // 拖拽手柄
            Handles.color = Color.yellow;
            float size = HandleUtility.GetHandleSize(worldVerts[i]) * 0.1f;

            // 自由移动手柄
            // 新（Unity 2020.3+ / 2021+ / 2022+ / 6）：
            Vector3 newPos = Handles.FreeMoveHandle(
                worldVerts[i],
                size,
                Vector3.zero,
                Handles.SphereHandleCap
            );
            newWorldVerts.Add(newPos);

            // 标签
            Handles.Label(worldVerts[i] + Vector3.up * 0.4f, $"[{i}]");

            // 如果是运行时，显示多边形名
            if (Application.isPlaying)
            {
                Handles.color = Color.white;
                Handles.Label(
                    worldVerts[i] + Vector3.up * 0.7f,
                    $"{t.GetChild(i).name}",
                    EditorStyles.miniLabel
                );
            }
        }

        // 如果有拖拽 → 更新子物体位置
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(mgr, "Move Polygon Vertex");
            for (int i = 0; i < n; i++)
            {
                Vector3 newLocal = t.InverseTransformPoint(newWorldVerts[i]);
                t.GetChild(i).localPosition = new Vector3(
                    newLocal.x,
                    t.GetChild(i).localPosition.y,
                    newLocal.z
                );
                // 防止 Y 轴漂移
                t.GetChild(i).localPosition = new Vector3(
                    t.GetChild(i).localPosition.x,
                    0,
                    t.GetChild(i).localPosition.z
                );
            }
            // 标记为修改并刷新多边形
            EditorUtility.SetDirty(mgr);
            if (Application.isPlaying)
            {
                mgr.RefreshPolygonFromChildren();
                mgr.Regenerate();
            }
            SceneView.RepaintAll();
        }

        // ── 边上的中点标注 ──
        Handles.color = new Color(c.r, c.g, c.b, 0.3f);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector3 mid = (worldVerts[i] + worldVerts[j]) * 0.5f;
            float midSize = HandleUtility.GetHandleSize(mid) * 0.04f;
            Handles.DotHandleCap(0, mid, Quaternion.identity, midSize, EventType.Repaint);
        }
    }

    void DrawPolygonGrid(GrassManager mgr, List<Vector3> verts, Color c)
    {
        // 简化版：在多边形的包围盒内画网格线
        Bounds bounds = new Bounds(verts[0], Vector3.zero);
        foreach (var v in verts)
            bounds.Encapsulate(v);

        Handles.color = new Color(c.r, c.g, c.b, 0.15f);
        float spacing = mgr.gridSpacing;

        // 横向（沿 X）
        for (float x = bounds.min.x; x <= bounds.max.x; x += spacing)
        {
            Vector3 a = new Vector3(x, bounds.center.y, bounds.min.z);
            Vector3 b = new Vector3(x, bounds.center.y, bounds.max.z);
            Handles.DrawLine(a, b);
        }
        // 纵向（沿 Z）
        for (float z = bounds.min.z; z <= bounds.max.z; z += spacing)
        {
            Vector3 a = new Vector3(bounds.min.x, bounds.center.y, z);
            Vector3 b = new Vector3(bounds.max.x, bounds.center.y, z);
            Handles.DrawLine(a, b);
        }
    }

    // ─── 始终显示 ───
    [DrawGizmo(GizmoType.NotInSelectionHierarchy | GizmoType.InSelectionHierarchy)]
    static void DrawGizmoAlways(GrassManager mgr, GizmoType gizmoType)
    {
        // 如果没有选中，也画一个淡淡的轮廓
        if (Selection.activeGameObject == mgr.gameObject) return; // 选中时 OnSceneGUI 已经画了

        if (!mgr.showHelperLines) return;

        Color c = mgr.helperLineColor;
        c.a *= 0.3f;
        Handles.color = c;

        if (mgr.areaMode == GrassManager.GenerationArea.Polygon
            && mgr.transform.childCount >= 3)
        {
            List<Vector3> verts = new List<Vector3>();
            foreach (Transform child in mgr.transform)
            {
                Vector3 local = child.localPosition;
                verts.Add(mgr.transform.TransformPoint(new Vector3(local.x, 0, local.z)));
            }
            Vector3[] border = new Vector3[verts.Count + 1];
            for (int i = 0; i < verts.Count; i++)
                border[i] = verts[i];
            border[verts.Count] = verts[0];
            Handles.DrawAAPolyLine(2f, border);
        }
        else
        {
            Vector3 center = mgr.transform.position;
            float hw = mgr.areaSize.x * 0.5f;
            float hd = mgr.areaSize.y * 0.5f;
            Vector3[] corners = new Vector3[5];
            corners[0] = center + new Vector3(-hw, 0, -hd);
            corners[1] = center + new Vector3( hw, 0, -hd);
            corners[2] = center + new Vector3( hw, 0,  hd);
            corners[3] = center + new Vector3(-hw, 0,  hd);
            corners[4] = corners[0];
            Handles.DrawAAPolyLine(2f, corners);
        }
    }
}