====================================================
  GrassInstancedOptimized - 草地生成器 使用说明
====================================================

[概述]
这是一个基于 GPU Compute Shader 的实时草地渲染系统，支持：
  - 矩形/多边形自定义区域生成
  - 风场模拟（多层噪声 + 踩踏）
  - 广告牌（摄像机对齐）效果
  - 自定义叶片纹理（支持 Alpha 裁剪）
  - 无光照模式（纹理原色显示）
  - 可见性剔除与 LOD 距离控制
  - 区域噪声控制草高度与颜色

[快速开始]
1. 在场景中创建一个空物体，挂载 `GrassManager.cs` 脚本。
2. 将提供的 `GrassBend.compute`、`GrassBend_Cull.compute` 和 `_GrassQuad.mat` 分别拖入脚本的对应槽位。
3. 确保场景中已有主摄像机（Main Camera）。
4. 点击 Play 运行，即可看到默认矩形区域内生成的草地。

[核心组件]
├─ GrassManager.cs           : 主控制脚本（生成、风、剔除、渲染）
├─ GrassShader.shader        : 草地渲染 Shader（URP 兼容）
├─ GrassBend.compute         : 计算着色器（风场弯曲计算）
├─ GrassBend_Cull.compute    : 计算着色器（视锥剔除）
└─ _GrassQuad.mat            : 材质文件（可自定义属性）

[参数说明（GrassManager Inspector）]
=== 生成范围 ===
  Area Mode        : 矩形/Rectangle 或 多边形/Polygon（使用子物体顶点）
  Area Size        : 矩形模式下的长宽（世界单位）
  Auto Refresh     : 多边形模式下自动从子物体刷新顶点

=== 外观 ===
  Grass Height     : 草的基础高度（米）
  Grass Width      : 草的基础宽度
  Random Height    : 高度随机范围（±值）
  Random Width     : 宽度随机范围
  Density Per Sqm  : 每平方米生成的草数量（建议 30~100）

=== 颜色 ===
  Base Color       : 草根部颜色
  Tip Color        : 草尖部颜色（根据 UV.y 渐变）
  Color Randomness : 颜色随机变化程度（0~1）

=== 风 ===
  Wind Direction   : 风向（世界 XZ 平面）
  Wind Speed       : 风速
  Wind Strength    : 风力强度
  Max Bend Angle   : 最大弯曲弧度（约 0.3~1.0）
  Wind Noise Scale : 噪声缩放（越小，波浪越大块）

=== 踩踏 ===
  Trampler         : 跟随玩家的 Transform（可为空）
  Trample Radius   : 踩踏影响半径
  Trample Strength : 弯曲强度

=== 地形 ===
  Snap To Ground   : 是否贴合地面
  Sample Mode      : Auto / Terrain / Raycast / None
  Ground Layer     : 射线检测图层
  Height Offset    : 地面偏移

=== 阴影 ===
  Cast Shadows     : 默认 Off（性能考虑）
  Receive Shadows  : 是否接受阴影

=== 区域噪声 ===
  Region Noise Scale      : 噪声缩放（影响草高与颜色区域变化）
  Region Height Strength  : 高度变化强度
  Region Color Strength   : 颜色变化强度

=== 资源 ===
  Grass Compute       : 拖入 GrassBend.compute
  Grass Material      : 拖入 _GrassQuad.mat
  Cull Compute Shader : 拖入 GrassBend_Cull.compute

=== 剔除优化 ===
  Max Render Distance : 最大可见距离（米）
  Cull Center Offset  : 裁锥体中心偏移

=== 外观（自定义扩展） ===
  Use Billboard    : 开启后所有草片面向摄像机视线方向（圆柱式广告牌）
  Grass Texture    : 叶片纹理贴图（若不设置则使用原有矩形面片）
  Unlit            : 开启后忽略光照，直接显示纹理颜色（防止变暗）
  Ambient Light    : 环境光强度（仅 Unlit 关闭时有效，范围 0~1）

[自定义纹理与透明裁剪]
1. 准备一张带 Alpha 通道的纹理（例如草叶形状）。
2. 在 GrassManager 组件中将该纹理拖入 "Grass Texture" 槽位。
3. 运行后，Shader 会根据纹理 Alpha 自动裁剪透明区域。
4. 若颜色偏暗，可勾选 "Unlit" 或调高 "Ambient Light"。
5. 若希望颜色完全匹配原图，将 "Base Color" 和 "Tip Color" 设为白色 (1,1,1)，并开启 Unlit。

[多边形区域生成]
1. 在 GrassManager 物体下创建多个子空物体作为多边形顶点（至少 3 个）。
2. 确保子物体在 XZ 平面上的局部坐标构成一个凸/凹多边形。
3. 将 Area Mode 切换为 Polygon，点击 "Refresh Polygon" 按钮。
4. 运行时系统将在多边形内部随机生成草。
5. 在编辑器中，可通过移动子物体直接调整区域，然后刷新并重新生成。

[常见问题]
Q: 草地上没有草？
A: 检查 ComputeShader 和 Material 是否正确赋值；检查场景是否有 MainCamera；检查密度和区域大小是否过小。

Q: 草的颜色比预期深？
A: 默认有光照计算，可开启 Unlit 或调大 Ambient Light。也可以将 Base/Tip Color 设为白色。

Q: 广告牌开启后草片朝向怪异？
A: 当前为“摄像机对齐”的圆柱式广告牌，所有草片面向同一方向（摄像机视线水平方向）。如需其他效果可修改 Shader 中 billboard 逻辑。

Q: 纹理没有透明边缘？
A: 确认纹理已启用 Alpha Is Transparency，并检查 Alpha Cutoff 值（默认 0.5）。同时确保材质 Queue 为 AlphaTest。

Q: 性能如何优化？
A: 降低 Density，减小 Max Render Distance，使用 LOD 距离或关闭阴影。Compute Shader 的线程数可根据草总量调整。

[技术要求]
- Unity 2020.3+（URP 渲染管线）
- 支持 Compute Shader 和 StructuredBuffer
- 摄像机必须为 MainCamera（或脚本手动指定）

====================================================
            更多信息请查看源码注释
====================================================