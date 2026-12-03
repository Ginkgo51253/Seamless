# AGENTS.md —— 简单四方连续器（Seamless）

> AI 每轮对话的第一入口。项目说明、开发边界、技术栈、项目结构、代码风格、UI 约定、文件体系维护规则全部在此。
> 流程骨架见 [参考资料/workflow-zh - v20261126.md](参考资料/workflow-zh%20-%20v20261126.md)；文档写法见 [docs/SKILL.md](docs/SKILL.md) 与 [docs/STYLE.md](docs/STYLE.md)。

---

## 1. 项目说明

| 项 | 内容 |
|---|---|
| 项目名 | 简单四方连续器（Seamless） |
| 一句话 | 把一张纹理图修成可无缝平铺的四方/二方连续图，并实时预览 3×3 平铺效果、导出成品。 |
| 软件形态 | Windows 桌面 GUI（WPF） |
| 输入控制 | 图形化操作：拖入/输入图片路径 → 调参数 → 导出 |
| 平台 | Windows（`net9.0-windows`，WPF） |
| 交付形态 | 框架依赖单文件 EXE（`dotnet publish`），详见 [交付清单.md](交付清单.md) |

## 2. 开发边界

### 做

- 单张图片加载（拖入路径框或手动填路径）、3×3 平铺预览、参数实时重算、导出到指定文件夹。
- 两种修复算法：**平滑校正**（加性修正，接缝精确归零，不动内容）、**重定位**（环绕平移 + 分频羽化）。
- 三个方向：四方（左右+上下）、左右（二方）、上下（二方）。
- 画布交互：滚轮缩放、中键拖动平移、背景切换（棋盘/纯黑/纯白）、1:1/最佳/居中共三个缩放动作、平铺边界显隐。

### 不做（需求蔓延一律驳回）

- 批量处理（文件夹 / 多选）。
- 撤销栈、历史记录、工程文件保存。
- 国际化、插件架构、日志监控体系、自动更新。
- 安装包 / 数字签名 / 多平台。
- 图片编辑（裁剪、调色、滤镜）——本工具只做「接缝修正 + 预览 + 导出」。
- 参数预设管理、上一次会话配置持久化。

## 3. 技术栈

| 层 | 选型 | 理由 |
|---|---|---|
| 运行时 | .NET 9（`net9.0-windows`） | 本机 SDK 9.0.312，WPF 内置 `OpenFolderDialog`（.NET 8+） |
| UI | WPF（XAML + code-behind） | 无需引入 MVVM 框架；本应用交互少于 30 个控件，code-behind 编排更直观 |
| 图像算法 | **纯托管 C#，零第三方依赖** | 算法只是逐像素浮点运算；不引 OpenCvSharp，避免 60MB+ 原生 DLL 与部署复杂度 |
| 图像编解码 | WPF `BitmapDecoder` / `BitmapEncoder` | 系统内置，支持 png/jpg/bmp/tif |
| 文件夹选择 | `Microsoft.Win32.OpenFolderDialog` | .NET 8+ WPF 内置，无需 WinForms 引用 |

**禁止**引入任何 NuGet 包，除非经用户确认。

## 4. 项目结构

```
Seamless/
├── App.xaml(.cs)          应用入口 + 全局样式/画刷资源
├── MainWindow.xaml(.cs)   ★ 唯一窗口：布局 + 交互编排（不含算法）
├── Core/                  纯算法层，禁止引用任何 WPF 类型（BitmapSource 除外，见下）
│   ├── ImageBuffer.cs     交错 BGRA 浮点图像缓冲（唯一数据载体）
│   ├── ImageIO.cs         文件 ↔ ImageBuffer ↔ BitmapSource
│   ├── SeamlessParams.cs  参数模型 + 三套默认值
│   ├── SeamlessProcessor.cs 两种算法（ramp / roll）
│   └── SeamMetrics.cs     接缝质量量化
├── docs/                  文档基地（见 docs/SKILL.md）
├── 参考资料/              外部参考资料（只读）
├── AGENTS.md / repo.md / 里程碑.md / 交付清单.md
```

**Core 只允许使用**：`System.*`、`System.Windows.Media.Imaging`（`ImageIO.cs` 内的编解码）、`System.Windows.Media`（`ImageIO.cs` 内的像素格式常量）。
除此之外不得出现 UI 类型——算法层要能脱离窗口独立测试。

## 5. 代码风格（AI 与人工同一套）

1. **文件头注释**：每个 `.cs` 顶部用 `///` 概要说明「这个文件负责什么、不负责什么」。
2. **方法注释**：公开方法必须有 `/// <summary>`，注明用途、参数含义、返回含义；私有方法若逻辑不显然也要注释。
3. **参数前置**：可调常量、默认值集中在类型顶部（`public const` / `static readonly`），不散落在方法体中间。
4. **异常显式**：禁止静默 `catch`。工具方法用返回值表达失败（如 `bool TryXxx(..., out string error)`），无法处理的异常向上抛。唯一的例外是 `OperationCanceledException`——它属于「预期的取消」，捕获后必须注释说明。
5. **命名**：类型/方法/属性 PascalCase；私有字段 `_camelCase`；XAML 控件 `x:Name` 用 PascalCase 且以类型后缀结尾（`FooButton` / `FooCombo` / `FooBox` / `FooText` / `FooCheck`）。
6. **注释语言**：中文。代码标识符英文。
7. **不用表达式体成员堆砌**：一行能挂住的保持一行；需要分支的写成块。
8. **格式化**：4 空格缩进，`private` 显式写出，`var` 仅用于类型显而易见处（`new Xxx()`）。

## 6. UI 约定

| 项 | 约定 |
|---|---|
| 布局 | 全部用 `Grid` / `DockPanel` / `StackPanel` **自动布局**；禁止写死坐标（`Canvas.Left` 等仅用于画布内的图层，且由代码计算） |
| 区域命名 | 顶栏 `TopBar`、画布区 `CanvasHost`、右侧面板 `ParamPanel`、底部状态栏 `StatusBar` |
| 分区规范 | 右侧面板固定 320 宽；三段之间用 `Separator` 分隔；导出按钮用 `DockPanel.Dock="Bottom"` 固定在面板底部 |
| 风格基调 | 浅色主题；字体 `Microsoft YaHei UI, Segoe UI`，正文 12px；主色 `#3B82F6`；面板背景 `#FFFFFF`；窗口背景 `#F3F4F6`；描边 `#E2E4E9` |
| 间距 | 外边距 12，区块间距 8、控件间距 6；统一由 `App.xaml` 里的命名样式承担，不要在窗口里重复写字面值 |
| 交互可定位 | 每个交互控件必须有 `x:Name`，名称与文档里的表格「控件」列一致 |
| UI 与业务剥离 | XAML + code-behind 只做「读控件值 → 调用 Core → 把结果贴回界面」。算法、图像运算、参数换算一律在 `Core/` |

### 画布实现要点（已定案，改前先读）

- 平铺展示用 **9 个 `Image` 元素共享同一张 `BitmapSource`**，按整数像素摆在 `Canvas` 上，不用 `ImageBrush.TileMode`（brush 的 Viewport 在各版本上表现不一致，第 2、3 块位置会偏）。9 个 Image 共享 Source，不复制像素。
- 展示区域尺寸固定为 `3W × 3H`（9 份），即「平铺渲染 9 遍」。
- 缩放/平移全部走一层 `RenderTransform = TransformGroup(ScaleTransform, TranslateTransform)`，不改变布局。
- 平铺边界线是画布内的独立图层（`EdgeLayer`），线宽按 `1/scale` 补偿，缩放时保持视觉 1px。
- 预览用降采样副本（长边 ≤ 2048）保证响应；**导出用原图全分辨率**：导出时重新解码源文件，全尺寸浮点缓冲不常驻内存。
- 100% 缩放时平移量取整，保证 1:1 是真正的像素对齐。

## 7. 算法口径（数值必须与参考实现一致）

参考实现为 `参考资料/参考实现/` 下的三个 Python 脚本（`seamless_addfix.py`、`seamless_tiler.py`、`seamless_tiler_1d.py`），改动算法前先对齐它们；基准测试图为 `参考资料/测试图/P_vein_102.png`。

| 概念 | 定义 |
|---|---|
| 平滑校正（Ramp） | 每行/列两端差 `δ`，在两端各宽 `f` 的窗内加 `r(x)·δ`，`r` 由 `+0.5` 升余弦过渡到 `-0.5`；`out[0]==out[n-1]` 恒成立 |
| 重定位（Roll） | `D = roll(I, off) - I`；周期性高斯模糊得 `D_lo`、`D_hi = D - D_lo`；`out = I + M_lo·D_lo + M_hi·D_hi` |
| 环面权重 | `m = 1 - (1-wx)(1-wy)`（并集）；单轴时把另一轴权重强制为 0 |
| 假补边 | 末尾行/列与首行/列**逐位完全相同**，默认裁掉；不裁会让端差恒为 0，骗过所有判断 |
| 端差比 ratio | `接缝相邻差 / 画面内部相邻差`；≥1 表示接缝比画面内部更跳，≤1 表示已看不到接缝 |
| 归一化基准 | Ramp 的 `f` 按**该轴自身长度**取百分比；Roll 的 band/feather/sigma 按 `min(H,W)` 取百分比（与 Python 版一致） |

**默认值**（实测得出，改动需重新验证）：`Fade=12%`、`Core=0.6%`、`FeatherLo=8%`、`FeatherHi=1.8%`、`SigmaLo=1%`。

## 8. 文件体系维护规则

| 文件 | 何时更新 |
|---|---|
| `AGENTS.md`（本文件） | 边界 / 技术栈 / 结构 / 约定变化时同步 |
| `repo.md` | **任何文件增删改后立即同步**（项目地图，只记「有什么、干什么」） |
| `里程碑.md` | 动工前建；每完成一条立即改状态；每轮迭代收尾时新建下一轮，历史保留 |
| `交付清单.md` | 交付物 / 运行环境 / 打包方式变化时更新 |
| `docs/` | 按 [docs/SKILL.md](docs/SKILL.md) 与 [docs/STYLE.md](docs/STYLE.md)：一次整一个面板；功能结论必须能追溯到源码 |

### 每轮对话启动动作

1. 读本文件（边界、约定、结构）。
2. 读 [repo.md](repo.md) 定位文件。
3. 读 [里程碑.md](里程碑.md) 看进度与未完成项。
4. 改完代码 → 同步 repo.md / 里程碑.md / docs；一个功能条目做完就提交一次 git。

## 9. 待测试设计的模块

| 模块 | 测试要点 |
|---|---|
| `SeamlessProcessor.ApplyRamp` | 处理前后端差必须为 0；画面内部（权重为 0 的区域）逐像素不变 |
| `SeamlessProcessor.ApplyRoll` | 单轴/双轴权重正确；中心区域不被改动 |
| `SeamlessProcessor.DetectDuplicateBorder` | 人造 1~4px 复制边能被检出；正常图不误裁 |
| `SeamMetrics` | 纯色图 ratio 定义无除零；无缝图 ratio ≈ 0 |
| `ImageIO` | 有/无 alpha 的往返；非 96 DPI 图片的像素尺寸不变 |

## 10. 反过度设计提示

- 不加 MVVM 框架、DI 容器、接口抽象层。Core 就是 5 个静态类/记录类型。
- 不为「以后可能要批量处理」预留接口。
- 不为单个参数写单独的类；参数就是一个 `record`。
- 不写自定义控件；样式用 `App.xaml` 命名 Style，需要时再抽。
