# 画布预览（canvas-preview）

> 功能 · 单例 · 把处理结果按 3×3 平铺渲染，并提供缩放、平移、背景切换与边界显隐。

## 定位 / 总览

画布区是主窗口左侧的主体。它展示的是**一张图平铺 9 遍**的效果，用来判断接缝是否真的消失。

```
CanvasHost（裁剪 + 棋盘背景 + 鼠标事件）
└── ContentRoot（承接缩放/平移变换）
    ├── TileSurfaceLayer : Canvas  → 9 个 Image（共享同一张 BitmapSource）
    └── EdgeLayer        : Canvas  → 2 条内部竖线 + 2 条内部横线 + 1 个虚线外框
```

## 明细

| # | 功能 | 行为 | 交互规则 | 相关控件 / 方法 |
|---|---|---|---|---|
| 1 | 3×3 平铺 | 同一张图渲染 9 份 | 9 个 `Image` 共享 `BitmapSource`，不复制像素 | `RebuildTileSurface` |
| 2 | 滚轮缩放 | 以光标位置为锚点缩放 | 范围 2%~1600%；每格滚轮 1.15 倍；锚点处内容坐标保持不变 | `CanvasHost_MouseWheel` |
| 3 | 中键拖动平移 | 按住中键拖动移动内容 | 拖动期间光标变 `ScrollAll`；释放或失去捕获时结束 | `CanvasHost_MouseDown/Move/Up` / `EndPan` |
| 4 | 1:1 | 缩放到 100% 并居中 | 100% 时平移量取整，保证像素对齐 | `ZoomOneToOneButton_Click` |
| 5 | 最佳 | 缩放到刚好容下整块 3×3 | 四周留白 32px；之后窗口尺寸变化继续跟随 | `ZoomFitButton_Click` / `FitToView` |
| 6 | 居中 | 保持当前缩放，重新居中 | — | `ZoomCenterButton_Click` / `CenterContent` |
| 7 | 背景切换 | 棋盘 / 纯黑 / 纯白 | 棋盘为 16px 一格的屏幕空间平铺，不随缩放变化 | `BackdropCombo_SelectionChanged` |
| 8 | 平铺边界显隐 | 显示/隐藏 4 条内部分界线与虚线外框 | 线宽按 `1/scale` 补偿，缩放时保持视觉 1px | `TileEdgeCheck_Changed` / `RebuildEdgeLines` |
| 9 | 缩放读数 | 工具栏右侧实时显示百分比 | 随缩放变化 | `ZoomText` / `ApplyTransform` |
| 10 | 状态栏 | 显示尺寸、两方向 ratio 变化、耗时 | ratio 超过 3 倍时追加警告，建议改用重定位 | `UpdateStatus` |
| 11 | 实时预览 | 参数变化后自动重算并刷新画布 | 防抖 150ms；后台线程执行；新请求取消旧请求 | `RequestPreview` / `RunPreviewAsync` |
| 12 | 空状态提示 | 未加载图片时显示引导文字 | 加载后隐藏 | `EmptyHintText` |

## 实时预览流程

1. **进入**：任何参数控件发生变化（下拉框、滑块、文本框、复选框）。
2. **防抖**：等 150ms，期间再变则重新计时。加载新图时跳过等待立即执行。
3. **取消旧任务**：上一个 `CancellationTokenSource` 取消，其结果作废。
4. **后台计算**：先算处理前的接缝质量，再跑修正算法，再算处理后的质量。
5. **回主线程**：把结果转成 `BitmapSource`，重建 9 个 Image 与边界线，刷新状态栏。
6. **达成结果**：画布上的平铺效果与状态栏数值同步更新。

## 缩放/平移的实现要点

| 项 | 做法 | 原因 |
|---|---|---|
| 变换载体 | `ContentRoot.RenderTransform = TransformGroup(ScaleTransform, TranslateTransform)` | 只改渲染变换，不动布局，避免布局重算 |
| 平铺方式 | 9 个 `Image` 按整数像素摆放 | `ImageBrush.TileMode` 的 Viewport 在各版本表现不一致，第 2、3 块会偏位 |
| 边界线宽 | `StrokeThickness = 1 / scale` | 线在缩放容器内，不补偿会被一起放大 |
| 1:1 对齐 | 100% 时平移量取整 | 半像素偏移会让画面发虚 |
| 缩放锚点 | 反算平移量，使锚点处内容坐标不变 | 保证「光标下的那一点不动」 |

## 与周边模块的耦合

- 依赖 [load](../load/load.md) 提供的预览副本。
- 参数来自 [param-panel](../param-panel/param-panel.md)。
- 算法见 [common/algorithm.md](../common/algorithm.md)。

## 相关源码

| 职责 | 路径 |
|---|---|
| 画布布局 | `MainWindow.xaml`（`CanvasHost` / `ContentRoot` / `TileSurfaceLayer` / `EdgeLayer`） |
| 平铺与边界线 | `MainWindow.xaml.cs`（`RebuildTileSurface`、`RebuildEdgeLines`） |
| 缩放平移 | `MainWindow.xaml.cs`（`ApplyTransform`、`FitToView`、`CenterContent`、`CanvasHost_MouseWheel` 等） |
| 实时预览 | `MainWindow.xaml.cs`（`RequestPreview`、`RunPreviewAsync`、`ApplyPreview`） |
| 状态栏 | `MainWindow.xaml.cs`（`UpdateStatus`、`SetStatus`） |
| 棋盘背景画刷 | `App.xaml`（`CheckerBrush`） |
