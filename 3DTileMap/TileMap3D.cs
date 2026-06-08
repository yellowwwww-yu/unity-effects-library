using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D Tilemap 组件。
/// 挂载在带有 Grid 组件的 GameObject 上，管理 3D 瓦片的放置、删除与实例化。
/// API 风格参考 Unity 2D Tilemap。
/// 
/// 依赖：同一 GameObject 上的 Grid 组件，Cell Swizzle 建议设为 XZY（XZ 为地面，Y 为高度）。
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Grid))]
public class Tilemap3D : MonoBehaviour, ISerializationCallbackReceiver
{
    [Header("调试")]
    [SerializeField] private bool m_ShowDebugGrid = false;

    // ---------- 序列化数据 ----------
    [SerializeField] private List<Vector3Int> m_SerializedPositions = new List<Vector3Int>();
    [SerializeField] private List<Tile3DAsset> m_SerializedAssets = new List<Tile3DAsset>();
    [SerializeField] private List<int> m_SerializedRotations = new List<int>(); // 0-3，绕 Y 轴

    // ---------- 运行时字典 ----------
    private Dictionary<Vector3Int, TilePlacement> m_TileData = new Dictionary<Vector3Int, TilePlacement>();
    private Dictionary<Vector3Int, GameObject> m_TileInstances = new Dictionary<Vector3Int, GameObject>();

    private Grid m_Grid;
    private Transform m_TileParent;

    // 是否正在执行批量刷新（避免频繁重建）
    private bool m_IsRefreshing = false;

    /// <summary>
    /// 存储每个放置瓦片的信息
    /// </summary>
    [Serializable]
    private struct TilePlacement
    {
        public Tile3DAsset asset;
        public int rotationIndex; // 0-3
    }

    // ==================== 属性 ====================

    public Grid Grid
    {
        get
        {
            if (m_Grid == null) m_Grid = GetComponent<Grid>();
            return m_Grid;
        }
    }

    public int TileCount => m_TileData.Count;

    // ==================== Unity 生命周期 ====================

    private void OnEnable()
    {
        m_Grid = GetComponent<Grid>();
        EnsureTileParent();
        // 反序列化后首次刷新
        if (m_TileData.Count == 0 && m_SerializedPositions.Count > 0)
            DeserializeData();
        RefreshAllInstances();
    }

    private void OnDisable()
    {
        SerializeData();
    }

    // ==================== 序列化回调 ====================

    public void OnBeforeSerialize()
    {
        // 编辑器中每次保存前同步
        SerializeData();
    }

    public void OnAfterDeserialize()
    {
        // 反序列化延迟到 OnEnable
    }

    private void SerializeData()
    {
        m_SerializedPositions.Clear();
        m_SerializedAssets.Clear();
        m_SerializedRotations.Clear();

        foreach (var kvp in m_TileData)
        {
            m_SerializedPositions.Add(kvp.Key);
            m_SerializedAssets.Add(kvp.Value.asset);
            m_SerializedRotations.Add(kvp.Value.rotationIndex);
        }
    }

    private void DeserializeData()
    {
        m_TileData.Clear();

        int count = Mathf.Min(m_SerializedPositions.Count,
                              m_SerializedAssets.Count,
                              m_SerializedRotations.Count);

        for (int i = 0; i < count; i++)
        {
            if (m_SerializedAssets[i] == null) continue;

            m_TileData[m_SerializedPositions[i]] = new TilePlacement
            {
                asset = m_SerializedAssets[i],
                rotationIndex = m_SerializedRotations[i]
            };
        }
    }

    // ==================== 公共 API（类似 Tilemap） ====================

    /// <summary>
    /// 在指定 cell 坐标放置瓦片
    /// </summary>
    public void SetTile(Vector3Int cellPosition, Tile3DAsset tileAsset, int rotationIndex = 0)
    {
        if (tileAsset == null)
        {
            ClearTile(cellPosition);
            return;
        }

        rotationIndex = Mathf.Clamp(rotationIndex, 0, 3);

        m_TileData[cellPosition] = new TilePlacement
        {
            asset = tileAsset,
            rotationIndex = rotationIndex
        };

        CreateOrUpdateInstance(cellPosition);
        SerializeData();
    }

    /// <summary>
    /// 获取指定 cell 的瓦片资产
    /// </summary>
    public Tile3DAsset GetTile(Vector3Int cellPosition)
    {
        return m_TileData.TryGetValue(cellPosition, out var placement) ? placement.asset : null;
    }

    /// <summary>
    /// 获取指定 cell 的旋转索引 (0-3)
    /// </summary>
    public int GetRotation(Vector3Int cellPosition)
    {
        return m_TileData.TryGetValue(cellPosition, out var placement) ? placement.rotationIndex : 0;
    }

    /// <summary>
    /// 清除指定 cell 的瓦片
    /// </summary>
    public void ClearTile(Vector3Int cellPosition)
    {
        if (m_TileData.Remove(cellPosition))
        {
            DestroyInstanceImmediate(cellPosition);   // 改用立即销毁方法
            SerializeData();
        }
    }

    /// <summary>
    /// 清除所有瓦片
    /// </summary>
    public void ClearAllTiles()
    {
        // 1. 通过字典正常删除（已有）
        var keys = new List<Vector3Int>(m_TileInstances.Keys);
        foreach (var pos in keys)
        {
            DestroyInstanceImmediate(pos);
        }
        m_TileInstances.Clear();
        m_TileData.Clear();
        SerializeData();

        // 2. 兜底：直接销毁 m_TileParent 下的所有子对象（防止遗留）
        if (m_TileParent != null)
        {
            for (int i = m_TileParent.childCount - 1; i >= 0; i--)
            {
                var child = m_TileParent.GetChild(i);
                if (child != null)
                {
                    if (Application.isPlaying) Destroy(child.gameObject);
                    else DestroyImmediate(child.gameObject);
                }
            }
        }
    }

    /// <summary>
    /// 检查指定 cell 是否有瓦片
    /// </summary>
    public bool HasTile(Vector3Int cellPosition)
    {
        return m_TileData.ContainsKey(cellPosition);
    }

    /// <summary>
    /// 获取所有已放置瓦片的 cell 坐标（迭代器）
    /// </summary>
    public IEnumerable<Vector3Int> GetAllTilePositions()
    {
        return m_TileData.Keys;
    }

    /// <summary>
    /// 将 cell 坐标转换为世界坐标（cell 几何中心）
    /// </summary>
    public Vector3 CellToWorld(Vector3Int cellPosition)
    {
        // Grid.CellToWorld 返回 cell 的局部原点（左下角）
        Vector3 origin = Grid.CellToWorld(cellPosition);
        // 加上半个 cell 尺寸，得到几何中心
        Vector3 halfCell = Grid.transform.TransformDirection(Grid.cellSize * 0.5f);
        return origin + halfCell;
    }

    /// <summary>
    /// 将世界坐标转换为 cell 坐标（直接委托给 Grid，不要手动偏移）
    /// </summary>
    public Vector3Int WorldToCell(Vector3 worldPosition)
    {
        // Grid.WorldToCell 内部已基于 cell 原点做 floor，无需额外减 halfCell
        return Grid.WorldToCell(worldPosition);
    }

    /// <summary>
    /// 重建所有瓦片实例（在修改数据后调用）
    /// </summary>
    public void RefreshAllInstances()
    {
        if (m_IsRefreshing) return;
        m_IsRefreshing = true;

        try
        {
            EnsureTileParent();
            HashSet<Vector3Int> desiredPositions = new HashSet<Vector3Int>(m_TileData.Keys);

            // 移除多余的实例
            List<Vector3Int> toRemove = new List<Vector3Int>();
            foreach (var pos in m_TileInstances.Keys)
            {
                if (!desiredPositions.Contains(pos))
                    toRemove.Add(pos);
            }
            foreach (var pos in toRemove)
                DestroyInstanceImmediate(pos);

            // 创建 / 更新实例
            foreach (var pos in desiredPositions)
                CreateOrUpdateInstance(pos);
        }
        finally
        {
            m_IsRefreshing = false;
        }
    }

    // ==================== 内部方法 ====================

    private void EnsureTileParent()
    {
        if (m_TileParent == null)
        {
            var existing = transform.Find("~Tiles");
            if (existing != null)
                m_TileParent = existing;
            else
            {
                var go = new GameObject("~Tiles");
                go.transform.SetParent(transform, false);
                go.hideFlags = HideFlags.DontSaveInBuild | HideFlags.NotEditable;
                m_TileParent = go.transform;
            }
        }
    }

    private void CreateOrUpdateInstance(Vector3Int cellPosition)
    {
        if (!m_TileData.TryGetValue(cellPosition, out var placement)) return;
        if (placement.asset == null) return;
        if (placement.asset.prefab == null) return;

        GameObject existingInstance;
        m_TileInstances.TryGetValue(cellPosition, out existingInstance);

        // 检查是否需要重建
        if (existingInstance != null)
        {
            var existingAsset = existingInstance.GetComponent<TileInstanceTag>();
            if (existingAsset != null &&
                existingAsset.sourceAsset == placement.asset &&
                existingAsset.rotationIndex == placement.rotationIndex)
            {
                // 不需要重建，确保位置正确即可
                existingInstance.transform.position = CellToWorld(cellPosition);
                existingInstance.transform.rotation = GetWorldRotation(placement.rotationIndex);
                return;
            }
            // 资产不匹配，销毁旧的
            DestroyInstanceImmediate(cellPosition);
        }

        // 创建新实例
        EnsureTileParent();
        Vector3 worldPos = CellToWorld(cellPosition);
        Quaternion worldRot = GetWorldRotation(placement.rotationIndex);

        GameObject instance;

#if UNITY_EDITOR
        if (Application.isPlaying)
        {
            instance = Instantiate(placement.asset.prefab, worldPos, worldRot, m_TileParent);
        }
        else
        {
            // 编辑器模式使用 PrefabUtility 保持 Prefab 连接
            instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(
                placement.asset.prefab, m_TileParent);
            instance.transform.position = worldPos;
            instance.transform.rotation = worldRot;
        }
#else
        instance = Instantiate(placement.asset.prefab, worldPos, worldRot, m_TileParent);
#endif

        instance.name = $"{placement.asset.displayName}_{cellPosition.x}_{cellPosition.y}_{cellPosition.z}";

        // 添加标签组件记录来源
        var tag = instance.GetComponent<TileInstanceTag>();
        if (tag == null) tag = instance.AddComponent<TileInstanceTag>();
        tag.sourceAsset = placement.asset;
        tag.cellPosition = cellPosition;
        tag.rotationIndex = placement.rotationIndex;

        m_TileInstances[cellPosition] = instance;
    }

    private void DestroyInstanceImmediate(Vector3Int cellPosition)
    {
        if (m_TileInstances.TryGetValue(cellPosition, out var instance))
        {
            m_TileInstances.Remove(cellPosition);
            if (instance != null)
            {
                if (Application.isPlaying)
                    Destroy(instance);
                else
                    DestroyImmediate(instance);
            }
        }
    }

    private Quaternion GetWorldRotation(int rotationIndex)
    {
        return Quaternion.Euler(0, rotationIndex * 90f, 0);
    }

    // ==================== 调试 ====================

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!m_ShowDebugGrid) return;
        Gizmos.color = new Color(1, 1, 0, 0.3f);
        Vector3 cellSize = Grid.cellSize;

        foreach (var kvp in m_TileData)
        {
            Vector3 center = CellToWorld(kvp.Key);
            Gizmos.DrawWireCube(center, cellSize * 0.95f);
        }
    }
#endif
}

/// <summary>
/// 附加在每个瓦片实例上的标记组件，用于识别来源
/// </summary>
[DisallowMultipleComponent]
public class TileInstanceTag : MonoBehaviour
{
    [HideInInspector] public Tile3DAsset sourceAsset;
    [HideInInspector] public Vector3Int cellPosition;
    [HideInInspector] public int rotationIndex;
}