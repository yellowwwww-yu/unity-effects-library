using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// 3D Tile 调色板窗口。
/// 从菜单 Window > Tilemap3D > Tile Palette 3D 打开。
/// 列出项目中所有 Tile3DAsset，允许选择当前使用的瓦片和旋转。
/// </summary>
public class Tile3DPaletteWindow : EditorWindow
{
    private Vector2 m_ScrollPos;
    private string m_SearchFilter = "";
    private List<Tile3DAsset> m_AllAssets = new List<Tile3DAsset>();

    // 当前选中的瓦片（静态，跨窗口保持）
    private static Tile3DAsset s_SelectedTile;
    private static int s_SelectedRotation = 0;

    public static Tile3DAsset SelectedTile => s_SelectedTile;
    public static int SelectedRotation => s_SelectedRotation;

    private const string SELECTED_ASSET_GUID_KEY = "Tile3DPalette_SelectedAssetGUID";
    private const string SELECTED_ROTATION_KEY = "Tile3DPalette_SelectedRotation";

    [MenuItem("Window/Tilemap3D/Tile Palette 3D")]
    public static void ShowWindow()
    {
        var window = GetWindow<Tile3DPaletteWindow>("3D Tile Palette");
        window.minSize = new Vector2(250, 300);
        window.Show();
    }

    private void OnEnable()
    {
        LoadSelectionState();
        RefreshAssetList();
    }

    private void OnFocus()
    {
        RefreshAssetList();
    }

    private void OnProjectChange()
    {
        RefreshAssetList();
    }

    private void RefreshAssetList()
    {
        // 查找项目中所有 Tile3DAsset
        string[] guids = AssetDatabase.FindAssets("t:Tile3DAsset");
        m_AllAssets = guids
            .Select(g => AssetDatabase.LoadAssetAtPath<Tile3DAsset>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(a => a != null)
            .OrderBy(a => a.displayName)
            .ToList();
    }

    private void LoadSelectionState()
    {
        string guid = SessionState.GetString(SELECTED_ASSET_GUID_KEY, "");
        if (!string.IsNullOrEmpty(guid))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            s_SelectedTile = AssetDatabase.LoadAssetAtPath<Tile3DAsset>(path);
        }
        s_SelectedRotation = SessionState.GetInt(SELECTED_ROTATION_KEY, 0);
        if (s_SelectedRotation < 0 || s_SelectedRotation > 3) s_SelectedRotation = 0;
    }

    private void SaveSelectionState()
    {
        if (s_SelectedTile != null)
        {
            string path = AssetDatabase.GetAssetPath(s_SelectedTile);
            string guid = AssetDatabase.AssetPathToGUID(path);
            SessionState.SetString(SELECTED_ASSET_GUID_KEY, guid);
        }
        else
        {
            SessionState.SetString(SELECTED_ASSET_GUID_KEY, "");
        }
        SessionState.SetInt(SELECTED_ROTATION_KEY, s_SelectedRotation);
    }

    private void OnGUI()
    {
        EditorGUILayout.Space(5);
        EditorGUILayout.LabelField("3D Tile 调色板", EditorStyles.boldLabel);
        EditorGUILayout.Space(5);

        // 搜索栏
        EditorGUI.BeginChangeCheck();
        m_SearchFilter = EditorGUILayout.TextField("搜索", m_SearchFilter);
        if (EditorGUI.EndChangeCheck())
        {
            // 实时过滤
        }

        EditorGUILayout.Space(5);

        // 当前选中信息
        EditorGUILayout.LabelField("当前选中:", EditorStyles.label);
        if (s_SelectedTile != null)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.ObjectField(s_SelectedTile, typeof(Tile3DAsset), false);
            if (GUILayout.Button("清除", GUILayout.Width(50)))
            {
                s_SelectedTile = null;
                SaveSelectionState();
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();
        }
        else
        {
            EditorGUILayout.HelpBox("未选择瓦片（点击下方瓦片选择）", MessageType.Warning);
        }

        // 旋转选择
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("旋转:", GUILayout.Width(40));
        EditorGUI.BeginChangeCheck();
        s_SelectedRotation = EditorGUILayout.IntSlider(s_SelectedRotation, 0, 3);
        if (EditorGUI.EndChangeCheck())
        {
            SaveSelectionState();
        }
        EditorGUILayout.LabelField($"×90° = {s_SelectedRotation * 90}°", GUILayout.Width(60));
        EditorGUILayout.EndHorizontal();

        // 快速旋转按钮
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("0°")) { s_SelectedRotation = 0; SaveSelectionState(); }
        if (GUILayout.Button("90°")) { s_SelectedRotation = 1; SaveSelectionState(); }
        if (GUILayout.Button("180°")) { s_SelectedRotation = 2; SaveSelectionState(); }
        if (GUILayout.Button("270°")) { s_SelectedRotation = 3; SaveSelectionState(); }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space(10);

        // 瓦片网格
        m_ScrollPos = EditorGUILayout.BeginScrollView(m_ScrollPos);

        var filteredAssets = string.IsNullOrWhiteSpace(m_SearchFilter)
            ? m_AllAssets
            : m_AllAssets.Where(a => a.displayName.ToLower().Contains(m_SearchFilter.ToLower())).ToList();

        if (filteredAssets.Count == 0)
        {
            EditorGUILayout.HelpBox(
                m_AllAssets.Count == 0
                    ? "项目中没有 Tile3DAsset。\n请通过 Create > Tilemap3D > Tile 3D Asset 创建。"
                    : "没有匹配的瓦片。",
                MessageType.Info);
        }
        else
        {
            int columns = Mathf.Max(1, Mathf.FloorToInt((position.width - 20) / 90f));
            int index = 0;

            while (index < filteredAssets.Count)
            {
                EditorGUILayout.BeginHorizontal();
                for (int col = 0; col < columns && index < filteredAssets.Count; col++, index++)
                {
                    DrawTileButton(filteredAssets[index]);
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        EditorGUILayout.EndScrollView();

        EditorGUILayout.Space(10);

        // 刷新按钮
        if (GUILayout.Button("刷新资产列表", GUILayout.Height(25)))
        {
            RefreshAssetList();
        }
    }

    private void DrawTileButton(Tile3DAsset asset)
    {
        bool isSelected = (s_SelectedTile == asset);
        GUI.backgroundColor = isSelected ? new Color(0.4f, 0.8f, 0.4f) : Color.white;

        EditorGUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(80), GUILayout.Height(100));

        // 图标
        Texture2D icon = asset.icon;
        if (icon == null && asset.prefab != null)
        {
            // 尝试获取 Prefab 的 AssetPreview
            icon = AssetPreview.GetAssetPreview(asset.prefab);
            if (icon == null)
                icon = AssetPreview.GetMiniThumbnail(asset.prefab);
        }
        if (icon == null)
            icon = EditorGUIUtility.whiteTexture;

        if (GUILayout.Button(icon, GUILayout.Width(72), GUILayout.Height(60)))
        {
            s_SelectedTile = asset;
            SaveSelectionState();
            SceneView.RepaintAll();
        }

        // 名称
        var labelStyle = new GUIStyle(EditorStyles.miniLabel);
        labelStyle.alignment = TextAnchor.MiddleCenter;
        labelStyle.wordWrap = true;
        EditorGUILayout.LabelField(asset.displayName, labelStyle, GUILayout.Width(76));

        EditorGUILayout.EndVertical();

        GUI.backgroundColor = Color.white;
    }
}