文件结构
Assets/
├── Scripts/
│   └── Tilemap3D/
│       ├── Tile3DAsset.cs          # 瓦片资产 ScriptableObject
│       ├── Tilemap3D.cs            # 3D Tilemap 核心组件
│       └── TileInstanceTag.cs      # 瓦片标记组件（包含在 Tilemap3D.cs 中）
├── Editor/
│   └── Tilemap3D/
│       ├── Tilemap3DEditor.cs      # Inspector + Scene 视图编辑器
│       └── Tile3DPaletteWindow.cs  # 调色板窗口

使用步骤
创建 Grid + Tilemap3D

在 Hierarchy 右键 → Create Empty，命名为 Tilemap3D
添加 Grid 组件（默认自动添加，Cell Swizzle 建议设为 XZY——XZ 为地面，Y 为高度）
添加 Tilemap3D 组件（脚本会自动添加 Grid）
创建 Tile3DAsset

在 Project 窗口右键 → Create → Tilemap3D → Tile 3D Asset
将你的 3D Prefab（方块、道具等）拖入 Prefab 字段
设置 Display Name（可选）
打开调色板

菜单 Window → Tilemap3D → Tile Palette 3D
点击调色板中的瓦片按钮选择当前要绘制的瓦片
可设置旋转（0°/90°/180°/270°）
进入绘制模式

选中 Hierarchy 中的 Tilemap3D GameObject
在 Inspector 中勾选「启用绘制模式」
在 Scene 视图中：
左键点击：在预览位置放置瓦片
Shift + 左键：删除已有瓦片
[ / ] 键：上下切换编辑层
Esc 键：退出绘制模式