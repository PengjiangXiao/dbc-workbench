<div align="center">

<img src="src/DbcWorkbench.App/Assets/DBCWorkbench.png" alt="DBC Workbench Logo" width="76" />

# DBC Workbench

**一款现代化、免费开源、100% 纯离线的 Vector CANdb++ 替代工作台 —— 专为汽车电子 CAN / CAN FD / J1939 工程师打造。**

**简体中文** | [English](README.md)

[![Release](https://img.shields.io/github/v/release/PengjiangXiao/dbc-workbench?style=flat-square&color=0B74DE)](https://github.com/PengjiangXiao/dbc-workbench/releases)
[![CI](https://github.com/PengjiangXiao/dbc-workbench/actions/workflows/ci.yml/badge.svg)](https://github.com/PengjiangXiao/dbc-workbench/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-15803D?style=flat-square)](LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Tests](https://img.shields.io/badge/Tests-446%20Passed-15803D?style=flat-square)](#当前验证基线v200)
[![Offline](https://img.shields.io/badge/100%25%20%E7%BA%AF%E7%A6%BB%E7%BA%BF-%E9%9B%B6%E8%81%94%E7%BD%91%E9%9B%B6%E9%81%A5%E6%B5%8B-0F172A?style=flat-square)](#下载与安装)

<br />

<img src="docs/images/dbc-workbench-editor-dark.png" alt="DBC Workbench 深色主题 — 编辑器与交互式位布局" width="92%" />

</div>

---

## 为什么选择 DBC Workbench？

车企和 Tier-1 的保密通信矩阵严禁上传到在线网页工具，而传统 Win95 画风的老旧桌面软件又缺少 CAN FD 64 字节位图、离线 `.blf` 波形回放、语义 Diff 门禁和自定义 OEM Excel 矩阵互转。**DBC Workbench** 在一个 **100% 纯离线、MIT 开源** 的工具集中一次性解决全部痛点。

| 核心能力 | **DBC Workbench (MIT)** | Vector CANdb++ | 在线 Web DBC 工具 | 收费商用套件 |
| --- | :---: | :---: | :---: | :---: |
| **100% 纯离线（保密矩阵零泄露）** | ✅ 仅本地文件 | ✅ 本地 | ❌ 需上传云端 | ✅ 本地 |
| **免安装绿色便携版（车企 IT 友好）** | ✅ `win-x64` Portable Zip | ❌ 需安装 | ✅ 浏览器 | ❌ 加密狗 / 授权 |
| **CAN FD 64B 交互式位布局与冲突高亮** | ✅ 8×8 / 64×8 + 点击填位 | ⚠️ 仅表格 | ⚠️ 功能受限 | ✅ 收费 |
| **离线 `.blf` / `.asc` / `.csv` 日志波形** | ✅ 纯 .NET 解析 zlib BLF + 6路曲线 | ❌ 需配 CANoe | ❌ 通常不支持 | ✅ 昂贵 |
| **反向组帧器（物理值/枚举 → Hex）** | ✅ 内置 | ❌ | ❌ | ✅ 收费 |
| **语义 Diff + 破坏性变更 CI 门禁** | ✅ GUI + Linux/Win CLI (`exit 2`) | ❌ | ❌ | ⚠️ 独立工具 |
| **OEM Excel 矩阵自定义 JSON 映射模板** | ✅ 支持合并单元格 + 严格往返 | ❌ | ❌ | ⚠️ 定制脚本 |
| **ECU 级 C11 代码生成 + E2E 钩子** | ✅ `--node` / `--enums` / `--init` / `--e2e` | ❌ | ⚠️ 基础 | ✅ 收费 |
| **浅/深双主题 + `Ctrl+K` 全局检索** | ✅ Daylight Slate & Obsidian Dark | ❌ Win95 界面 | ⚠️ | ⚠️ |

---

## 下载与安装

> **无需管理员权限 · 100% 纯离线 · 零联网零遥测**
> 专为车企/Tier-1 管控严苛的办公内网设计：提供免安装绿色便携包（解压即用），安装版也仅写入用户目录 `%LOCALAPPDATA%`，无需额外安装 .NET 运行时。

| 分发包 | 适用场景 | 大小 | SHA-256 |
| --- | --- | --- | --- |
| [**`DBC-Workbench-win-x64-portable.zip`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | **车企内网首选（免安装绿色版）** —— 解压直接运行 `DBCWorkbench.exe` | `118,542,081` B | `D5177B8462A49B71D6DFC212F4997EB2D437240866F1A428EEB6ACEDA1033260` |
| [**`DBC-Workbench-Setup-x64.exe`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | 标准 Windows 用户级安装器（开始菜单 + 可选桌面快捷方式） | `87,839,393` B | `4BF9938CD6CC7A00D1B6A9EAB0BF2709C8444681496303D129436E604936E9C9` |
| [**`DBC-Workbench-cli-linux-x64.tar.gz`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | Linux x64 独立命令行包，用于 GitLab CI / GitHub Actions 流水线门禁 | `40,685,240` B | `DD8C36AD726A354E64E1A8B1DDD559FDA62326B204039704941C040CB672983B` |

*（注：当前 Windows `.exe` 安装器尚未购买代码签名证书，SmartScreen 可能提示“未知发布者”；可通过上方 SHA-256 核验，或直接使用绿色便携包。）*

---

## 界面实机预览

<table>
  <tr>
    <td width="50%">
      <img src="docs/images/dbc-workbench-editor.png" alt="Daylight Slate 浅色主题" />
      <p align="center"><b>Daylight Slate 浅色主题</b> · 全量 CRUD、50 步撤销重做、位布局矩阵与 J1939 PGN 解析</p>
    </td>
    <td width="50%">
      <img src="docs/images/dbc-workbench-decoder.png" alt="反向组帧器" />
      <p align="center"><b>反向组帧器</b> · 物理值 / 枚举快捷选择 → 实时生成 CAN Hex 载荷</p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/images/dbc-workbench-analysis.png" alt="总线负载与 ECU 拓扑图" />
      <p align="center"><b>ISO 11898 总线负载与 ECU 拓扑</b> · 经典 CAN / CAN FD 负载率 KPI 与 Tx/Rx 通信链路</p>
    </td>
    <td width="50%">
      <img src="docs/images/dbc-workbench-logreplay.png" alt="离线 BLF/ASC/CSV 日志回放" />
      <p align="center"><b>离线日志回放（.blf / .asc / .csv）</b> · 6 路归一化叠加波形、十字读数与时间轴缩放平移</p>
    </td>
  </tr>
</table>

<div align="center">
  <img src="docs/images/dbc-workbench-quicksearch.png" alt="Ctrl+K 全局快速检索" width="84%" />
  <p><b><code>Ctrl+K</code> 全局快速检索</b> · 跨功能页、报文名、CAN ID、J1939 PGN 与信号瞬时跳转</p>
</div>

---

## 30 秒快速上手

### 方式一：内置 Golden 示例包一键体验（无需自己找 DBC）

1. 启动 `DBCWorkbench.exe`，进入 **DBC 编辑**。
2. 在工具栏示例下拉框选择 `新能源动力网 (经典 CAN)`、`ADAS CAN FD 64B` 或 `J1939 重型商用车`，点击 **加载示例**。
3. 切换到 **总线与拓扑** 查看总线负载率与 ECU 通信图；或进入 **日志回放** 点击 **加载示例日志** + **开始解码**，体验多信号时序波形与缩放平移。
4. 任意页面按 **`Ctrl+K`** 即可全局快速检索并跳转。

### 方式二：从零新建报文、信号并解码验证

1. 点击 **新建**（默认自带 `ECU` 节点）。
2. 在 **报文** 页签填写 `VehicleStatus`、`0x100`、DLC `8`、主发送节点 `ECU`，点击 **新增报文**。
3. 在 **信号** 页签填写 `VehicleSpeed`（起始位 `0`、位长 `16`、`Intel`、`Unsigned`、Factor `0.01`、最大值 `655.35`、单位 `km/h`），点击 **新增信号**。
4. 切换到 **原始帧解码**，输入 `0x100` 与 `10 27 00 00 00 00 00 00` 点击 **解码**（得到 `100 km/h`），也可切换到 **反向组帧** 从物理值反向生成 Hex。

### 方式三：将 DBC 语义 Diff 与 DRC 接入 Linux CI/CD 流水线

```yaml
# 使用 DBC-Workbench-cli-linux-x64.tar.gz 在 GitHub Actions / GitLab CI 中自动拦截问题 DBC
- name: Run DBC DRC & Breaking Diff Gate
  run: |
    ./DbcWorkbench.Cli check ./dbc/vehicle.dbc --md ./drc-report.md
    ./DbcWorkbench.Cli diff ./dbc/baseline.dbc ./dbc/vehicle.dbc --md ./diff-report.md
```

退出码：`0` = 通过 / 无破坏性变更，`2` = 发现 DRC Error 或破坏性变更，`1` = 参数或运行错误。

---

## 桌面应用功能全览（4 大分组 · 11 项离线工具）

左侧导航支持完整展开与 **68px 收起简称模式（图标 + 2~3 字简称）**：

| 分组 | 功能页 | 核心能力 |
| --- | --- | --- |
| **工作台** | **DBC 编辑** | 报文/信号/节点/值表/`SIG_GROUP_`/`BO_TX_BU_`/`BA_DEF_`/`BA_` 全量编辑、50 步撤销重做、J1939 PGN 徽章、交互式位布局图 |
| | **原始帧解码** | 手工 CAN/FD 原始帧解码，以及 **反向组帧** 物理值/枚举转 Hex 载荷 |
| **评审与交付** | **版本对比** | 对比两版 DBC 的兼容/破坏性/新增/删除/修改/重命名差异，导出 Markdown 与 Excel 报告 |
| | **DBC 体检** | 纯离线 DRC（位重叠、越界、重复定义、悬空节点、可疑值、损坏注释），支持一键体检当前文档 |
| | **生成 C** | 生成 C11 pack/unpack 头文件（支持 `--node` 按 ECU 裁剪、`VAL_` 宏、`_init` 与 E2E 校验钩子） |
| | **矩阵导出** | 导出全局信号矩阵或指定节点的 Tx/Rx Markdown 视图 |
| **文件工具箱** | **文件转换** | 独立 `DBC <-> Excel` 转换，支持严格往返工作簿与可导入/导出 JSON 的 OEM Excel 映射模板 |
| | **DBC 合并** | 按文件顺序分析阻塞/非阻塞冲突并合并多份 DBC |
| | **编码转换** | 保持模型语义无损的前提下转换为 `UTF-8` / `GB18030` / `GBK` 等目标编码 |
| **分析与回放** | **总线与拓扑** | 经典 CAN / CAN FD 总线负载率分析、KPI 进度条与可缩放/平移的交互式 ECU 拓扑图 |
| | **日志回放** | 纯 .NET 离线解析 `.blf` / `.asc` / `.csv`、6 路叠加波形（缩放/平移/极值抽稀）与 CSV 导出 |

---

## 命令行工具（`dbc-workbench`）

Windows 安装包内附 `cli\dbc-workbench.cmd`，Linux 发布包提供 `./DbcWorkbench.Cli`：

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

---

## 从源码构建、测试与打包

环境要求：Windows + PowerShell（`Core` 与 `Cli` 也支持 Linux/macOS）、.NET 8 SDK、可选 GCC（用于 C11 编译验证）、Inno Setup 6（仅打包 Windows 安装器时需要）。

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
- Release smoke（`scripts/smoke.ps1`）：**通过（退出码 0）**，覆盖 CLI 全流程、生成 C11 的 GCC `-std=c11 -Wall -Wextra -Werror` 严格编译及 GUI 启动检查。
- 全部 3 种分发产物（`Setup-x64.exe`、`win-x64-portable.zip`、`cli-linux-x64.tar.gz`）：**已构建并校验 SHA-256**。

## 仓库结构

```text
src/DbcWorkbench.Core/          纯离线处理核心（编辑、编解码、负载分析、BLF/ASC/CSV 回放、OEM Excel、C11 生成）
src/DbcWorkbench.Cli/           跨平台命令行工具（dbc-workbench）
src/DbcWorkbench.App/           WPF 桌面应用（Daylight Slate & Obsidian Dark 双主题）
src/Upstream/EasyDbc/           按 MIT 许可证保留的 EasyDbc 上游源码
samples/                        内置 Golden DBC 与 EV 驾驶循环日志示例
tests/DbcWorkbench.Core.Tests/  Core 与 CLI 单元测试
tests/DbcWorkbench.App.Tests/   WPF STA UI 与主题测试
scripts/                        构建、测试、smoke 与打包脚本
installer/                      Inno Setup 定义（DBCWorkbench.iss）
.github/workflows/ci.yml        GitHub Actions 双平台 CI 工作流
```

---

## 项目来源、使用边界与许可证

- **项目来源**：基于 [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)（`Copyright (c) 2021 Wu Qi`，MIT 许可证）开发。DBC Workbench 是独立的桌面工具和 CLI，并非 EasyDbc 官方产品。
- **纯离线边界声明**：DBC Workbench 仅处理本机文件，不连接 CAN 硬件，也不收发实时 CAN 帧；`gen-c` 仅生成 C11 源码（不烧录或控制 ECU）；Diff、DRC 与总线负载报告仅作为工程辅助参考，不构成任何车规、安全或标准认证。
- **开源协议**：按 [MIT License](LICENSE) 发布，完整第三方依赖声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) 与 [licenses/PACKAGE-MANIFEST.md](licenses/PACKAGE-MANIFEST.md)。
