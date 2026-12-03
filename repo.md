# repo.md —— 项目地图

> 只记「有什么、各干什么」。任何文件增删改后立即同步。

## 项目树

```
Seamless/
├── App.xaml / App.xaml.cs            应用入口 + 全局样式与画刷资源
├── MainWindow.xaml / .cs             唯一窗口：布局 + 交互编排
├── Seamless.csproj                   主工程（WPF, net9.0-windows）
├── Seamless.sln                      解决方案
├── app.manifest                      PerMonitorV2 DPI 声明
├── .gitignore                        忽略 bin/obj/.vs/_out
│
├── Core/                             纯算法层（不引用 WPF，除 ImageIO 编解码）
│   ├── ImageBuffer.cs                交错 BGRA 浮点图像缓冲，唯一数据载体
│   ├── ImageIO.cs                    文件 ↔ ImageBuffer ↔ BitmapSource；降采样
│   ├── SeamlessParams.cs             参数模型（Axis/Mode/Fade/Offset + 高级参数）
│   ├── SeamlessProcessor.cs          两种算法：Ramp（平滑校正）/ Roll（重定位）
│   └── SeamMetrics.cs                接缝质量量化（ratio）
│
├── Tests/                            独立的 Core 验证台（不依赖 UI）
│   ├── SelfTest.csproj               链接 Core 源码的控制台工程
│   └── Program.cs                    算法断言 + 质量数值输出
│
├── _tools/                           开发期验证脚本（不属于交付物）
│   ├── capture-window.ps1            截取指定进程的窗口
│   ├── ui-test.ps1                   UIAutomation 驱动的界面功能测试
│   ├── diag-combo.ps1                读取下拉框当前选中项（诊断用）
│   └── test-export.ps1               端到端导出流程验证
│
├── docs/                             文档基地
│   ├── README.md                     文档索引 + 面板清单状态
│   ├── SKILL.md                      文档维护流程（只读，外部模板）
│   ├── STYLE.md                      文档写作范式（只读，外部模板）
│   ├── load/                         功能：加载图片
│   ├── canvas-preview/               功能：画布预览（平铺/缩放/平移/背景/边界）
│   ├── param-panel/                  功能：参数面板
│   ├── export/                       功能：导出
│   └── errors/                       全应用错题集
│
├── 参考资料/                          外部参考资料（只读，不入库）
│   ├── workflow-zh - v20261126.md     workflow 流程文档
│   ├── 参考实现/                       三个 Python 参考脚本（算法口径基准）
│   └── 测试图/                         自测与对齐用的基准图片
├── AGENTS.md                         协约入口：边界/技术栈/结构/约定
├── repo.md                           本文件：项目地图
├── 里程碑.md                         迭代进度记录
└── 交付清单.md                        交付口径
```

## 文件职责速查

| 文件 | 一句话职责 |
|---|---|
| `App.xaml` | 全局样式：颜色、按钮、输入框、分割线、棋盘背景画刷 |
| `MainWindow.xaml` | 三区布局：顶栏 / 画布区（含工具栏与状态栏）/ 右侧参数面板 |
| `MainWindow.xaml.cs` | 加载、防抖预览、画布变换、参数读写、导出 |
| `Core/ImageBuffer.cs` | 图像数据结构与索引、克隆、尾端裁切 |
| `Core/ImageIO.cs` | 解码/编码、alpha 判定、预览降采样 |
| `Core/SeamlessParams.cs` | 参数 record + 枚举 + 默认值常量 |
| `Core/SeamlessProcessor.cs` | 假补边检测、Ramp/Roll 两种修正、平移搜索、盒式模糊 |
| `Core/SeamMetrics.cs` | 端差比 ratio 统计与警告判据 |
| `Tests/Program.cs` | 13 项算法断言 + 与 Python 参考实现对齐的数值输出 |
| `app.manifest` | DPI 感知声明（1:1 缩放依赖它） |
