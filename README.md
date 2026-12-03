# 简单四方连续器（Seamless）

把一张纹理图修成可无缝平铺的四方 / 二方连续图，实时预览 3×3 平铺效果并导出。

## 快速开始

```powershell
# 运行
dotnet run --project Seamless.csproj

# 或用命令行传图片路径直接打开
dotnet run --project Seamless.csproj -- "D:\纹理\a.png"
```

发布单文件见 [交付清单.md](交付清单.md)。

## 用法

1. 把图片拖到顶部路径框（或输入路径后点「加载」）。
2. 右侧选「连续方向」：四方（左右+上下）/ 左右（二方）/ 上下（二方）。
3. 画布实时显示 3×3 平铺效果，滚轮缩放、中键拖动查看细节。
4. 点「导出…」选文件夹。

## 两个关键参数

| 参数 | 说明 |
|---|---|
| 连续方向 | 唯一区分二方/四方的开关。二方 = 1 个环轴，四方 = 2 个环轴 |
| 修复方式 | **平滑校正**（默认）：接缝精确归零，画面内容不动；**重定位**：搬内容换结构性衔接 |

其余参数默认值已调好，通常不需要动。

## 算法

两种模式，数学性质不同：

- **平滑校正**：逐行/列端点差摊到两端过渡带内，端差精确为 0，中心像素零改动。
- **重定位**：环绕平移 + 差异场分频羽化，端差降到「自然相邻」水平。

数值口径与参考实现（[参考资料/参考实现](参考资料/) 下的三个 Python 脚本）逐项对齐。详见 [docs/common/algorithm.md](docs/common/algorithm.md)。

## 开发

```powershell
# 编译
dotnet build -c Release

# 算法自测（13 项断言，不依赖 UI）
dotnet run --project Tests\SelfTest.csproj -- "参考资料\测试图\P_vein_102.png"
```

## 文档

| 文件 | 内容 |
|---|---|
| [AGENTS.md](AGENTS.md) | 协约入口：边界、技术栈、结构、代码风格、UI 约定 |
| [repo.md](repo.md) | 项目地图 |
| [里程碑.md](里程碑.md) | 迭代进度 |
| [交付清单.md](交付清单.md) | 交付口径 |
| [docs/README.md](docs/README.md) | 文档索引 |

## 环境

Windows 10 1809+ / Windows 11，.NET 9 Desktop Runtime。**无第三方依赖**。
