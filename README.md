<div align="center">

<img src="src/DbcWorkbench.App/Assets/DBCWorkbench.png" alt="DBC Workbench Logo" width="76" />

# DBC Workbench

**A modern, free, open-source offline alternative to Vector CANdb++ — built for automotive CAN / CAN FD / J1939 engineers.**

[简体中文](README.zh.md) | **English**

[![Release](https://img.shields.io/github/v/release/PengjiangXiao/dbc-workbench?style=flat-square&color=0B74DE)](https://github.com/PengjiangXiao/dbc-workbench/releases)
[![CI](https://github.com/PengjiangXiao/dbc-workbench/actions/workflows/ci.yml/badge.svg)](https://github.com/PengjiangXiao/dbc-workbench/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-15803D?style=flat-square)](LICENSE)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Tests](https://img.shields.io/badge/Tests-446%20Passed-15803D?style=flat-square)](#verified-baseline-v200)
[![Offline](https://img.shields.io/badge/100%25%20Offline-Zero%20Telemetry-0F172A?style=flat-square)](#download--install)

<br />

<img src="docs/images/dbc-workbench-editor-dark.png" alt="DBC Workbench Obsidian Dark Theme — Editor & Interactive Bit Layout" width="92%" />

</div>

---

## Why DBC Workbench?

Confidential OEM communication matrices cannot be uploaded to random online DBC websites, while legacy Win95-era tools lack CAN FD 64-byte visualization, offline `.blf` waveform replay, semantic diffing, and CI/CD gates. **DBC Workbench** solves all of them in a single **100% offline, MIT-licensed** package.

| Capability | **DBC Workbench (MIT)** | Vector CANdb++ | Online Web DBC Tools | Paid Commercial Suites |
| --- | :---: | :---: | :---: | :---: |
| **100% Offline & Zero Cloud Upload** | ✅ Local only | ✅ Local | ❌ Uploads confidential DBC | ✅ Local |
| **Zero-Install Portable Zip (IT-Friendly)** | ✅ `win-x64` Portable Zip | ❌ Installer | ✅ Browser | ❌ Dongle / License |
| **CAN FD 64B Interactive Bit-Layout** | ✅ 8×8 / 64×8 + Conflict highlight | ⚠️ Basic table | ⚠️ Limited | ✅ Paid |
| **Offline `.blf` / `.asc` / `.csv` Waveforms** | ✅ Pure .NET zlib BLF + 6-signal plot | ❌ Needs CANoe | ❌ Usually none | ✅ Expensive |
| **Reverse Frame Encoder (Phys/Enum → Hex)** | ✅ Built-in | ❌ | ❌ | ✅ Paid |
| **Semantic Diff + Breaking-Change Gate** | ✅ GUI + Linux/Win CLI (`exit 2`) | ❌ | ❌ | ⚠️ Separate tool |
| **OEM Excel Matrix JSON Mapping Templates** | ✅ Custom templates + Strict round-trip | ❌ | ❌ | ⚠️ Custom scripts |
| **ECU-Scoped C11 Codegen + E2E Hooks** | ✅ `--node` / `--enums` / `--init` / `--e2e` | ❌ | ⚠️ Basic | ✅ Paid |
| **Light & Dark Themes + `Ctrl+K` Search** | ✅ Daylight Slate & Obsidian Dark | ❌ Win95 UI | ⚠️ | ⚠️ |

---

## Download & Install

> **Zero Admin Privileges Required · 100% Offline · Zero Telemetry**
> Works out of the box on locked-down OEM / Tier-1 corporate Windows PCs (installs to user `%LOCALAPPDATA%` or runs directly from the portable zip). No separate .NET runtime required.

| Package | Target Use Case | Size | SHA-256 |
| --- | --- | --- | --- |
| [**`DBC-Workbench-win-x64-portable.zip`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | **Recommended for corporate IT-locked PCs** — unzip & run `DBCWorkbench.exe` | `118,542,081` B | `D5177B8462A49B71D6DFC212F4997EB2D437240866F1A428EEB6ACEDA1033260` |
| [**`DBC-Workbench-Setup-x64.exe`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | Standard Windows user-level installer (Start menu + optional desktop shortcut) | `87,839,393` B | `4BF9938CD6CC7A00D1B6A9EAB0BF2709C8444681496303D129436E604936E9C9` |
| [**`DBC-Workbench-cli-linux-x64.tar.gz`**](https://github.com/PengjiangXiao/dbc-workbench/releases/tag/v2.0.0) | Self-contained Linux x64 CLI for GitHub Actions / GitLab CI DBC gates | `40,685,240` B | `DD8C36AD726A354E64E1A8B1DDD559FDA62326B204039704941C040CB672983B` |

*(Note: The Windows `.exe` installer is currently unsigned, so Windows SmartScreen may show "Unknown publisher". Verify the SHA-256 checksum above or use the Portable Zip directly.)*

---

## Visual Tour

<table>
  <tr>
    <td width="50%">
      <img src="docs/images/dbc-workbench-editor.png" alt="Daylight Slate Light Theme" />
      <p align="center"><b>Daylight Slate Light Theme</b> · Full CRUD, 50-step Undo/Redo, 8×8/64×8 Bit Layout & J1939 PGN Decoder</p>
    </td>
    <td width="50%">
      <img src="docs/images/dbc-workbench-decoder.png" alt="Reverse Frame Encoder" />
      <p align="center"><b>Reverse Frame Encoder</b> · Physical/Enum values → Hex payload synced with bit matrix</p>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/images/dbc-workbench-analysis.png" alt="Bus Load & Interactive ECU Topology" />
      <p align="center"><b>ISO 11898 Bus Load & ECU Topology</b> · Classic CAN / CAN FD load, KPI bars & Tx/Rx graph</p>
    </td>
    <td width="50%">
      <img src="docs/images/dbc-workbench-logreplay.png" alt="Offline BLF/ASC/CSV Log Replay" />
      <p align="center"><b>Offline Log Replay (`.blf`/`.asc`/`.csv`)</b> · 6-signal normalized overlay, crosshair & X-zoom/pan</p>
    </td>
  </tr>
</table>

<div align="center">
  <img src="docs/images/dbc-workbench-quicksearch.png" alt="Ctrl+K Global Quick Search" width="84%" />
  <p><b><code>Ctrl+K</code> Global Quick Search</b> · Jump instantly to any message, CAN ID, J1939 PGN, signal, or tool page</p>
</div>

---

## 30-Second Quick Start

### Option A: Explore Immediately with Built-In Golden Samples (`samples/`)

1. Launch `DBCWorkbench.exe` -> open **DBC 编辑** (`DBC Editor`).
2. Select a sample in the toolbar dropdown (e.g. `新能源动力网 (经典 CAN)`, `ADAS CAN FD 64B`, or `J1939 重型商用车`) and click **加载示例**.
3. Switch to **总线与拓扑** to inspect bus load & ECU links, or open **日志回放** -> **加载示例日志** -> **开始解码** to plot real EV drive-cycle signals offline.
4. Press **`Ctrl+K`** anywhere to jump to any signal, message, PGN, or tool page.

### Option B: Create & Verify a Message from Scratch

1. Click **新建** (includes default node `ECU`).
2. In the **报文** tab, enter `VehicleStatus`, `0x100`, DLC `8`, Transmitter `ECU`, and click **新增报文**.
3. In the **信号** tab, enter `VehicleSpeed` (`StartBit=0`, `Length=16`, `Intel`, `Unsigned`, `Factor=0.01`, `Maximum=655.35`, `Unit=km/h`) and click **新增信号**.
4. Switch to **原始帧解码**, enter `0x100` and `10 27 00 00 00 00 00 00`, and click **解码** -> `100 km/h` (or use **反向组帧** to generate Hex from physical values).

### Option C: Enforce DBC Quality in Linux CI/CD (`dbc-workbench`)

```yaml
# Example GitHub Actions / GitLab CI DBC gate using DBC-Workbench-cli-linux-x64.tar.gz
- name: Run DBC DRC & Breaking Diff Gate
  run: |
    ./DbcWorkbench.Cli check ./dbc/vehicle.dbc --md ./drc-report.md
    ./DbcWorkbench.Cli diff ./dbc/baseline.dbc ./dbc/vehicle.dbc --md ./diff-report.md
```

Exit codes: `0` = pass / non-breaking, `2` = DRC Error or breaking change detected, `1` = runtime/argument error.

---

## Desktop Application (11 Offline Tools in 4 Groups)

The sidebar supports both expanded grouped mode and a **68px collapsed icon + short-label rail mode**:

| Group | Tool | Key Capabilities |
| --- | --- | --- |
| **工作台** | **DBC 编辑** | Full CRUD for messages/signals/nodes/value-tables/`SIG_GROUP_`/`BO_TX_BU_`/`BA_DEF_`/`BA_`, 50-step Undo/Redo, J1939 PGN badge, interactive bit layout |
| | **原始帧解码** | Manual CAN/FD raw-frame decoding & **反向组帧** physical/enum-to-Hex encoding |
| **评审与交付** | **版本对比** | Semantic diff (compatible/breaking/added/removed/modified/renamed) with Markdown & Excel export |
| | **DBC 体检** | Offline DRC (bit overlap, out-of-bounds, duplicates, dangling nodes, suspicious values, damaged comments) |
| | **生成 C** | C11 pack/unpack header preview & export (`--node`, `--enums`, `--init`, `--e2e`) |
| | **矩阵导出** | Global matrix or node-scoped Tx/Rx Markdown export |
| **文件工具箱** | **文件转换** | Isolated `DBC <-> Excel` conversion supporting strict round-trip workbooks & customizable OEM JSON mapping templates |
| | **DBC 合并** | Ordered multi-DBC conflict analysis & merge |
| | **编码转换** | Lossless character encoding conversion (`UTF-8`, `GB18030`, `GBK`, etc.) with strict re-parse validation |
| **分析与回放** | **总线与拓扑** | Classic CAN / CAN FD bus-load analyzer, KPI progress bars & interactive ECU topology canvas |
| | **日志回放** | Pure .NET offline `.blf` / `.asc` / `.csv` decoding, 6-signal waveform plot (zoom/pan/decimation) & CSV export |

---

## Command-Line Interface (`dbc-workbench`)

Installed Windows packages include `cli\dbc-workbench.cmd`; Linux releases provide `./DbcWorkbench.Cli`:

| Command | Usage |
| --- | --- |
| `diff` | `dbc-workbench diff <old.dbc> <new.dbc> [--md report.md] [--xlsx report.xlsx] [--no-expand]` |
| `check` | `dbc-workbench check <file.dbc> [--md report.md]` |
| `gen-c` | `dbc-workbench gen-c <file.dbc> [--out dir] [--no-phys] [--node ECU] [--enums] [--init] [--e2e]` |
| `export` | `dbc-workbench export <file.dbc> [--md report.md] [--node name]` |
| `excel-import` | `dbc-workbench excel-import <input.xlsx> --out <output.dbc> [--encoding auto\|UTF_8\|UTF-8\|GB18030\|GBK]` |
| `excel-export` | `dbc-workbench excel-export <input.dbc> --out <output.xlsx>` |
| `merge` | `dbc-workbench merge <a.dbc> <b.dbc> [...] --out <merged.dbc>` |
| `convert` | `dbc-workbench convert <input.dbc> --encoding <name> --out <output.dbc>` |

---

## Build, Test & Package From Source

Requirements: Windows + PowerShell (or Linux/macOS for `Core` & `Cli`), .NET 8 SDK, optional GCC for C11 verification, Inno Setup 6 (`ISCC.exe`) for the Windows installer.

```powershell
& .\scripts\build.ps1 -Configuration Release
& .\scripts\test.ps1 -Configuration Release
& .\scripts\smoke.ps1 -Configuration Release
& .\scripts\package.ps1
```

## Verified Baseline (v2.0.0)

- Release build: **0 warnings, 0 errors**.
- Core & CLI tests (`DbcWorkbench.Core.Tests`): **383 / 383 passed**.
- WPF GUI tests (`DbcWorkbench.App.Tests`): **63 / 63 passed**.
- Release smoke (`scripts/smoke.ps1`): **passed (exit code 0)**, including CLI workflows, strict GCC `-std=c11 -Wall -Wextra -Werror` compilation on generated C, and GUI startup verification.
- Self-contained `win-x64` package + Portable Zip + `linux-x64` CLI + Inno Setup installer: **all built and verified**.

## Repository Structure

```text
src/DbcWorkbench.Core/          Offline DBC core (editing, decode/encode, bus load, BLF/ASC/CSV replay, OEM Excel, C11 gen)
src/DbcWorkbench.Cli/           Cross-platform CLI tool (dbc-workbench)
src/DbcWorkbench.App/           WPF desktop workbench (Daylight Slate & Obsidian Dark themes)
src/Upstream/EasyDbc/           Vendored EasyDbc upstream source (MIT)
samples/                        Built-in Golden DBC & EV drive-cycle log samples
tests/DbcWorkbench.Core.Tests/  Core & CLI unit tests
tests/DbcWorkbench.App.Tests/   WPF STA UI & theme tests
scripts/                        build, test, smoke, and package scripts
installer/                      Inno Setup definition (DBCWorkbench.iss)
.github/workflows/ci.yml        GitHub Actions CI (ubuntu-latest + windows-latest)
```

---

## Project Origin, Scope & License

- **Upstream origin**: Based on [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc) (`Copyright (c) 2021 Wu Qi`, MIT License). DBC Workbench is an independent desktop tool and CLI, not an official EasyDbc product.
- **Offline scope disclaimer**: DBC Workbench operates strictly on local files. It does not connect to CAN hardware or transmit/receive live CAN frames. `gen-c` generates C11 source code only (no flashing/ECU control). Diff, DRC, and bus-load reports are engineering aids, not vehicle, safety, protocol, or standards certification.
- **License**: Released under the [MIT License](LICENSE). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [licenses/PACKAGE-MANIFEST.md](licenses/PACKAGE-MANIFEST.md) for full dependency notices.
