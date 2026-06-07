using UnityEngine;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 多边形森林生成器（分阶段生成，灌木可长在树下）
/// 
/// 【核心机制】
/// - 按 generationPhase 从小到大依次生成各类植被
/// - 同阶段内物体保持 minSpacing 的最小间距
/// - 可选择是否避开早期阶段物体（avoidEarlierPhases）
/// - 灌木/花朵关闭避让即可自然出现在树下
/// 
/// 【推荐配置】
/// 树木:  phase=0, minSpacing=5,   avoidEarlierPhases=off
/// 灌木:  phase=1, minSpacing=1.5, avoidEarlierPhases=off  ← 可长在树下
/// 花朵:  phase=2, minSpacing=0.5, avoidEarlierPhases=off  ← 可长在树下/灌木旁
/// </summary>
public class PolygonForestGenerator : MonoBehaviour
{
    [System.Serializable]
    public class VegetationCategory
    {
        [Tooltip("类别名称，仅用于识别")]
        public string categoryName = "Category";

        [Tooltip("是否参与生成")]
        public bool enabled = true;

        [Tooltip("该类别包含的预制体列表")]
        public List<GameObject> prefabs = new List<GameObject>();

        [Tooltip("预制体权重（与prefabs等长，留空则等概率）")]
        public List<float> weights = new List<float>();

        [Tooltip("该类别在总数量中的相对权重（越大占比越高）")]
        public float relativeWeight = 1f;

        [Tooltip("缩放范围 (Min, Max)")]
        public Vector2 scaleRange = new Vector2(0.8f, 1.2f);

        [Tooltip("是否随机旋转")]
        public bool useRandomRotation = true;

        [Tooltip("绕Y轴旋转角度范围")]
        public Vector2 rotationRange = new Vector2(-15f, 15f);

        [Header("── 间距与阶段 ──")]
        [Tooltip("生成阶段（0=首先生成如树木，1=然后如灌木，2=最后如花朵）。阶段越小越先生成。")]
        public int generationPhase = 0;

        [Tooltip("同类别物体之间的最小间距（世界单位）。泊松圆盘采样的半径。")]
        public float minSpacing = 2f;

        [Tooltip("是否避开早期阶段（阶段值更小）的物体。\n关闭后灌木/花朵可生长在树下。")]
        public bool avoidEarlierPhases = false;

        [Tooltip("避开早期阶段物体的距离（仅当avoidEarlierPhases=true时生效）")]
        public float avoidDistance = 3f;
    }

    [Header("植被类别（可自由增删）")]
    public List<VegetationCategory> categories = new List<VegetationCategory>();

    [Tooltip("目标生成物体总数（所有类别合计）")]
    public int totalObjectCount = 200;

    [Header("纯随机微调（纯随机模式时生效）")]
    [Range(0f, 0.5f)]
    public float randomOffset = 0f;

    [Header("高度设置")]
    public bool placeOnGround = true;
    public LayerMask groundLayer = ~0;
    public float raycastStartY = 500f;
    public float raycastMaxDistance = 1000f;
    public float fixedHeight = 0f;

    [Header("多边形顶点（从子对象自动读取）")]
    public List<Vector3> polygonPoints = new List<Vector3>();

    [Header("调试")]
    public bool alwaysShowPolygon = true;

    // 内部
    private Transform container;

    #region 顶点读取 & Gizmos

    [ContextMenu("从子对象读取顶点")]
    public void ReadPointsFromChildren()
    {
        polygonPoints.Clear();
        foreach (Transform child in transform)
        {
            if (child.name == "GeneratedForest") continue;
            polygonPoints.Add(child.position);
        }
        Debug.Log($"已从 {polygonPoints.Count} 个子对象读取顶点坐标。");
    }

    private List<Vector3> GetCurrentPoints()
    {
        List<Vector3> pts = new List<Vector3>();
        foreach (Transform child in transform)
        {
            if (child.name == "GeneratedForest") continue;
            pts.Add(child.position);
        }
        return pts.Count >= 3 ? pts : polygonPoints;
    }

    private void OnDrawGizmos()
    {
        if (!alwaysShowPolygon) return;
        List<Vector3> pts = GetCurrentPoints();
        if (pts.Count < 2) return;
        Gizmos.color = new Color(0.3f, 1f, 0.3f, 0.8f);
        for (int i = 0; i < pts.Count; i++)
        {
            int next = (i + 1) % pts.Count;
            Gizmos.DrawLine(pts[i], pts[next]);
        }
    }

    private void OnDrawGizmosSelected()
    {
        List<Vector3> pts = GetCurrentPoints();
        if (pts.Count == 0) return;
        for (int i = 0; i < pts.Count; i++)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(pts[i], 0.25f);
        }
        if (pts.Count >= 3)
        {
            Gizmos.color = new Color(0f, 1f, 0f, 0.15f);
            DrawFilledPolygonGizmo(pts);
        }
    }

    private void DrawFilledPolygonGizmo(List<Vector3> pts)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var p in pts) { if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x; if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z; }
        List<Vector2> poly2D = new List<Vector2>();
        foreach (var p in pts) poly2D.Add(new Vector2(p.x, p.z));
        float step = 0.5f;
        for (float z = minZ; z <= maxZ; z += step)
        {
            List<float> inters = new List<float>();
            for (int i = 0, j = poly2D.Count - 1; i < poly2D.Count; j = i++)
            {
                float yi = poly2D[i].y, yj = poly2D[j].y;
                if ((yi <= z && yj > z) || (yj <= z && yi > z))
                {
                    float xi = poly2D[i].x, xj = poly2D[j].x;
                    inters.Add(xi + (z - yi) / (yj - yi) * (xj - xi));
                }
            }
            inters.Sort();
            for (int k = 0; k + 1 < inters.Count; k += 2)
                Gizmos.DrawLine(new Vector3(inters[k], pts[0].y, z), new Vector3(inters[k + 1], pts[0].y, z));
        }
    }

    #endregion

    #region 生成入口

    [ContextMenu("生成森林")]
    public void GenerateForest()
    {
        // 收集启用的类别
        List<VegetationCategory> enabledCats = new List<VegetationCategory>();
        foreach (var c in categories)
            if (c.enabled && c.prefabs.Count > 0)
                enabledCats.Add(c);

        if (enabledCats.Count == 0)
        {
            Debug.LogError("? 请至少启用一个类别并为其添加预制体！");
            return;
        }

        ReadPointsFromChildren();
        if (polygonPoints.Count < 3)
        {
            Debug.LogError("? 至少需要3个顶点！请在该物体下创建至少3个子对象并摆放。");
            return;
        }

        PrepareContainer();

        // 2D 多边形与包围盒
        List<Vector2> poly2D = new List<Vector2>();
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var p in polygonPoints)
        {
            poly2D.Add(new Vector2(p.x, p.z));
            if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
            if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
        }
        float avgY = 0f;
        foreach (var p in polygonPoints) avgY += p.y;
        avgY /= polygonPoints.Count;

        // ── 按阶段排序类别 ──
        // 先按 generationPhase 分组，同阶段内保持原始顺序
        var sortedCats = enabledCats
            .Select((cat, originalIndex) => new { cat, originalIndex })
            .OrderBy(x => x.cat.generationPhase)
            .ThenBy(x => x.originalIndex)
            .ToList();

        // ── 计算总权重 ──
        float totalWeight = 0f;
        foreach (var item in sortedCats)
            totalWeight += item.cat.relativeWeight;

        // ── 全局已放置点列表（用于分阶段避让检查） ──
        // 每个条目: (位置, 所属阶段)
        List<Vector2> allPlacedPoints = new List<Vector2>();
        List<int> allPlacedPhases = new List<int>();

        // ── 存储每个类别的生成结果 ──
        // 因为 sortedCats 的顺序可能和 enabledCats 不同，需要映射回去
        Dictionary<int, List<Vector2>> pointsByCategory = new Dictionary<int, List<Vector2>>();
        for (int i = 0; i < enabledCats.Count; i++)
            pointsByCategory[i] = new List<Vector2>();

        int generatedTotal = 0;

        // ── 逐类别生成 ──
        foreach (var item in sortedCats)
        {
            VegetationCategory cat = item.cat;
            int originalIndex = item.originalIndex;

            // 计算该类别目标数量
            int targetCount = Mathf.RoundToInt(totalObjectCount * cat.relativeWeight / totalWeight);
            if (targetCount <= 0) targetCount = 1;

            // 为该类别运行泊松圆盘采样
            List<Vector2> newPoints = PoissonDiskForCategory(
                poly2D, minX, maxX, minZ, maxZ,
                cat, targetCount,
                allPlacedPoints, allPlacedPhases);

            // 将这些点加入全局列表
            foreach (var pt in newPoints)
            {
                allPlacedPoints.Add(pt);
                allPlacedPhases.Add(cat.generationPhase);
            }

            pointsByCategory[originalIndex] = newPoints;
            generatedTotal += newPoints.Count;
        }

        // ── 实例化所有物体 ──
        int instantiated = 0;
        for (int i = 0; i < enabledCats.Count; i++)
        {
            VegetationCategory cat = enabledCats[i];
            List<Vector2> pts = pointsByCategory[i];

            foreach (var pt in pts)
            {
                float y = fixedHeight;
                if (placeOnGround)
                {
                    Ray ray = new Ray(new Vector3(pt.x, raycastStartY, pt.y), Vector3.down);
                    if (Physics.Raycast(ray, out RaycastHit hit, raycastMaxDistance, groundLayer))
                        y = hit.point.y;
                    else
                        y = avgY;
                }

                Vector3 worldPos = new Vector3(pt.x, y, pt.y);
                Quaternion rot = Quaternion.identity;
                if (cat.useRandomRotation)
                    rot = Quaternion.Euler(0f, Random.Range(cat.rotationRange.x, cat.rotationRange.y), 0f);
                float scale = Random.Range(cat.scaleRange.x, cat.scaleRange.y);
                GameObject prefab = ChoosePrefab(cat);
                if (prefab != null)
                {
                    GameObject obj = Instantiate(prefab, worldPos, rot, container);
                    obj.transform.localScale = Vector3.one * scale;
                    instantiated++;
                }
            }
        }

        Debug.Log($"? 森林生成完毕：共 {instantiated} 个物体，" +
                  $"{enabledCats.Count} 个类别，" +
                  $"阶段分布=[{string.Join(", ", sortedCats.Select(x => $"{x.cat.categoryName}(P{x.cat.generationPhase})"))}]。");
    }

    [ContextMenu("清除森林")]
    public void ClearForest()
    {
        Transform exist = transform.Find("GeneratedForest");
        if (exist != null) DestroyImmediate(exist.gameObject);
        Debug.Log("? 已清除所有生成的植被。");
    }

    private void PrepareContainer()
    {
        Transform exist = transform.Find("GeneratedForest");
        if (exist != null) DestroyImmediate(exist.gameObject);
        GameObject go = new GameObject("GeneratedForest");
        go.transform.SetParent(transform);
        go.transform.localPosition = Vector3.zero;
        container = go.transform;
    }

    #endregion

    #region 核心：分阶段泊松圆盘采样

    /// <summary>
    /// 为单个类别运行泊松圆盘采样，检查规则：
    /// - 候选点与同类别已放置点的距离 >= minSpacing
    /// - 候选点与早期阶段点的距离 >= avoidDistance（如果 avoidEarlierPhases=true）
    /// - 候选点与同阶段其他类别点的距离 >= minSpacing（保守处理）
    /// </summary>
    private List<Vector2> PoissonDiskForCategory(
        List<Vector2> poly,
        float minX, float maxX, float minZ, float maxZ,
        VegetationCategory cat, int targetCount,
        List<Vector2> allExistingPoints, List<int> allExistingPhases)
    {
        float radius = cat.minSpacing;
        float cellSize = radius / Mathf.Sqrt(2f);
        int gridW = Mathf.Max(1, Mathf.CeilToInt((maxX - minX) / cellSize));
        int gridH = Mathf.Max(1, Mathf.CeilToInt((maxZ - minZ) / cellSize));

        // 网格：-1 表示空，>=0 表示 newPoints 中的索引
        int[,] grid = new int[gridW, gridH];
        for (int x = 0; x < gridW; x++)
            for (int z = 0; z < gridH; z++)
                grid[x, z] = -1;

        // 为该类别新生成的点
        List<Vector2> newPoints = new List<Vector2>();
        List<Vector2> active = new List<Vector2>();

        int catPhase = cat.generationPhase;
        float minSpacingSq = radius * radius;
        float avoidDistSq = cat.avoidDistance * cat.avoidDistance;

        // ── 寻找第一个有效点 ──
        Vector2 first = FindFirstValidPoint(poly, minX, maxX, minZ, maxZ,
            allExistingPoints, allExistingPhases, cat);
        if (first.x == float.MaxValue)
            return newPoints; // 无法放置

        AddPointToCategory(first, grid, minX, minZ, cellSize, newPoints, active);

        // ── 主循环 ──
        int maxAttemptsPerPoint = 30;
        while (active.Count > 0 && newPoints.Count < targetCount)
        {
            int idx = Random.Range(0, active.Count);
            Vector2 center = active[idx];
            bool found = false;

            for (int k = 0; k < maxAttemptsPerPoint; k++)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                float dist = Random.Range(radius, 2f * radius);
                Vector2 candidate = new Vector2(
                    center.x + Mathf.Cos(angle) * dist,
                    center.y + Mathf.Sin(angle) * dist);

                // 包围盒检查
                if (candidate.x < minX || candidate.x > maxX ||
                    candidate.y < minZ || candidate.y > maxZ)
                    continue;

                // 多边形检查
                if (!IsPointInPolygon(poly, candidate))
                    continue;

                // 网格坐标
                int gx = Mathf.FloorToInt((candidate.x - minX) / cellSize);
                int gz = Mathf.FloorToInt((candidate.y - minZ) / cellSize);

                // ── 检查与同类别点的距离 ──
                bool valid = true;
                for (int dx = -2; dx <= 2 && valid; dx++)
                {
                    for (int dz = -2; dz <= 2 && valid; dz++)
                    {
                        int nx = gx + dx, nz = gz + dz;
                        if (nx >= 0 && nx < gridW && nz >= 0 && nz < gridH)
                        {
                            int ptIdx = grid[nx, nz];
                            if (ptIdx != -1)
                            {
                                if ((candidate - newPoints[ptIdx]).sqrMagnitude < minSpacingSq)
                                {
                                    valid = false;
                                }
                            }
                        }
                    }
                }
                if (!valid) continue;

                // ── 检查与全局已存在点的距离（早期阶段 & 同阶段其他类别） ──
                for (int i = 0; i < allExistingPoints.Count && valid; i++)
                {
                    int otherPhase = allExistingPhases[i];
                    float requiredDistSq;

                    if (otherPhase < catPhase)
                    {
                        // 早期阶段的点
                        if (!cat.avoidEarlierPhases)
                            continue; // 允许靠近
                        requiredDistSq = avoidDistSq;
                    }
                    else if (otherPhase == catPhase)
                    {
                        // 同阶段（其他类别已放置的点）
                        requiredDistSq = minSpacingSq; // 使用当前类别的间距
                    }
                    else
                    {
                        // 后期阶段——不应出现（因为我们按阶段顺序生成）
                        continue;
                    }

                    if ((candidate - allExistingPoints[i]).sqrMagnitude < requiredDistSq)
                    {
                        valid = false;
                    }
                }

                if (valid)
                {
                    AddPointToCategory(candidate, grid, minX, minZ, cellSize, newPoints, active);
                    found = true;
                    break;
                }
            }

            if (!found)
                active.RemoveAt(idx);
        }

        return newPoints;
    }

    /// <summary>
    /// 寻找多边形内第一个有效点（满足所有间距约束）
    /// </summary>
    private Vector2 FindFirstValidPoint(List<Vector2> poly, float minX, float maxX, float minZ, float maxZ,
        List<Vector2> existingPoints, List<int> existingPhases, VegetationCategory cat)
    {
        float minSpacingSq = cat.minSpacing * cat.minSpacing;
        float avoidDistSq = cat.avoidDistance * cat.avoidDistance;
        int catPhase = cat.generationPhase;

        // 先试包围盒中心
        Vector2 mid = new Vector2((minX + maxX) / 2f, (minZ + maxZ) / 2f);
        if (IsPointInPolygon(poly, mid) && IsValidAgainstExisting(mid, existingPoints, existingPhases, catPhase, minSpacingSq, avoidDistSq, cat.avoidEarlierPhases))
            return mid;

        // 随机尝试
        for (int i = 0; i < 300; i++)
        {
            Vector2 rp = new Vector2(Random.Range(minX, maxX), Random.Range(minZ, maxZ));
            if (IsPointInPolygon(poly, rp) && IsValidAgainstExisting(rp, existingPoints, existingPhases, catPhase, minSpacingSq, avoidDistSq, cat.avoidEarlierPhases))
                return rp;
        }
        return new Vector2(float.MaxValue, float.MaxValue);
    }

    private bool IsValidAgainstExisting(Vector2 pt, List<Vector2> existing, List<int> phases,
        int myPhase, float minSpacingSq, float avoidDistSq, bool avoidEarlier)
    {
        for (int i = 0; i < existing.Count; i++)
        {
            int otherPhase = phases[i];
            float requiredSq;
            if (otherPhase < myPhase)
            {
                if (!avoidEarlier) continue;
                requiredSq = avoidDistSq;
            }
            else if (otherPhase == myPhase)
            {
                requiredSq = minSpacingSq;
            }
            else continue;

            if ((pt - existing[i]).sqrMagnitude < requiredSq)
                return false;
        }
        return true;
    }

    private void AddPointToCategory(Vector2 pt, int[,] grid, float minX, float minZ, float cellSize,
        List<Vector2> points, List<Vector2> active)
    {
        points.Add(pt);
        int gx = Mathf.FloorToInt((pt.x - minX) / cellSize);
        int gz = Mathf.FloorToInt((pt.y - minZ) / cellSize);
        grid[gx, gz] = points.Count - 1;
        active.Add(pt);
    }

    #endregion

    #region 辅助函数

    private bool IsPointInPolygon(List<Vector2> poly, Vector2 p)
    {
        bool inside = false;
        int j = poly.Count - 1;
        for (int i = 0; i < poly.Count; j = i++)
        {
            if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                inside = !inside;
        }
        return inside;
    }

    private GameObject ChoosePrefab(VegetationCategory cat)
    {
        if (cat.prefabs.Count == 0) return null;
        List<float> w = new List<float>();
        if (cat.weights != null && cat.weights.Count == cat.prefabs.Count)
        {
            foreach (var f in cat.weights) w.Add(Mathf.Max(0f, f));
        }
        else
        {
            for (int i = 0; i < cat.prefabs.Count; i++) w.Add(1f);
        }
        float sum = 0f;
        foreach (var v in w) sum += v;
        if (sum <= 0f) { for (int i = 0; i < w.Count; i++) w[i] = 1f; sum = w.Count; }

        float rand = Random.Range(0f, sum);
        float cum = 0f;
        for (int i = 0; i < cat.prefabs.Count; i++)
        {
            cum += w[i];
            if (rand <= cum) return cat.prefabs[i];
        }
        return cat.prefabs[cat.prefabs.Count - 1];
    }

    #endregion
}