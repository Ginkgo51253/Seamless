# 主窗口（main-window）

> 主窗口 · 单例 · 应用唯一外壳：承载图片加载、3×3 平铺预览、参数调节与导出。

## 定位 / 总览

应用只有一个窗口。窗口分三块：顶部路径栏、左侧画布区（含工具栏与状态栏）、右侧参数面板。

```
┌──────────────────────────────────────────────────────────────────────┐
│ ① 顶部路径栏（TopBar）                                                │
│    图片路径 [________________________]  [加载]                        │
├───────────────────────────────────────┬──────────────────────────────┤
│ ② 画布工具栏                          │ ③ 右侧参数面板（ParamPanel） │
│    背景[棋盘▾] | 1:1 最佳 居中 | 边界 │  ┌ 推荐参数 ─────────────┐   │
├───────────────────────────────────────┤  │ 连续方向 [四方▾]      │   │
│                                       │  │ 修复方式 [平滑校正▾]  │   │
│         画布区（CanvasHost）           │  │ 过渡宽度 ──●──── 12%  │   │
│         3×3 平铺预览                   │  └───────────────────────┘   │
│                                       │  ───────── 分割线 ─────────  │
│                                       │  ┌ 高级参数 ─────────────┐   │
│                                       │  │ 平移方式 [自动搜索▾]  │   │
│                                       │  │ 贴边带 / 低频 / 高频  │   │
│                                       │  └───────────────────────┘   │
├───────────────────────────────────────┤  ───────── 分割线 ─────────  │
│ 状态栏（StatusText）                   │  [导出…]                     │
└───────────────────────────────────────┴──────────────────────────────┘
```

## 明细

| # | 区域 | 控件类型 | x:Name | 功能描述 | 详细文档 |
|---|---|---|---|---|---|
| ① | 顶边栏 | 文本框 + 按钮 | `PathBox` / `LoadButton` | 拖入或输入图片路径，点加载读取 | [load.md](../load/load.md) |
| ② | 画布工具栏 | 下拉框 + 3 按钮 + 复选框 | `BackdropCombo` / `ZoomOneToOneButton` / `ZoomFitButton` / `ZoomCenterButton` / `TileEdgeCheck` | 背景切换、缩放、平铺边界显隐 | [canvas-preview.md](../canvas-preview/canvas-preview.md) |
| ② | 画布区 | Grid + Canvas + Image ×9 | `CanvasHost` / `TileSurfaceLayer` / `EdgeLayer` | 3×3 平铺预览、滚轮缩放、中键拖动 | [canvas-preview.md](../canvas-preview/canvas-preview.md) |
| ② | 状态栏 | 文本 | `StatusText` | 显示图像尺寸、接缝 ratio 变化、耗时、超阈值警告 | [canvas-preview.md](../canvas-preview/canvas-preview.md) |
| ③ | 参数面板·推荐 | 2 下拉框 + 滑块 | `AxisCombo` / `ModeCombo` / `FadeSlider` | 选方向、选算法、调过渡宽度 | [param-panel.md](../param-panel/param-panel.md) |
| ③ | 参数面板·高级 | 下拉框 + 4 文本框 + 复选框 | `OffsetCombo` / `CoreBox` / `FeatherLoBox` / `FeatherHiBox` / `SigmaLoBox` / `CropDupCheck` | 重定位专用参数与假补边开关 | [param-panel.md](../param-panel/param-panel.md) |
| ③ | 参数面板·导出 | 按钮 | `ExportButton` | 选文件夹并按原图分辨率导出 | [export.md](../export/export.md) |

## 快捷键与鼠标

| 操作 | 效果 |
|---|---|
| 路径框内回车 | 加载该路径图片 |
| 拖文件到窗口任意位置 | 取该文件路径并加载 |
| 滚轮（画布上） | 以光标为锚点缩放 |
| 中键按住拖动 | 平移画布 |

## 与周边窗口/模块的耦合

单窗口应用，无跨窗口耦合。窗口与 `Core/` 的耦合见各功能文档的「相关源码」。

## 相关源码

| 职责 | 路径（相对项目根） |
|---|---|
| 窗口布局 | `MainWindow.xaml` |
| 交互编排 | `MainWindow.xaml.cs` |
| 全局样式 | `App.xaml` |
| DPI 声明 | `app.manifest` |
