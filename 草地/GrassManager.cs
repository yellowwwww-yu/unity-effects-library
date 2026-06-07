using UnityEngine;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class GrassManager : MonoBehaviour
{
    // ==================== 枚举 ====================
    public enum GenerationArea { Rectangle, Polygon }
    public enum GroundSampleMode { Auto, Terrain, Raycast, None }

    // ==================== 范围参数 ====================
    [Header("=== 生成范围 ===")]
    public GenerationArea areaMode = GenerationArea.Rectangle;

    // 矩形模式
    public Vector2 areaSize = new Vector2(20f, 20f);

    // 多边形模式（自动读取子物体）
    [Tooltip("自动从子物体读取多边形顶点。至少需要 3 个子物体。")]
    public bool autoRefreshPolygon = true;

    // ==================== 形态 ====================
    [Header("=== 草的形态 ===")]
    public float grassHeight = 1.2f;
    public float grassWidth = 0.15f;
    public float randomHeightRange = 0.3f;
    public float randomWidthRange = 0.05f;
    public float densityPerSqMeter = 50f;

    // ==================== 颜色 ====================
    [Header("=== 颜色 ===")]
    public Color grassBaseColor = new Color(0.35f, 0.75f, 0.25f);
    public Color grassTipColor = new Color(0.55f, 0.9f, 0.4f);
    [Range(0f, 1f)] public float colorRandomness = 0.15f;

    // ==================== 风力 ====================
    [Header("=== 风力 ===")]
    public Vector2 windDirection = new Vector2(1f, 0.3f);
    public float windSpeed = 1.5f;
    public float windStrength = 0.4f;
    public float maxBendAngle = 0.6f;
    public float windNoiseScale = 0.15f;

    // ==================== 交互 ====================
    [Header("=== 交互 ===")]
    public Transform trampler;
    public float trampleRadius = 3f;
    [Range(0f, 1f)] public float trampleStrength = 0.7f;

    // ==================== 地面 ====================
    [Header("=== 地面 ===")]
    public bool snapToGround = true;
    public GroundSampleMode sampleMode = GroundSampleMode.Auto;
    public LayerMask groundLayer = ~0;
    public float groundHeightOffset = 0.02f;

    [Header("=== 阴影 ===")]
    public bool castShadows = true;
    public bool receiveShadows = true;

    // ==================== 引用 ====================
    [Header("=== 引用 ===")]
    public ComputeShader grassCompute;
    public Material grassMaterial;

    // ==================== 私有数据 ====================
    private ComputeBuffer bladesBuffer;
    private ComputeBuffer argsBuffer;
    private Mesh quadMesh;
    private int kernelID;
    private int dispatchCount;
    private const int THREAD_GROUP_SIZE = 64;
    private int totalBlades;

    private Terrain cachedTerrain;
    private float cachedMinGroundY;
    private float cachedMaxGroundY;

    // 多边形数据（local space XZ）
    private List<Vector2> polygonLocal = new List<Vector2>();
    private float polygonArea;
    private Vector2 polygonBoundsMin;
    private Vector2 polygonBoundsMax;

    // ==================== 结构体（48 bytes） ====================
    [StructLayout(LayoutKind.Sequential)]
    struct GrassBlade
    {
        public Vector3 position;    // 12
        public float height;        // 4  → 16
        public float width;         // 4  → 20
        public float dir;           // 4  → 24
        public float fade;          // 4  → 28
        public float pad0;          // 4  → 32
        public Vector4 quaternion;  // 16 → 48
    }

    // ==================== 初始化 ====================
    void Start()
    {
        if (grassCompute == null || grassMaterial == null)
        {
            Debug.LogError("[GrassManager] 请拖入 ComputeShader 和 Material！");
            enabled = false;
            return;
        }

        int stride = Marshal.SizeOf(typeof(GrassBlade));
        if (stride != 48)
        {
            Debug.LogError($"[GrassManager] 结构体大小 = {stride}（应为 48）");
            enabled = false;
            return;
        }

        kernelID = grassCompute.FindKernel("BendGrass");
        if (kernelID < 0)
        {
            Debug.LogError("[GrassManager] 找不到 Kernel 'BendGrass'");
            enabled = false;
            return;
        }

        cachedTerrain = Terrain.activeTerrain;

        if (sampleMode == GroundSampleMode.Auto)
        {
            sampleMode = cachedTerrain != null ? GroundSampleMode.Terrain
                       : snapToGround ? GroundSampleMode.Raycast : GroundSampleMode.None;
        }

        // ★ 读取多边形
        if (areaMode == GenerationArea.Polygon)
            RefreshPolygonFromChildren();

        quadMesh = CreateQuadMesh();

        // 计算总草量
        float totalArea = (areaMode == GenerationArea.Polygon && polygonLocal.Count >= 3)
                          ? polygonArea : areaSize.x * areaSize.y;
        totalBlades = Mathf.FloorToInt(totalArea * densityPerSqMeter);
        totalBlades = Mathf.Max(totalBlades, 1);

        GrassBlade[] blades = GenerateBlades(totalBlades);

        bladesBuffer = new ComputeBuffer(totalBlades, stride);
        bladesBuffer.SetData(blades);

        grassCompute.SetBuffer(kernelID, "_BladesBuffer", bladesBuffer);
        grassCompute.SetInt("_TotalBlades", totalBlades);
        grassCompute.SetFloat("_MaxBendAngle", maxBendAngle);
        grassCompute.SetFloat("_WindNoiseScale", windNoiseScale);
        grassCompute.SetFloat("_TrampleRadius", trampleRadius);
        grassCompute.SetFloat("_TrampleStrength", trampleStrength);

        ApplyMaterialProperties();

        uint[] args = new uint[5]
        {
            quadMesh.GetIndexCount(0), (uint)totalBlades,
            quadMesh.GetIndexStart(0), quadMesh.GetBaseVertex(0), 0
        };
        argsBuffer = new ComputeBuffer(1, args.Length * sizeof(uint), ComputeBufferType.IndirectArguments);
        argsBuffer.SetData(args);

        dispatchCount = Mathf.CeilToInt((float)totalBlades / THREAD_GROUP_SIZE);

        string areaDesc = areaMode == GenerationArea.Polygon
            ? $"多边形（{polygonLocal.Count} 顶点，面积={polygonArea:F2}）"
            : $"矩形（{areaSize.x}x{areaSize.y}）";
        Debug.Log($"[GrassManager] 初始化：{totalBlades} 根草，范围={areaDesc}");
    }

    void Update()
    {
        grassCompute.SetBuffer(kernelID, "_BladesBuffer", bladesBuffer);  // 确保 Shader 可读
        grassMaterial.SetBuffer("_BladesBuffer", bladesBuffer);           // ★ Material 也绑定同一 buffer
        if (bladesBuffer == null || kernelID < 0) return;

        grassCompute.SetFloat("_Time", Time.time);
        grassCompute.SetVector("_WindParams",
            new Vector4(windDirection.x, windDirection.y, windSpeed, windStrength));

        grassCompute.SetVector("_TramplePos", trampler != null ? trampler.position : Vector3.zero);
        grassCompute.SetFloat("_TrampleActive", trampler != null ? 1f : 0f);

        grassCompute.Dispatch(kernelID, dispatchCount, 1, 1);

        float centerY = (cachedMinGroundY + cachedMaxGroundY) * 0.5f + grassHeight * 0.5f;
        float extentY = Mathf.Max((cachedMaxGroundY - cachedMinGroundY) * 0.5f + grassHeight, grassHeight);
        float extentXZ = areaMode == GenerationArea.Polygon
            ? Mathf.Max(polygonBoundsMax.x - polygonBoundsMin.x, polygonBoundsMax.y - polygonBoundsMin.y) * 0.5f
            : Mathf.Max(areaSize.x, areaSize.y) * 0.5f;

        Bounds renderBounds = new Bounds(
            transform.position + new Vector3(0, centerY, 0),
            new Vector3(extentXZ * 2f, extentY * 2f, extentXZ * 2f)
        );
        
        var shadowMode = castShadows
            ? UnityEngine.Rendering.ShadowCastingMode.On
            : UnityEngine.Rendering.ShadowCastingMode.Off;
        Graphics.DrawMeshInstancedIndirect(
            quadMesh, 0, grassMaterial, renderBounds, argsBuffer,
            0, null, shadowMode, receiveShadows);
    }

    void OnDestroy()
    {
        bladesBuffer?.Release();
        argsBuffer?.Release();
        if (quadMesh != null) Destroy(quadMesh);
    }

    // ==================== Gizmos ====================
    void OnDrawGizmosSelected()
    {
        if (areaMode == GenerationArea.Polygon)
        {
            DrawPolygonGizmo();
        }
        else
        {
            DrawRectangleGizmo();
        }
    }

    void DrawRectangleGizmo()
    {
        Gizmos.color = new Color(1f, 1f, 0f, 0.4f);
        float y = Application.isPlaying
            ? (cachedMinGroundY + cachedMaxGroundY) * 0.5f + grassHeight * 0.5f
            : grassHeight * 0.5f;
        Gizmos.DrawWireCube(transform.position + Vector3.up * y,
            new Vector3(areaSize.x, grassHeight, areaSize.y));
    }

    void DrawPolygonGizmo()
    {
        // 运行时用缓存数据，编辑器模式实时读取
        List<Vector2> verts = Application.isPlaying ? polygonLocal : GetChildLocalPositions();

        if (verts.Count < 3)
        {
            // 退化为矩形
            Gizmos.color = Color.red;
            Gizmos.DrawWireCube(transform.position, new Vector3(areaSize.x, 0.5f, areaSize.y));
            return;
        }

        float baseY = Application.isPlaying
            ? cachedMinGroundY : transform.position.y;

        // 半透明填充
        Gizmos.color = new Color(0f, 1f, 0f, 0.15f);
        DrawPolygonFill(verts, baseY);

        // 边框
        Gizmos.color = Color.green;
        for (int i = 0; i < verts.Count; i++)
        {
            Vector3 a = transform.position + new Vector3(verts[i].x, baseY, verts[i].y);
            Vector3 b = transform.position + new Vector3(verts[(i + 1) % verts.Count].x, baseY, verts[(i + 1) % verts.Count].y);
            Gizmos.DrawLine(a, b);
        }

        // 顶点小球
        Gizmos.color = Color.yellow;
        for (int i = 0; i < verts.Count; i++)
        {
            Vector3 p = transform.position + new Vector3(verts[i].x, baseY, verts[i].y);
            Gizmos.DrawSphere(p, 0.15f);
        }
    }

    void DrawPolygonFill(List<Vector2> verts, float y)
    {
        if (verts.Count < 3) return;

        // 简单的三角形扇填充（仅适用于凸多边形）
        Vector3 v0 = transform.position + new Vector3(verts[0].x, y, verts[0].y);
        for (int i = 1; i < verts.Count - 1; i++)
        {
            Vector3 v1 = transform.position + new Vector3(verts[i].x, y, verts[i].y);
            Vector3 v2 = transform.position + new Vector3(verts[i + 1].x, y, verts[i + 1].y);
            Gizmos.DrawLine(v0, v1);
            Gizmos.DrawLine(v1, v2);
            Gizmos.DrawLine(v2, v0);
        }
    }

    // ==================== 公开方法 ====================
    /// <summary>从子物体重新读取多边形顶点</summary>
    public void RefreshPolygonFromChildren()
    {
        polygonLocal = GetChildLocalPositions();
        if (polygonLocal.Count >= 3)
        {
            ComputePolygonBounds();
            polygonArea = ComputePolygonArea(polygonLocal);
            Debug.Log($"[GrassManager] 多边形已刷新：{polygonLocal.Count} 个顶点，面积={polygonArea:F2}");
        }
        else
        {
            Debug.LogWarning($"[GrassManager] 子物体不足 3 个（当前 {polygonLocal.Count}），退回矩形模式");
            areaMode = GenerationArea.Rectangle;
        }
    }

    /// <summary>运行时重新生成全部草</summary>
    public void Regenerate()
    {
        OnDestroy();
        Start();
    }

    /// <summary>刷新地面高度</summary>
    public void RefreshGroundHeights()
    {
        if (bladesBuffer == null) return;
        GrassBlade[] blades = new GrassBlade[totalBlades];
        bladesBuffer.GetData(blades);
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i < totalBlades; i++)
        {
            Vector3 pos = blades[i].position;
            pos.y = SampleGroundHeight(pos);
            blades[i].position = pos;
            if (pos.y < minY) minY = pos.y;
            if (pos.y > maxY) maxY = pos.y;
        }
        bladesBuffer.SetData(blades);
        cachedMinGroundY = minY;
        cachedMaxGroundY = maxY;
    }

    // ==================== 核心生成 ====================
    GrassBlade[] GenerateBlades(int count)
    {
        GrassBlade[] blades = new GrassBlade[count];
        Vector3 center = transform.position;
        float minY = float.MaxValue, maxY = float.MinValue;

        bool usePolygon = areaMode == GenerationArea.Polygon && polygonLocal.Count >= 3;

        for (int i = 0; i < count; i++)
        {
            Vector2 xz;
            int attempts = 0;
            const int maxAttempts = 1000;

            if (usePolygon)
            {
                // ★ 在多边形内随机采样
                do
                {
                    xz = new Vector2(
                        Random.Range(polygonBoundsMin.x, polygonBoundsMax.x),
                        Random.Range(polygonBoundsMin.y, polygonBoundsMax.y)
                    );
                    attempts++;
                }
                while (!IsPointInPolygon(xz, polygonLocal) && attempts < maxAttempts);

                if (attempts >= maxAttempts)
                {
                    // 极端情况：回退到多边形质心
                    xz = GetPolygonCentroid(polygonLocal);
                }
            }
            else
            {
                // 矩形采样
                xz = new Vector2(
                    Random.Range(-areaSize.x * 0.5f, areaSize.x * 0.5f),
                    Random.Range(-areaSize.y * 0.5f, areaSize.y * 0.5f)
                );
            }

            Vector3 worldPos = center + new Vector3(xz.x, 0f, xz.y);
            float groundY = SampleGroundHeight(worldPos);
            worldPos.y = groundY;

            if (groundY < minY) minY = groundY;
            if (groundY > maxY) maxY = groundY;

            blades[i] = new GrassBlade
            {
                position = worldPos,
                height = Random.Range(-randomHeightRange, randomHeightRange),
                width = Random.Range(-randomWidthRange, randomWidthRange),
                dir = Random.Range(0f, 360f),
                fade = Random.Range(0.75f, 1f),
                pad0 = 0f,
                quaternion = new Vector4(0, 0, 0, 1)
            };
        }
        cachedMinGroundY = minY;
        cachedMaxGroundY = maxY;
        return blades;
    }

    // ==================== 多边形工具 ====================
    List<Vector2> GetChildLocalPositions()
    {
        List<Vector2> result = new List<Vector2>();
        for (int i = 0; i < transform.childCount; i++)
        {
            Vector3 local = transform.GetChild(i).localPosition;
            result.Add(new Vector2(local.x, local.z));
        }
        return result;
    }

    void ComputePolygonBounds()
    {
        if (polygonLocal.Count == 0) return;
        polygonBoundsMin = polygonLocal[0];
        polygonBoundsMax = polygonLocal[0];
        for (int i = 1; i < polygonLocal.Count; i++)
        {
            polygonBoundsMin = Vector2.Min(polygonBoundsMin, polygonLocal[i]);
            polygonBoundsMax = Vector2.Max(polygonBoundsMax, polygonLocal[i]);
        }
    }

    /// <summary>计算多边形面积（Shoelace 公式）</summary>
    float ComputePolygonArea(List<Vector2> verts)
    {
        float area = 0f;
        int n = verts.Count;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            area += verts[i].x * verts[j].y;
            area -= verts[j].x * verts[i].y;
        }
        return Mathf.Abs(area) * 0.5f;
    }

    /// <summary>射线法判断点是否在多边形内（Even-Odd Rule）</summary>
    bool IsPointInPolygon(Vector2 point, List<Vector2> verts)
    {
        int n = verts.Count;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            // 检查射线是否穿过边
            if ((verts[i].y > point.y) != (verts[j].y > point.y))
            {
                float intersectX = verts[j].x + (point.y - verts[j].y)
                    / (verts[i].y - verts[j].y) * (verts[i].x - verts[j].x);
                if (point.x < intersectX)
                    inside = !inside;
            }
        }
        return inside;
    }

    Vector2 GetPolygonCentroid(List<Vector2> verts)
    {
        Vector2 sum = Vector2.zero;
        foreach (var v in verts) sum += v;
        return sum / verts.Count;
    }

    // ==================== 地面高度 ====================
    float SampleGroundHeight(Vector3 worldPos)
    {
        if (!snapToGround || sampleMode == GroundSampleMode.None)
            return worldPos.y;

        switch (sampleMode)
        {
            case GroundSampleMode.Terrain:
                if (cachedTerrain == null) cachedTerrain = Terrain.activeTerrain;
                if (cachedTerrain != null)
                    return cachedTerrain.SampleHeight(worldPos)
                         + cachedTerrain.transform.position.y + groundHeightOffset;
                break;

            case GroundSampleMode.Raycast:
                var origin = new Vector3(worldPos.x, worldPos.y + 100f, worldPos.z);
                if (Physics.Raycast(origin, Vector3.down, out var hit, 200f, groundLayer))
                    return hit.point.y + groundHeightOffset;
                origin.y = worldPos.y - 100f;
                if (Physics.Raycast(origin, Vector3.up, out hit, 200f, groundLayer))
                    return hit.point.y + groundHeightOffset;
                break;
        }
        return worldPos.y;
    }

    // ==================== Material ====================
    void ApplyMaterialProperties()
    {
        grassMaterial.SetColor("_BaseColor", grassBaseColor);
        grassMaterial.SetColor("_TipColor", grassTipColor);
        grassMaterial.SetFloat("_ColorRandomness", colorRandomness);
        grassMaterial.SetFloat("_GrassHeight", grassHeight);
        grassMaterial.SetFloat("_GrassWidth", grassWidth);
        grassMaterial.SetBuffer("_BladesBuffer", bladesBuffer);
    }

    // ==================== Mesh ====================
    Mesh CreateQuadMesh()
    {
        Mesh mesh = new Mesh { name = "GrassQuad" };
        mesh.vertices = new Vector3[]
        {
            new Vector3(-0.5f, 0f, 0f),
            new Vector3( 0.5f, 0f, 0f),
            new Vector3(-0.5f, 1f, 0f),
            new Vector3( 0.5f, 1f, 0f),
        };
        mesh.uv = new Vector2[]
        {
            new Vector2(0, 0), new Vector2(1, 0),
            new Vector2(0, 1), new Vector2(1, 1),
        };
        mesh.normals = new Vector3[]
        {
            -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward
        };
        mesh.triangles = new int[] { 0, 2, 1, 1, 2, 3 };
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    // ========== 追加到 class 末尾（括号之前）==========

    [Header("=== 编辑器辅助 ===")]
    public bool showHelperLines = true;
    public enum HelperLineMode { Border, Filled, Grid }
    public HelperLineMode helperMode = HelperLineMode.Filled;
    [Range(0.1f, 5f)] public float gridSpacing = 2f;
    public Color helperLineColor = new Color(0.3f, 1f, 0.4f, 0.75f);
}