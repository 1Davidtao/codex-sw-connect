# SW Connect 2.0

[![GitHub Stars](https://img.shields.io/github/stars/1Davidtao/codex-sw-connect?style=social)](https://github.com/1Davidtao/codex-sw-connect/stargazers)
[![License MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

在 Windows 电脑的 Codex 客户端里用自然语言控制本机 SOLIDWORKS。Codex 理解尺寸和装配要求，插件通过本机 API 新建可编辑的零件、添加配合、保存原生文件，再重开测量并检查干涉。

> $sw-connect 在 SolidWorks 里做一块 100×60×8 mm 的蓝色底板，在上面居中装一块 60×40×12 mm 的橙色垫块。两件贴合，保存装配并检查干涉。

| [居中垫块](examples/plate-and-pad.json) | [四孔板和两个相同的隔套](examples/plate-and-spacers.json) |
| --- | --- |
| ![蓝色底板，橙色垫块居中贴合](examples/assembly.png) | ![四孔板，两个带通孔的圆柱隔套](examples/multi.png) |

上图为 SOLIDWORKS 实机示例。左图的垫块由 3 个基准配合定位，X 两端各 20 mm，Y 两端各 10 mm，总厚 20 mm。重开后测得两件体积为 48,000 和 28,800 mm³，未发现体积干涉。

## 安装或从 1.0 升级

1. Windows x64 上启动 SOLIDWORKS，确保可在 PowerShell 运行 `codex plugin --help`。需要本机 SOLIDWORKS API 运行库和 .NET Framework 4.8。
2. 下载并解压 [CodexSW.zip](https://github.com/1Davidtao/codex-sw-connect/releases/latest/download/CodexSW.zip)，或克隆本仓库。在包含 Install.ps1 的目录运行以下命令。

```powershell
.\Install.ps1
codex plugin list -m sw-local
```

3. 确认显示 2.0.0 且已启用。在电脑 Codex **新建对话**，粘贴上面的建模请求。也可直接问「$sw-connect 读取当前装配的组件清单，检查各件尺寸」。旧会话可能仍使用旧版工具。

安装器在本机编译插件，升级时备份原插件，保留旧运行目录。安装包不包含 SOLIDWORKS 运行库。无需配置网络端口。默认输出到 Windows 文档文件夹下的 `CodexSW\Builds\SW_<编号>\`。请保留装配和其引用的所有零件。

## 能做什么

| 工具 | 用途 |
| --- | --- |
| `sw_plan` | 只预检参数，计算名义范围和体积 |
| `sw_build` | 新建矩形件、圆柱件、直通孔和静态装配，保存 SLDPRT / SLDASM，重开后检查实体、尺寸、孔位、引用、配合与干涉 |
| `sw_connect` | 核对实例、活动文件、配置和未保存状态 |
| `sw_components` | 分页列出装配实例、隐藏和压缩状态 |
| `sw_geometry` | 读取合拢装配坐标系下的实体极值、中心和尺寸 |
| `sw_position` | 检查投影边距、偏心、外伸和尺寸链 |
| `sw_dimensions` | 读取当前配置的草图和特征公开尺寸 |
| `sw_view` | 切换标准视角或缩放 |

2.0 只新建独立模型，不改写已有工程。建模范围为沿 Z 拉伸的基础几何和固定姿态装配，暂不支持任意曲面、螺纹、盲孔、运动机构或导入现有零件组装。Codex 和插件通过本机 stdio 通信，插件不开放网络服务。传给 Codex 的路径和测量数据会进入对话。

实测环境为 SOLIDWORKS 2026 SP3.2。更多示例、参数、验证范围、排错和卸载方法见[使用说明](使用说明.md)。

## 许可

[MIT](LICENSE)。分发软件副本或实质性部分时请保留版权及许可声明。SOLIDWORKS 及其运行库遵循各自许可。
