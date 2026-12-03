# 文档索引（docs）

> 项目文档基地。按 [SKILL.md](SKILL.md) 的流程与 [STYLE.md](STYLE.md) 的范式维护。

## 窗口清单

| 窗口 | 类型 | 单例/多实例 | 状态 | 文档 |
|---|---|---|---|---|
| 主窗口 | WPF Window | 单例 | 已整理 | [main-window/README.md](main-window/README.md) |

## 功能清单

| # | 功能 | 源码位置 | 状态 | 文档 |
|---|---|---|---|---|
| 1 | 加载图片 | `MainWindow.xaml.cs` | 已整理 | [load/load.md](load/load.md) |
| 2 | 画布预览（平铺/缩放/平移/背景/边界） | `MainWindow.xaml.cs` | 已整理 | [canvas-preview/canvas-preview.md](canvas-preview/canvas-preview.md) |
| 3 | 参数面板 | `MainWindow.xaml` / `.xaml.cs` / `Core/SeamlessParams.cs` | 已整理 | [param-panel/param-panel.md](param-panel/param-panel.md) |
| 4 | 导出 | `MainWindow.xaml.cs` / `Core/ImageIO.cs` | 已整理 | [export/export.md](export/export.md) |

## 公共抽象

| 模块 | 内容 | 文档 |
|---|---|---|
| 算法核心 | 两种修正算法、假补边检测、接缝量化 | [common/algorithm.md](common/algorithm.md) |

## 错题集与待办

| 文件 | 内容 |
|---|---|
| [errors/Errors.md](errors/Errors.md) | 全应用审阅发现的问题（错题集） |
| [errors/TODO.md](errors/TODO.md) | 未决事项与修复规划 |

## 状态说明

- 待整理：已登记但尚未逐功能审阅。
- 已整理：功能已登记，README + 功能文档 + Errors/TODO 就绪。
