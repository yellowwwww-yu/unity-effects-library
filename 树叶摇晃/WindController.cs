using UnityEngine;

/// <summary>
/// 全局风控制器 —— 驱动所有使用 WindPaperTree Shader 的树木。
/// 挂载到场景中任意一个 GameObject 上即可（推荐放在空物体如 "WindController"）。
/// </summary>
public class WindController : MonoBehaviour
{
    [Header("Wind Direction")]
    [Tooltip("风向 (世界空间XZ平面)")]
    public Vector2 windDirection = new Vector2(1f, 0.5f);

    [Header("Global Strength")]
    [Range(0f, 3f)]
    [Tooltip("全局风强度，与每棵树材质的局部强度相乘")]
    public float globalStrength = 1.2f;

    [Header("Global Frequency")]
    [Range(0.1f, 5f)]
    [Tooltip("全局摆动频率")]
    public float globalFrequency = 1.3f;

    [Header("Gust (阵风)")]
    [Range(0f, 1f)]
    [Tooltip("阵风最大强度")]
    public float gustAmplitude = 0.6f;
    [Range(0.01f, 2f)]
    [Tooltip("阵风变化速度")]
    public float gustFrequency = 0.4f;
    [Range(0f, 1f)]
    [Tooltip("阵风平滑度")]
    public float gustSmoothness = 0.3f;

    // Perlin noise offsets for natural gust
    private float _gustNoiseOffsetX;
    private float _gustNoiseOffsetY;
    private float _currentGust;

    // Shader property IDs (cached for performance)
    private static readonly int GlobalWindParamsId = Shader.PropertyToID("_GlobalWindParams");
    private static readonly int GlobalWindGustId    = Shader.PropertyToID("_GlobalWindGust");

    private void Awake()
    {
        // Randomize noise offsets so gusts look different across play sessions
        _gustNoiseOffsetX = Random.Range(0f, 100f);
        _gustNoiseOffsetY = Random.Range(0f, 100f);
    }

    private void Update()
    {
        // -- Calculate gust using Perlin noise --
        float noiseSample = Mathf.PerlinNoise(
            _gustNoiseOffsetX + Time.time * gustFrequency,
            _gustNoiseOffsetY
        );
        // Remap from [0,1] to [-1, 1]
        float rawGust = (noiseSample - 0.5f) * 2f;

        // Smooth damp
        float targetGust = rawGust * gustAmplitude;
        _currentGust = Mathf.Lerp(_currentGust, targetGust, 1f - Mathf.Exp(-gustSmoothness * Time.deltaTime * 10f));

        // -- Pack direction + strength + frequency into one Vector4 --
        Vector2 dir = windDirection.normalized;
        Vector4 globalParams = new Vector4(
            dir.x,
            dir.y,
            globalStrength,
            globalFrequency
        );

        // -- Set global shader properties --
        Shader.SetGlobalVector(GlobalWindParamsId, globalParams);
        Shader.SetGlobalFloat(GlobalWindGustId, _currentGust);
    }

    /// <summary>
    /// 可选：在编辑器中预览时也更新参数（方便调试）
    /// </summary>
    private void OnValidate()
    {
        if (Application.isPlaying) return;
        Vector2 dir = windDirection.normalized;
        Shader.SetGlobalVector(GlobalWindParamsId,
            new Vector4(dir.x, dir.y, globalStrength, globalFrequency));
        Shader.SetGlobalFloat(GlobalWindGustId, 0f);
    }
}