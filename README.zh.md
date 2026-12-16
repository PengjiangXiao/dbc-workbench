# DBC Workbench

简体中文 | [English](README.md)

面向汽车电子 CAN / CAN FD / J1939 的纯离线 Windows DBC 桌面工程工作台（WPF / .NET 8）与命令行工具（`dbc-workbench`）——集全量编辑、交互式位布局图、反向组帧、ISO 11898 总线负载与 ECU 拓扑分析、离线 `.blf`/`.asc`/`.csv` 日志回放、OEM Excel 矩阵映射模板、语义对比、DRC 体检及 ECU 级 C11 代码生成于一体。

## 项目来源

DBC Workbench 基于 [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc) 开发，并在仓库中按上游 MIT 许可证保留和使用部分源码。

- 上游项目：[ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)
- 上游版权：`Copyright (c) 2021 Wu Qi`
- 本项目定位：面向 Windows 的独立 DBC 桌面工具和 CLI，不是 EasyDbc 上游官方产品，也不由上游项目维护或背书。

在 v2.0 中，DBC Workbench 在上游解析、生成和 Excel 能力的基础上，补齐了完整 DBC 编辑闭环（含 `SIG_GROUP_`、`BO_TX_BU_`、`BA_DEF_`/`BA_`、`VAL_`、J1939 PGN 解析）、50 步撤销重做、交互式 `8×8`/`64×8` 位布局矩阵、原始帧解码与反向组帧、ISO 11898 经典 CAN / CAN FD 总线负载率与 ECU 通信拓扑、纯离线 Vector `.blf`/`.asc`/`.csv` 日志回放与多信号波形图、自定义 OEM Excel 映射模板、按 ECU 裁剪的 C11 代码生成、Fluent Precision 双主题 UI 与 Windows 安装器。完整第三方声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

DBC Workbench 只处理本机文件。它不连接 CAN 硬件，也不发送或接收实时 CAN 帧。原始帧解码、反向组帧与日志回放仅处理手工输入数据或离线日志文件；`gen-c` 只生成 C11 源码，不编译、不烧录也不控制 ECU；Diff、DRC 与总线负载结果仅作为工程辅助信息，不构成车辆、安全、协议或标准认证。

## v2.0.0 核心升级亮点

- **Fluent Precision 双主题工作台**：支持 **Daylight Slate（浅色）** 与 **Obsidian Dark（深色，含 Win32 DWM 原生深色标题栏与 ToolTip 同步）** 一键切换；4 组可折叠左侧导航（收起后自动显示图标 + 2~3 字简称）；**`Ctrl+K` 全局快速检索**（跨页面 / 报文 / CAN ID / PGN / 信号瞬时跳转）；顶部实时 DRC 状态徽章。
- **内置 Golden 行业示例包（`samples/`）**：随软件分发 5 份典型工程 DBC（新能源动力网、ADAS CAN FD 64B、J1939 重卡、版本对比变体、DRC 冲突演示）和 2 份 EV 驾驶循环日志（`.asc` / `.csv`），无 DBC 文件也能一键体验全流程。
- **交互式 `8×8` / `64×8` 位布局矩阵与反向组帧器**：高亮信号占用的字节/位与非互斥冲突，支持点击空白位快速填入起始位、复用分支过滤与 64B 紧凑行高切换；反向组帧支持按物理值或枚举下拉一键生成 CAN / CAN FD Hex 载荷。
- **总线负载率与交互式 ECU 通信拓扑**：按 ISO 11898-1 计算经典 CAN 与 CAN FD 标称/最坏位填充负载率、平均帧位利用率与总线健康度，提供支持滚轮缩放/拖拽平移与 Tx/Rx 高亮的交互式 ECU 通信拓扑图。
- **离线 `.blf` / `.asc` / `.csv` 日志回放与波形**：纯 .NET 8 解析 Vector 二进制 `.blf`（含 zlib `LOG_CONTAINER` 压缩块及 CAN / CAN FD 64B 帧）、`.asc` 与 `.csv` 日志，支持最多 6 路信号归一化叠加波形、十字读数、时间轴缩放平移、极值保留抽稀与 CSV 导出。
- **企业级编辑与 OEM Excel 映射**：支持 `SIG_GROUP_` 信号组、`BO_TX_BU_` 附加发送节点（无损往返）、全局/节点/报文/信号级 `BA_DEF_`/`BA_` 自定义属性、J1939 `Priority / PGN / DA / SA` 自动解析、`gen-c` 按 ECU 裁剪（`--node`/`--enums`/`--init`/`--e2e`），以及可导入/导出 JSON 的 OEM Excel 通信矩阵映射模板。

![DBC Workbench 编辑器 — Daylight Slate 浅色主题](docs/images/dbc-workbench-editor.png)

![DBC Workbench 编辑器 — Obsidian Dark 深色主题](docs/images/dbc-workbench-editor-dark.png)

## Windows 安装

发布包采用 self-contained `win-x64` 形式，不要求用户另行安装 .NET 运行时。

1. 从 [Releases](https://github.com/PengjiangXiao/dbc-workbench/releases) 页面下载 `DBC-Workbench-Setup-x64.exe`。
2. 运行安装程序并按向导完成安装。
3. 从开始菜单或桌面快捷方式启动 **DBC Workbench**。

当前安装包未进行代码签名，Windows SmartScreen 可能显示“未知发布者”。运行前请先核对下方 SHA-256 校验值：

```text
文件：    DBC-Workbench-Setup-x64.exe
版本：    2.0.0
大小：    87,837,061 bytes
SHA-256:  21AD5D303339EC3A21C5AD3369AFF13A36667020DE86921D3B0E9301E5508D3C
```

## 快速开始

### 方式一：使用内置行业示例一键体验（无需准备 DBC）

1. 打开左侧 **DBC 编辑**，在工具栏下拉框选择示例（如 `新能源动力网 (经典 CAN)` 或 `ADAS CAN FD 64B`）并点击 **加载示例**。
2. 查看中央 `8×8` / `64×8` 位布局图，切换到 **总线与拓扑** 查看负载率与 ECU 通信链路，或进入 **日志回放** 点击 **加载示例日志** + **开始解码** 绘制时序波形。
3. 随时按 **`Ctrl+K`** 打开全局快速检索，直接跳转到任意报文、CAN ID、J1939 PGN、信号或功能页。

### 方式二：从零创建报文与信号并解码验证

1. 点击 **新建**（空白文档默认包含 `ECU` 节点）。
2. 在 **报文** 页签填写 `VehicleStatus`、`0x100`、DLC `8`、主发送节点 `ECU`，点击 **新增报文**。
3. 在 **信号** 页签填写 `VehicleSpeed`（起始位 `0`、位长 `16`、`Intel`、`Unsigned`、Factor `0.01`、最大值 `655.35`、单位 `km/h`），点击 **新增信号**。
4. 切换到 **原始帧解码**，输入 `0x100` 与 `10 27 00 00 00 00 00 00` 点击 **解码**（结果 `100 km/h`），也可切换到 **反向组帧** 从物理值反向生成 Hex 载荷。

![反向组帧器与位布局视图](docs/images/dbc-workbench-decoder.png)

![总线负载分析与交互式 ECU 拓扑图](docs/images/dbc-workbench-analysis.png)

![离线 CAN 日志回放与多信号波形](docs/images/dbc-workbench-logreplay.png)

![Ctrl+K 全局快速检索弹窗](docs/images/dbc-workbench-quicksearch.png)

## 桌面应用功能全览

桌面端提供 4 大分组、共 11 个纯离线工作流入口（左侧栏收起后自动显示图标与 2~3 字简称）：

| 分组 | 功能页 | 用途 |
| --- | --- | --- |
| **工作台** | **DBC 编辑** | 报文/信号/节点/值表/`SIG_GROUP_`/`BO_TX_BU_`/自定义属性完整 CRUD、50 步撤销重做、J1939 PGN 徽章、交互式位布局图 |
| | **原始帧解码** | 手工 CAN ID + Hex 解码，以及 **反向组帧** 物理值/枚举转 Hex |
| **评审与交付** | **版本对比** | 对比两份 DBC 的兼容/破坏性/新增/删除/修改/重命名差异，支持导出 Markdown 与 Excel 报告 |
| | **DBC 体检** | 纯离线 DRC（位重叠、越界、重复定义、悬空节点、可疑值、损坏注释），支持一键体检当前文档 |
| | **生成 C** | 生成 C11 pack/unpack 头文件，支持 `--node` 按 ECU 裁剪、`VAL_` 枚举宏、`_init` 初始值与 E2E 校验钩子 |
| | **矩阵导出** | 导出全局信号矩阵或指定节点的 Tx/Rx Markdown 视图 |
| **文件工具箱** | **文件转换** | 独立 `DBC <-> Excel` 转换，支持标准编辑工作簿与自定义 OEM Excel 矩阵映射模板（JSON 导入/导出） |
| | **DBC 合并** | 按文件顺序分析阻塞/非阻塞冲突并合并多份 DBC |
| | **编码转换** | 在保持模型语义完全一致的前提下无损转换为 `UTF-8` / `GB18030` / `GBK` 等目标编码 |
| **分析与回放** | **总线与拓扑** | 经典 CAN / CAN FD 总线负载率分析、KPI 进度条与交互式 ECU 通信拓扑图 |
| | **日志回放** | 离线 `.blf` / `.asc` / `.csv` 解码、6 路归一化叠加波形（缩放/平移/极值抽稀）与 CSV 导出 |

## 命令行工具

公开命令名为 `dbc-workbench`，安装包内附带 `cli\dbc-workbench.cmd`：

```powershell
Set-Location "$env:LOCALAPPDATA\Programs\DBC Workbench\cli"
.\dbc-workbench.cmd --help
```

| 命令 | 用法 |
| --- | --- |
| `diff` | `dbc-workbench diff <旧.dbc> <新.dbc> [--md 报告.md] [--xlsx 报告.xlsx] [--no-expand]` |
| `check` | `dbc-workbench check <文件.dbc> [--md 报告.md]` |
| `gen-c` | `dbc-workbench gen-c <文件.dbc> [--out 目录] [--no-phys] [--node ECU] [--enums] [--init] [--e2e]` |
| `export` | `dbc-workbench export <文件.dbc> [--md 报告.md] [--node 节点名]` |
| `excel-import` | `dbc-workbench excel-import <输入.xlsx> --out <输出.dbc> [--encoding auto\|UTF_8\|UTF-8\|GB18030\|GBK]` |
| `excel-export` | `dbc-workbench excel-export <输入.dbc> --out <输出.xlsx>` |
| `merge` | `dbc-workbench merge <a.dbc> <b.dbc> [...] --out <merged.dbc>` |
| `convert` | `dbc-workbench convert <输入.dbc> --encoding <名称> --out <输出.dbc>` |

退出码：`0` 表示成功或无破坏性结果，`2` 表示发现破坏性变更或 DRC Error，`1` 表示参数或运行错误。

## 从源码构建、测试与打包

环境要求：
- Windows 与 PowerShell
- .NET 8 SDK（如不在 `PATH` 中，可设置 `DBC_WORKBENCH_DOTNET` 或通过 `-DotnetPath` 指定）
- GCC（用于验证生成的 C11 代码编译，可通过 `-GccPath` 或 `DBC_WORKBENCH_GCC` 指定）
- Inno Setup 6（`ISCC.exe`，仅打包安装程序时需要）

```powershell
& .\scripts\build.ps1 -Configuration Release
& .\scripts\test.ps1 -Configuration Release
& .\scripts\smoke.ps1 -Configuration Release
& .\scripts\package.ps1
```

## 当前验证基线（v2.0.0）

- Release 构建：**0 个警告，0 个错误**。
- Core 与 CLI 测试（`DbcWorkbench.Core.Tests`）：**383 / 383 通过**。
- WPF 桌面端测试（`DbcWorkbench.App.Tests`）：**63 / 63 通过**。
- Release smoke（`scripts/smoke.ps1`）：**通过（退出码 0）**，覆盖 CLI 全工作流、生成 C11 的 GCC `-std=c11 -Wall -Wextra -Werror` 严格编译及 GUI 启动检查。
- self-contained `win-x64` 发布包（`artifacts\publish\win-x64`）：**485 个文件，252.02 MiB**（含 `samples/` 示例包与 `cli/`），已通过隔离目录冒烟并打包为 `artifacts\installer\DBC-Workbench-Setup-x64.exe`（**87,837,061 bytes**，SHA-256 `21AD5D303339EC3A21C5AD3369AFF13A36667020DE86921D3B0E9301E5508D3C`）。

## 仓库结构

```text
src/DbcWorkbench.Core/          纯离线处理核心（编辑、编解码、负载分析、BLF/ASC/CSV 回放、OEM Excel、C11 生成）
src/DbcWorkbench.Cli/           命令行应用（dbc-workbench）
src/DbcWorkbench.App/           WPF 桌面应用（Daylight Slate & Obsidian Dark 双主题）
src/Upstream/EasyDbc/           按 MIT 许可证保留的 EasyDbc 上游源码
samples/                        内置 Golden DBC 与 EV 驾驶循环日志示例
tests/DbcWorkbench.Core.Tests/  Core 与 CLI 单元测试
tests/DbcWorkbench.App.Tests/   WPF STA UI 与主题测试
scripts/                        构建、测试、smoke 与打包脚本
installer/                      Inno Setup 定义（DBCWorkbench.iss）
licenses/                       锁定依赖清单与第三方许可证正文
```

## 许可证与第三方声明

本项目按 [MIT License](LICENSE) 发布。第三方与上游源码声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 及 [licenses/PACKAGE-MANIFEST.md](licenses/PACKAGE-MANIFEST.md)。
