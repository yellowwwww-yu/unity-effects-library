using UnityEngine;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine.Rendering;

public class GrassManager : MonoBehaviour
{
    // ==================== 生成范围 ====================
    public enum GenerationArea { Rectangle, Polygon }
    public enum GroundSampleMode { Auto, Terrain, Raycast, None }

    [Header("=== 生成范围 ===")]
    public GenerationArea areaMode = GenerationArea.Rectangle;

    // 矩形模式
    public Vector2 areaSize = new Vector2(20f, 20f);

    // 多边形模式：自动从子物体获取顶点
    [Tooltip("自动从子物体获取多边形顶点。需要至少 3 个顶点。")]
    public bool autoRefreshPolygon = true;

    // ==================== 外观 ====================
    [Header("=== 外观 ===")]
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

    // ==================== 风 ====================
    [Header("=== 风 ===")]
    public Vector2 windDirection = new Vector2(1f, 0.3f);
    public float windSpeed = 1.5f;
    public float windStrength = 0.4f;
    public float maxBendAngle = 0.6f;
    public float windNoiseScale = 0.15f;

    // ==================== 踩踏 ====================
    [Header("=== 踩踏 ===")]
    public Transform trampler;
    public float trampleRadius = 3f;
    [Range(0f, 1f)] public float trampleStrength = 0.7f;

    // ==================== 地形 ====================
    [Header("=== 地形 ===")]
    public bool snapToGround = true;
    public GroundSampleMode sampleMode = GroundSampleMode.Auto;
    public LayerMask groundLayer = ~0;
    public float groundHeightOffset = 0.02f;

    [Header("=== 阴影 ===")]
    public bool castShadows = false;
    public bool receiveShadows = true;

    // ==================== 区域噪声 ====================
    [Header("=== 区域噪声 ===")]
    [Range(0f, 2f)] public float regionNoiseScale = 0.08f;
    [Range(0f, 1f)] public float regionHeightStrength = 0.6f;
    [Range(0f, 1f)] public float regionColorStrength = 0.4f;

    // ==================== 资源 ====================
    [Header("=== 资源 ===")]
    public ComputeShader grassCompute;
    public Material grassMaterial;

    [Header("=== 剔除优化 ===")]
    public float maxRenderDistance = 80f;
    public ComputeShader cullComputeShader;
    [Tooltip("裁锥体计算时的世界空间偏移。可用于调整摄像机观察点。")]
    public Vector3 cullCenterOffset = Vector3.zero;

    [Header("=== 外观 ===")]
    public bool useBillboard = false;
    public Texture2D grassTexture;

    // ==================== 私有变量 ====================
    private ComputeBuffer bladesBuffer;
    private ComputeBuffer visibleIndicesBuffer;
    private ComputeBuffer indirectArgsBuffer;
    private Mesh quadMesh;
    private int bendKernelID;
    private int cullKernelID;
    private int dispatchCount;
    private const int THREAD_GROUP_SIZE = 64;
    private int totalBlades;

    private Plane[] frustumPlanes = new Plane[6];
    private Vector4[] frustumPlaneVectors = new Vector4[6];
    private Camera mainCamera;

    private Terrain cachedTerrain;
    private float cachedMinGroundY;
    private float cachedMaxGroundY;

    private List<Vector2> polygonLocal = new List<Vector2>();
    private float polygonArea;
    private Vector2 polygonBoundsMin;
    private Vector2 polygonBoundsMax;

    [StructLayout(LayoutKind.Sequential)]
    struct GrassBlade
    {
        public Vector3 position;
        public float height;
        public float width;
        public float dir;
        public float fade;
        public float pad0;
        public Vector4 quaternion;
    }

    void Start()
    {
        if (grassCompute == null || grassMaterial == null || cullComputeShader == null)
        {
            Debug.LogError("[GrassManager] 缺少 ComputeShader、Material 或 Cull ComputeShader。");
            enabled = false;
            return;
        }

        grassMaterial = new Material(grassMaterial);
        mainCamera = Camera.main;

        int stride = Marshal.SizeOf(typeof(GrassBlade));
        if (stride != 48)
        {
            Debug.LogError($"[GrassManager] 结构体大小 = {stride}，应为 48。");
            enabled = false;
            return;
        }

        bendKernelID = grassCompute.FindKernel("BendGrass");
        cullKernelID = cullComputeShader.FindKernel("CullGrass");
        if (bendKernelID < 0 || cullKernelID < 0)
        {
            Debug.LogError("[GrassManager] 找不到对应 Kernel。");
            enabled = false;
            return;
        }

        cachedTerrain = Terrain.activeTerrain;

        if (sampleMode == GroundSampleMode.Auto)
        {
            sampleMode = cachedTerrain != null ? GroundSampleMode.Terrain
                       : snapToGround ? GroundSampleMode.Raycast : GroundSampleMode.None;
        }

        if (areaMode == GenerationArea.Polygon)
            RefreshPolygonFromChildren();

        quadMesh = CreateQuadMesh();

        float totalArea = (areaMode == GenerationArea.Polygon && polygonLocal.Count >= 3)
                          ? polygonArea : areaSize.x * areaSize.y;
        totalBlades = Mathf.FloorToInt(totalArea * densityPerSqMeter);
        totalBlades = Mathf.Max(totalBlades, 1);

        GrassBlade[] blades = GenerateBlades(totalBlades);

        bladesBuffer = new ComputeBuffer(totalBlades, stride);
        bladesBuffer.SetData(blades);

        grassCompute.SetBuffer(bendKernelID, "_BladesBuffer", bladesBuffer);
        grassCompute.SetInt("_TotalBlades", totalBlades);
        grassCompute.SetFloat("_MaxBendAngle", maxBendAngle);
        grassCompute.SetFloat("_WindNoiseScale", windNoiseScale);
        grassCompute.SetFloat("_TrampleRadius", trampleRadius);
        grassCompute.SetFloat("_TrampleStrength", trampleStrength);

        cullComputeShader.SetInt("_TotalBlades", totalBlades);
        cullComputeShader.SetFloat("_MaxDrawDistSq", maxRenderDistance * maxRenderDistance);

        uint[] args = new uint[5]
        {
            quadMesh.GetIndexCount(0),
            0,
            quadMesh.GetIndexStart(0),
            quadMesh.GetBaseVertex(0),
            0
        };
        indirectArgsBuffer = new ComputeBuffer(1, args.Length * sizeof(uint), ComputeBufferType.IndirectArguments);
        indirectArgsBuffer.SetData(args);

        visibleIndicesBuffer = new ComputeBuffer(totalBlades, sizeof(uint), ComputeBufferType.Append);

        ApplyMaterialProperties();

        dispatchCount = Mathf.CeilToInt((float)totalBlades / THREAD_GROUP_SIZE);

        string areaDesc = areaMode == GenerationArea.Polygon
            ? $"多边形：{polygonLocal.Count} 个顶点，面积={polygonArea:F2}"
            : $"矩形：{areaSize.x}x{areaSize.y}";
        Debug.Log($"[GrassManager] 初始化完成：{totalBlades} 根草，范围={areaDesc}");
    }

    void Update()
    {
        if (bladesBuffer == null || bendKernelID < 0 || cullKernelID < 0) return;
        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null) return;

        // 风 & 踩踏
        grassCompute.SetFloat("_Time", Time.time);
        grassCompute.SetVector("_WindParams",
            new Vector4(windDirection.x, windDirection.y, windSpeed, windStrength));
        grassCompute.SetVector("_TramplePos", trampler != null ? trampler.position : Vector3.zero);
        grassCompute.SetFloat("_TrampleActive", trampler != null ? 1f : 0f);
        grassCompute.SetBuffer(bendKernelID, "_BladesBuffer", bladesBuffer);
        grassCompute.SetInt("_TotalBlades", totalBlades);
        grassCompute.Dispatch(bendKernelID, dispatchCount, 1, 1);

        // 剔除
        UpdateFrustumPlanes();
        visibleIndicesBuffer.SetCounterValue(0);
        cullComputeShader.SetBuffer(cullKernelID, "_InputBlades", bladesBuffer);
        cullComputeShader.SetBuffer(cullKernelID, "_VisibleIndices", visibleIndicesBuffer);
        for (int i = 0; i < 6; i++)
            cullComputeShader.SetVector("_FrustumPlanes" + i, frustumPlaneVectors[i]);
        cullComputeShader.SetInt("_TotalBlades", totalBlades);
        cullComputeShader.SetFloat("_MaxDrawDistSq", maxRenderDistance * maxRenderDistance);
        cullComputeShader.SetVector("_ViewPosition", mainCamera.transform.position + cullCenterOffset);
        cullComputeShader.Dispatch(cullKernelID, dispatchCount, 1, 1);

        ComputeBuffer.CopyCount(visibleIndicesBuffer, indirectArgsBuffer, 1 * sizeof(uint));

        // 传递自定义纹理与广告牌开关
        grassMaterial.SetFloat("_Billboard", useBillboard ? 1f : 0f);
        if (grassTexture != null)
        {
            grassMaterial.SetTexture("_MainTex", grassTexture);
            grassMaterial.SetFloat("_Cutoff", 0.5f);      // 有贴图时开启裁剪
        }
        else
        {
            grassMaterial.SetTexture("_MainTex", Texture2D.whiteTexture);
            grassMaterial.SetFloat("_Cutoff", 0.0f);      // 无贴图时不裁剪，保持矩形
        }
            

        grassMaterial.SetBuffer("_BladesBuffer", bladesBuffer);
        grassMaterial.SetBuffer("_VisibleIndices", visibleIndicesBuffer);

        float centerY = (cachedMinGroundY + cachedMaxGroundY) * 0.5f + grassHeight * 0.5f;
        float extentY = Mathf.Max((cachedMaxGroundY - cachedMinGroundY) * 0.5f + grassHeight, grassHeight);
        float extentXZ = areaMode == GenerationArea.Polygon
            ? Mathf.Max(polygonBoundsMax.x - polygonBoundsMin.x, polygonBoundsMax.y - polygonBoundsMin.y) * 0.5f
            : Mathf.Max(areaSize.x, areaSize.y) * 0.5f;

        Bounds renderBounds = new Bounds(
            transform.position + new Vector3(0, centerY, 0),
            new Vector3(extentXZ * 2f, extentY * 2f, extentXZ * 2f)
        );

        Graphics.DrawMeshInstancedIndirect(
            quadMesh, 0, grassMaterial, renderBounds, indirectArgsBuffer,
            0, null, ShadowCastingMode.Off, receiveShadows);
    }

    void OnDestroy()
    {
        bladesBuffer?.Release();
        visibleIndicesBuffer?.Release();
        indirectArgsBuffer?.Release();
        if (quadMesh != null) Destroy(quadMesh);
    }

    // ==================== Gizmos ====================
    void OnDrawGizmosSelected()
    {
        if (areaMode == GenerationArea.Polygon)
            DrawPolygonGizmo();
        else
            DrawRectangleGizmo();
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
        List<Vector2> verts = Application.isPlaying ? polygonLocal : GetChildLocalPositions();

        if (verts.Count < 3)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireCube(transform.position, new Vector3(areaSize.x, 0.5f, areaSize.y));
            return;
        }

        float baseY = Application.isPlaying ? cachedMinGroundY : transform.position.y;

        Gizmos.color = new Color(0f, 1f, 0f, 0.15f);
        DrawPolygonFill(verts, baseY);

        Gizmos.color = Color.green;
        for (int i = 0; i < verts.Count; i++)
        {
            Vector3 a = transform.position + new Vector3(verts[i].x, baseY, verts[i].y);
            Vector3 b = transform.position + new Vector3(verts[(i + 1) % verts.Count].x, baseY, verts[(i + 1) % verts.Count].y);
            Gizmos.DrawLine(a, b);
        }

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

    // ==================== 多边形管理 ====================
    public void RefreshPolygonFromChildren()
    {
        polygonLocal = GetChildLocalPositions();
        if (polygonLocal.Count >= 3)
        {
            ComputePolygonBounds();
            polygonArea = ComputePolygonArea(polygonLocal);
            Debug.Log($"[GrassManager] 多边形刷新：{polygonLocal.Count} 个顶点，面积={polygonArea:F2}");
        }
        else
        {
            Debug.LogWarning($"[GrassManager] 多边形顶点不足 3 个（当前 {polygonLocal.Count}），退回矩形模式");
            areaMode = GenerationArea.Rectangle;
        }
    }

    public void Regenerate()
    {
        OnDestroy();
        Start();
    }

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

    // ==================== 叶片生成（含区域噪声） ====================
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
                    xz = GetPolygonCentroid(polygonLocal);
            }
            else
            {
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

            // 区域噪声 (Perlin) 用于高度和颜色偏移
            float regionNoise = Mathf.PerlinNoise(
                worldPos.x * regionNoiseScale + 0.5f,
                worldPos.z * regionNoiseScale + 0.5f
            ) * 2f - 1f;  // 映射到 [-1, 1]

            float regHeightOffset = regionNoise * regionHeightStrength * randomHeightRange * 2f;
            float regColorShift = regionNoise * regionColorStrength;

            blades[i] = new GrassBlade
            {
                position = worldPos,
                height = Random.Range(-randomHeightRange, randomHeightRange) + regHeightOffset,
                width = Random.Range(-randomWidthRange, randomWidthRange),
                dir = Random.Range(0f, 360f),
                fade = Random.Range(0.75f, 1f),
                pad0 = regColorShift,
                quaternion = new Vector4(0, 0, 0, 1)
            };
        }
        cachedMinGroundY = minY;
        cachedMaxGroundY = maxY;
        return blades;
    }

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

    bool IsPointInPolygon(Vector2 point, List<Vector2> verts)
    {
        int n = verts.Count;
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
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

    void ApplyMaterialProperties()
    {
        grassMaterial.SetColor("_BaseColor", grassBaseColor);
        grassMaterial.SetColor("_TipColor", grassTipColor);
        grassMaterial.SetFloat("_ColorRandomness", colorRandomness);
        grassMaterial.SetFloat("_GrassHeight", grassHeight);
        grassMaterial.SetFloat("_GrassWidth", grassWidth);
    }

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

    void UpdateFrustumPlanes()
    {
        GeometryUtility.CalculateFrustumPlanes(mainCamera, frustumPlanes);
        for (int i = 0; i < 6; i++)
        {
            frustumPlaneVectors[i] = new Vector4(
                frustumPlanes[i].normal.x,
                frustumPlanes[i].normal.y,
                frustumPlanes[i].normal.z,
                frustumPlanes[i].distance
            );
        }
    }

    [Header("=== 编辑器辅助 ===")]
    public bool showHelperLines = true;
    public enum HelperLineMode { Border, Filled, Grid }
    public HelperLineMode helperMode = HelperLineMode.Filled;
    [Range(0.1f, 5f)] public float gridSpacing = 2f;
    public Color helperLineColor = new Color(0.3f, 1f, 0.4f, 0.75f);
}