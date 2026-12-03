# 加载图片（load）

> 功能 · 单例 · 把磁盘上的图片读成内存图像数据，并只保留一份降采样预览副本。

## 定位 / 总览

入口是顶部路径栏：`PathBox`（文本框）+ `LoadButton`（加载按钮）。三条路径都能触发加载：点按钮、输入后回车、把文件拖进来。

加载只做三件事：解码、检测假补边、生成预览副本。**全分辨率像素不常驻内存**——导出时重新解码源文件。

## 明细

| # | 功能 | 行为 | 交互规则 | 相关控件 / 方法 |
|---|---|---|---|---|
| 1 | 点「加载」 | 读取路径框内容并加载 | 路径为空时状态栏报错，不做其他动作 | `LoadButton_Click` |
| 2 | 回车加载 | 同上 | 仅在路径框内按 Enter 生效 | `PathBox_KeyDown` |
| 3 | 拖入路径框 | 取拖入文件路径并加载 | 只接受单个存在的文件；非文件拖放显示禁止光标 | `PathBox_PreviewDrop` / `TryGetDroppedPath` |
| 4 | 拖入窗口任意处 | 同上 | 整窗 `AllowDrop`，拖到画布上也能加载 | `Window_Drop` |
| 5 | 命令行传路径启动 | 自动加载该图片 | 无参数启动时不做任何事 | `TryLoadFromCommandLine` |
| 6 | 解码 | 统一转 Bgra32 后转浮点缓冲 | 索引色 / 灰度 / CMYK / 16bit 都统一处理 | `ImageIO.Load` |
| 7 | alpha 判定 | 扫描实际像素判断是否真带透明 | 不靠扩展名或格式猜 | `ImageIO.Load` |
| 8 | 假补边检测 | 在全分辨率上检测末尾复制的首行/首列 | 上限 4 条；裁后不小于 16px | `SeamlessProcessor.DetectDuplicateBorder` |
| 9 | 预览副本 | 长边超过 2048 时用面积平均降采样 | 小图直接用原图，不复制 | `ImageIO.Downscale` |
| 10 | 裁好的副本 | 另存一份已裁补边的版本 | 切「裁掉假补边」开关时不用重新解码 | `ImageBuffer.CropTrailing` |
| 11 | 首屏适配 | 加载完自动「最佳」缩放 | 之后窗口尺寸变化继续跟随，直到用户手动缩放 | `_pendingFit` / `_autoFit` |

## 加载流程

1. **进入**：点「加载」/ 回车 / 拖入文件 / 命令行带参数启动。
2. **解码**：`ImageIO.Load` 用 WPF 解码器读第一帧，非 Bgra32 的先转 Bgra32，再拆成浮点 BGRA。
3. **检测假补边**：逐列比较末列与首列是否完全相同，逐行比较末行与首行；命中就记下要裁掉的行列数。
   - 为什么必须做：这类图的端差恒为 0，不裁掉会让所有质量判断失真（详见 [Errors E1](../errors/Errors.md)）。
4. **生成预览副本**：长边 > 2048 时降采样，并把裁补边版本一并算好。
5. **触发预览**：`RequestPreview(immediate: true)` 跳过一次预览（见 [canvas-preview.md](../canvas-preview/canvas-preview.md)）。
6. **达成结果**：画布显示 3×3 平铺，状态栏显示尺寸与接缝 ratio。

## 边界与陷阱

| 项 | 说明 |
|---|---|
| 全分辨率不常驻 | 加载后只留降采样副本；`_sourceWidth/_sourceHeight` 只记原始尺寸 |
| 非图片文件 | `ImageIO.Load` 抛异常，状态栏显示「加载失败」+ 原因 |
| 检测在降采样图上做会不可靠 | 1px 复制边在降采样后被平均掉，所以检测必须在全分辨率上做 |
| 拖入多个文件 | 只取第一个 |

## 与周边模块的耦合

- 产出的预览副本供 [canvas-preview](../canvas-preview/canvas-preview.md) 使用。
- 假补边行列数供 [param-panel](../param-panel/param-panel.md) 的「裁掉假补边」开关与 [export](../export/export.md) 复用。

## 相关源码

| 职责 | 路径 |
|---|---|
| 加载入口与流程 | `MainWindow.xaml.cs`（`LoadImage`、`TryGetDroppedPath`） |
| 解码与降采样 | `Core/ImageIO.cs`（`Load`、`Downscale`） |
| 假补边检测 | `Core/SeamlessProcessor.cs`（`DetectDuplicateBorder`） |
| 尾端裁切 | `Core/ImageBuffer.cs`（`CropTrailing`） |
