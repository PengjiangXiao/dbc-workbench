# DBC Workbench

[简体中文](README.zh.md) | English

An offline-first Windows desktop application (WPF / .NET 8) and CLI (`dbc-workbench`) for automotive CAN / CAN FD / J1939 DBC engineering—covering full-cycle editing, interactive bit-layout visualization, reverse frame encoding, ISO 11898 bus-load & ECU topology analysis, offline `.blf`/`.asc`/`.csv` log replay, OEM Excel matrix templates, semantic diffing, DRC health checks, and ECU-scoped C11 code generation.

## Project Origin

DBC Workbench is based on [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc) and retains selected upstream source under the upstream MIT License.

- Upstream project: [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)
- Upstream copyright: `Copyright (c) 2021 Wu Qi`
- Project status: an independent Windows DBC desktop application and CLI. It is not an official EasyDbc product and is not maintained or endorsed by the upstream project.

On top of the upstream parsing, generation, and Excel capabilities, DBC Workbench v2.0 adds from-scratch and advanced DBC editing (`SIG_GROUP_`, `BO_TX_BU_`, `BA_DEF_`/`BA_`, `VAL_`, J1939 PGN decoding), 50-step Undo/Redo, an interactive 8×8 / 64×8 bit-layout matrix, manual decode & reverse frame encoding, ISO 11898 CAN/CAN FD bus load & ECU topology, offline Vector `.blf`/`.asc`/`.csv` log replay with multi-signal waveform plotting, OEM Excel matrix mapping templates, ECU-scoped C11 codegen, semantic diffing, DRC health checks, encoding conversion, a dual-theme Fluent Precision UI, and a Windows installer. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for complete third-party notices.

DBC Workbench operates entirely on local files. It does not connect to CAN hardware and does not transmit or receive live CAN frames. Raw-frame decoding, reverse encoding, and log replay operate on user-entered payloads or offline log files. `gen-c` generates C11 source code only; it does not build, flash, or control an ECU. Diff, DRC, and bus-load results are engineering aids, not vehicle, safety, protocol, or standards certification.

## What's New in v2.0.0

- **Fluent Precision Dual-Theme UI**: **Daylight Slate** (Light) & **Obsidian Dark** (Dark, synced with Win32 DWM title bar), 4-group collapsible navigation (showing icon + short Chinese label when collapsed), `Ctrl+K` global quick search across pages/messages/IDs/PGNs/signals, and live workspace DRC status pill.
- **Golden Sample Pack (`samples/`)**: 5 ready-to-open industrial DBC files (Classic EV Powertrain, CAN FD 64B ADAS, J1939 Heavy Truck, Diff v2, and DRC Conflict Playground) plus 2 EV drive-cycle CAN logs (`.asc` & `.csv`).
- **Interactive 8×8 / 64×8 Bit-Layout Matrix & Reverse Encoder**: Visualizes Intel/Motorola signal layout, non-mutually-exclusive bit overlaps, mux branch filtering, compact 64-byte row density, click-to-fill start bit, and physical/enum-to-Hex reverse frame encoding.
- **Bus Load Analyzer & Interactive ECU Topology**: Calculates nominal & worst-case bit-stuffing load for Classic CAN and CAN FD (ISO 11898-1), average bit utilization, and interactive Bezier ECU communication topology with zoom/pan.
- **Offline `.blf` / `.asc` / `.csv` Log Replay & Waveform Plot**: Pure .NET 8 binary Vector `.blf` parser (including zlib `LOG_CONTAINER` decompression, CAN, and CAN FD 64B frames) with 6-signal normalized overlay, crosshair readout, X-axis zoom/pan, min-max bucket decimation, and CSV export.
- **Enterprise DBC & Excel Workflows**: Full `SIG_GROUP_`, `BO_TX_BU_` (lossless round-trip), and `Global/Node/Message/Signal` `BA_DEF_`/`BA_` custom property editing; live J1939 `Priority / PGN / DA / SA` decoding; ECU-scoped C11 generation (`--node`, `--enums`, `--init`, `--e2e`); and customizable OEM Excel matrix JSON mapping templates.

![DBC Workbench Editor — Daylight Slate Light Theme](docs/images/dbc-workbench-editor.png)

![DBC Workbench Editor — Obsidian Dark Theme](docs/images/dbc-workbench-editor-dark.png)

## Install On Windows

The release package is a self-contained `win-x64` build. A separate .NET runtime installation is not required.

1. Download `DBC-Workbench-Setup-x64.exe` from the [Releases](https://github.com/PengjiangXiao/dbc-workbench/releases) page.
2. Run the installer and follow the setup wizard.
3. Start **DBC Workbench** from the Start menu or desktop shortcut.

The installer is currently unsigned. Windows SmartScreen may identify the publisher as unknown. Verify the installer against the SHA-256 value below before running it:

```text
File:    DBC-Workbench-Setup-x64.exe
Version: 2.0.0
Size:    87,837,061 bytes
SHA-256: 21AD5D303339EC3A21C5AD3369AFF13A36667020DE86921D3B0E9301E5508D3C
```

## Quick Start

### Option A: Explore Immediately with Built-In Samples (No DBC Required)

1. Open **DBC 编辑** (`DBC Editor`), choose an entry from the sample selector in the toolbar (e.g., `新能源动力网 (经典 CAN)` or `ADAS CAN FD 64B`), and click **加载示例**.
2. Inspect the `8×8` / `64×8` bit layout, switch to **总线与拓扑** to inspect bus load & ECU communication links, or open **日志回放** and click **加载示例日志** + **开始解码** to plot signals offline.
3. Press **`Ctrl+K`** anywhere to jump directly to any message, CAN ID, J1939 PGN, signal, or tool page.

### Option B: Create & Verify a Message from Scratch

1. Click **新建** (a new document includes node `ECU` by default).
2. On the **报文** tab, enter `VehicleStatus`, `0x100`, DLC `8`, Transmitter `ECU`, then click **新增报文**.
3. On the **信号** tab, enter `VehicleSpeed` (`StartBit=0`, `Length=16`, `Intel`, `Unsigned`, `Factor=0.01`, `Maximum=655.35`, `Unit=km/h`), then click **新增信号**.
4. Switch to **原始帧解码**, enter `0x100` and `10 27 00 00 00 00 00 00`, and click **解码** -> `VehicleSpeed` decodes to `100 km/h`, or test the **反向组帧** tab to generate Hex from physical values.

![Reverse Frame Encoder & Bit Layout](docs/images/dbc-workbench-decoder.png)

![Bus Load & Interactive ECU Topology](docs/images/dbc-workbench-analysis.png)

![Offline CAN Log Replay & Multi-Signal Waveform](docs/images/dbc-workbench-logreplay.png)

![Ctrl+K Global Quick Search Overlay](docs/images/dbc-workbench-quicksearch.png)

## Desktop Application Workflows

The Windows application exposes 11 offline navigation entries grouped into 4 sections (with collapsible short-label rail mode):

| Group | Entry | Purpose |
| --- | --- | --- |
| **工作台** | **DBC 编辑** | Full message/signal/node/value-table/property/`SIG_GROUP_`/`BO_TX_BU_` CRUD, 50-step Undo/Redo, J1939 PGN badge, interactive bit layout |
| | **原始帧解码** | Manual raw-frame decoding & **反向组帧** physical/enum-to-Hex encoding |
| **评审与交付** | **版本对比** | Semantic diff between baseline & revised DBCs (compatible/breaking/added/removed/modified/renamed) with Markdown & Excel export |
| | **DBC 体检** | Offline DRC (bit overlap, out-of-bounds, duplicates, dangling nodes, suspicious values, damaged comments) |
| | **生成 C** | C11 pack/unpack header preview & save with `--node`, `--enums`, `--init`, and `--e2e` hooks |
| | **矩阵导出** | Global matrix or node-scoped Tx/Rx Markdown export |
| **文件工具箱** | **文件转换** | Isolated `DBC <-> Excel` conversion supporting strict round-trip workbooks & customizable OEM JSON mapping templates |
| | **DBC 合并** | Ordered multi-DBC conflict analysis & merge |
| | **编码转换** | Lossless character encoding conversion (`UTF-8`, `GB18030`, `GBK`, etc.) with strict re-parse validation |
| **分析与回放** | **总线与拓扑** | Classic CAN / CAN FD bus-load analyzer, KPI progress indicators, and interactive ECU topology canvas |
| | **日志回放** | Offline `.blf` / `.asc` / `.csv` decoding, 6-signal normalized waveform plot (zoom/pan/decimation), and CSV export |

## Command-Line Interface

The public command name is `dbc-workbench` (`cli\dbc-workbench.cmd` in installed packages):

```powershell
Set-Location "$env:LOCALAPPDATA\Programs\DBC Workbench\cli"
.\dbc-workbench.cmd --help
```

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

Exit codes: `0` = success / no breaking changes, `2` = breaking diff or DRC Error, `1` = argument or runtime error.

## Build, Test & Package From Source

Requirements:
- Windows & PowerShell
- .NET 8 SDK (set `DBC_WORKBENCH_DOTNET` or pass `-DotnetPath` if not on `PATH`)
- GCC for strict C11 compilation verification during smoke/unit tests (optional `-GccPath` / `DBC_WORKBENCH_GCC`)
- Inno Setup 6 (`ISCC.exe`) for building the Windows installer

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
- Release smoke (`scripts/smoke.ps1`): **passed (exit code 0)**, including CLI workflows, strict GCC `-std=c11 -Wall -Wextra -Werror` check on generated C, and GUI startup verification.
- Self-contained `win-x64` package (`artifacts\publish\win-x64`): **485 files, 252.02 MiB** (including `samples/` and `cli/`), isolated smoke passed, and compiled to `artifacts\installer\DBC-Workbench-Setup-x64.exe` (**87,837,061 bytes**, SHA-256 `21AD5D303339EC3A21C5AD3369AFF13A36667020DE86921D3B0E9301E5508D3C`).

## Repository Structure

```text
src/DbcWorkbench.Core/          Offline DBC core (editing, decode/encode, bus load, BLF/ASC/CSV replay, OEM Excel, C11 gen)
src/DbcWorkbench.Cli/           CLI tool (dbc-workbench)
src/DbcWorkbench.App/           WPF desktop workbench (Daylight Slate & Obsidian Dark themes)
src/Upstream/EasyDbc/           Vendored EasyDbc upstream source (MIT)
samples/                        Built-in Golden DBC & EV drive-cycle log samples
tests/DbcWorkbench.Core.Tests/  Core & CLI unit tests
tests/DbcWorkbench.App.Tests/   WPF STA UI & theme tests
scripts/                        build, test, smoke, and package scripts
installer/                      Inno Setup definition (DBCWorkbench.iss)
licenses/                       Dependency manifest & third-party license texts
```

## License & Third-Party Notices

Released under the [MIT License](LICENSE). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [licenses/PACKAGE-MANIFEST.md](licenses/PACKAGE-MANIFEST.md) for full upstream and NuGet dependency notices.
