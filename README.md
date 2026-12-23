# SW Connect

[![GitHub Stars](https://img.shields.io/github/stars/1Davidtao/codex-sw-connect?style=social)](https://github.com/1Davidtao/codex-sw-connect/stargazers)
[![License MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

让 Codex 连接 Windows 上正在运行的 SOLIDWORKS，读取装配结构、检查几何尺寸、复核两端定位，并按需切换标准视图。插件附带 `sw-precision` 的测量规则和尺寸链核算脚本。

## 安装

1. 在 Windows 64 位电脑上启动 SOLIDWORKS，确认能在 PowerShell 中运行 `codex plugin --help`。
2. 从 [Releases](https://github.com/1Davidtao/codex-sw-connect/releases/latest) 下载 **CodexSW.zip** 并完整解压，或克隆此仓库。
3. 在包含 `Install.ps1` 的目录执行以下命令。安装器使用本机 .NET Framework 4.8 编译器与 SOLIDWORKS API 运行库，生成本地 MCP 配置并注册插件。源码目录本身不含机器专用配置。

```powershell
.\Install.ps1
codex plugin list -m sw-local
```

4. 打开待测模型并新建 Codex 对话。先核对连接的文档和配置，再读取尺寸。

```text
$sw-connect 连接当前 SW，列出装配零件，分别测量盖板、铝框的长宽厚，并检查两端边距。
```

## 测量范围

| 工具 | 功能 |
| --- | --- |
| `sw_connect` | 识别当前进程、文档、配置和未保存状态 |
| `sw_components` | 分页列出装配实例、隐藏和压缩状态 |
| `sw_geometry` | 读取实体在合拢装配坐标系下的极值、中心与尺寸 |
| `sw_position` | 核对同轴两端距离、中心偏移和目标尺寸链 |
| `sw_dimensions` | 分页读取公开的草图和特征尺寸 |
| `sw_view` | 调整标准视角和缩放 |

插件不修改或保存模型几何。实体极值包含隐藏实体，计算投影距离时应先确认所需基准。孔位、倒角、局部端面和公差需要独立核对。返回的文件路径和测量值会进入 Codex 对话。

已在 SOLIDWORKS 2026 SP3.2 上验证连接、装配清单和尺寸测量。详细参数、使用限制和卸载方法见[使用说明](使用说明.md)。

## 开源许可

本项目采用 [MIT 许可证](LICENSE)，允许商用、修改和再发布。分发软件副本或实质性部分时，请保留版权及许可声明。SOLIDWORKS 及其运行库由用户自行安装，遵循各自的许可条款。
