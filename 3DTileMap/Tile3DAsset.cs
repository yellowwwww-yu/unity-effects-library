using UnityEngine;

/// <summary>
/// 3D 瓦片的 ScriptableObject 资产，类似 Unity 2D TileBase 的 3D 版本。
/// 存储 Prefab 引用及元数据。
/// </summary>
[CreateAssetMenu(fileName = "NewTile3D", menuName = "Tilemap3D/Tile 3D Asset", order = 360)]
public class Tile3DAsset : ScriptableObject
{
    [Tooltip("瓦片对应的 3D Prefab（需包含 MeshRenderer 等组件）")]
    public GameObject prefab;

    [Tooltip("在调色板中显示的名称")]
    public string displayName = "New Tile";

    [Tooltip("默认的 Y 轴旋转索引（0=0°, 1=90°, 2=180°, 3=270°）")]
    [Range(0, 3)]
    public int defaultRotation = 0;

    [Tooltip("调色板中使用的图标（可选，为空则使用 Prefab 自动预览）")]
    public Texture2D icon;

    /// <summary>
    /// 将旋转索引转为 Quaternion（绕 Y 轴）
    /// </summary>
    public Quaternion GetRotation()
    {
        return Quaternion.Euler(0, defaultRotation * 90f, 0);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (string.IsNullOrWhiteSpace(displayName) && prefab != null)
            displayName = prefab.name;
    }
#endif
}