# DBC Workbench

[简体中文](README.zh.md) | English

## Project Origin

DBC Workbench is based on [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc) and retains selected upstream source under the upstream MIT License.

- Upstream project: [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)
- Upstream copyright: `Copyright (c) 2021 Wu Qi`
- Project status: an independent Windows DBC desktop application and CLI. It is not an official EasyDbc product and is not maintained or endorsed by the upstream project.

On top of the upstream parsing, generation, and Excel capabilities, DBC Workbench adds from-scratch DBC editing, manual-frame decoding, DRC, semantic comparison, C generation, matrix export, merge and encoding workflows, an installer, and release acceptance checks. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for the complete third-party notices.

DBC Workbench operates entirely on local files. It does not connect to CAN hardware and does not transmit or receive live CAN frames. Raw-frame decoding uses a CAN ID and hexadecimal payload entered manually by the user. `gen-c` generates C source code only; it does not build, flash, or control an ECU. Diff and DRC results are engineering aids, not vehicle, safety, protocol, or standards certification.

## Install On Windows

The release package is a self-contained `win-x64` build. A separate .NET runtime installation is not required.

1. Download `DBC-Workbench-Setup-x64.exe` from the release assets.
2. Run the installer and follow the setup wizard.
3. Start **DBC Workbench** from the Start menu or the installed shortcut.

The installer is currently unsigned. Windows SmartScreen may identify the publisher as unknown. Verify the installer against the SHA-256 value below before choosing to run it. The current package has been installed into an isolated directory, both the installed GUI and CLI have been started, and the uninstaller has been verified to remove product files while preserving user-created `.dbc` and `.xlsx` sentinel files.

## Quick Start

This end-to-end example creates a message and signal from scratch, then verifies them with a manually entered CAN frame. Every step is offline and local.

### 1. Create a DBC and message

1. Start DBC Workbench and open **DBC 编辑** in the left navigation.
2. Click **新建**. A new document includes the `ECU` node by default.
3. On the **新增报文** tab, enter:
   - Message name: `VehicleStatus`
   - CAN ID: `0x100`
   - DLC: `8`
   - Extended frame: clear
   - Transmitter: `ECU`
4. Click **新增报文**.

The transmitter must already be declared in the DBC, so this from-scratch example uses the default `ECU` node.

### 2. Add a signal to the message

1. Select `VehicleStatus` in the message list.
2. Open the **新增信号** tab.
3. Enter these values:
   - Signal name: `VehicleSpeed`
   - Start bit: `0`
   - Length: `16`
   - Byte order: `Intel`
   - Value type: `Unsigned`
   - Factor: `0.01`
   - Offset: `0`
   - Minimum: `0`
   - Maximum: `655.35`
   - Unit: `km/h`
   - Receiver: `ECU`
   - Multiplexing: leave empty
4. Click **新增信号** and confirm that the signal appears in the center grid.

![VehicleStatus and VehicleSpeed immediately after being added in DBC Workbench](docs/images/dbc-workbench-editor.png)

5. Click **保存 DBC** and choose a target path. Reopen the saved file with **打开** to confirm a successful round trip. The screenshot above intentionally shows the state immediately after adding the signal, before this save-and-reopen step.

### 3. Decode a CAN ID and hexadecimal payload

1. Open **原始帧解码** in the left navigation. It uses the current document, or you can load another file with **打开 DBC**.
2. Enter CAN ID `0x100`.
3. Keep **扩展帧** clear.
4. Enter this DATA payload:

   ```text
   10 27 00 00 00 00 00 00
   ```

5. Click **解码**. `VehicleSpeed` should show Raw `10000`, physical value `100`, and unit `km/h`.

![Manual raw-frame decoding in DBC Workbench](docs/images/dbc-workbench-decoder.png)

The Intel 16-bit raw value is `0x2710 = 10000`; applying `10000 x 0.01 + 0` produces `100 km/h`. The byte count must match the message DLC, and the standard/extended frame choice must match the DBC definition. This workflow decodes manual input only and does not connect to CAN hardware.

## Other Desktop Workflows

- **Version comparison**: select old and new DBC files, analyze compatible and breaking changes, additions, removals, modifications, and likely renames, then export Markdown or Excel reports.
- **DBC health check**: inspect bit overlap, out-of-bounds layouts, duplicate definitions, dangling nodes, suspicious values, and damaged comments. Resolve Errors before release.
- **C generation**: select a DBC, optionally include physical-value helpers, preview, and save the generated pack/unpack C code.
- **Matrix export**: export the complete message/signal matrix or a selected node's Tx/Rx view.
- **File conversion**: open **文件转换** and select a source. The application suggests a non-destructive target beside it using a `-converted` suffix; **另存为** can change that path. Conversion buttons are enabled only for valid, distinct source and target paths. Conversion is isolated from the DBC editor: it does not replace the current document or prompt to discard unsaved edits. Only an explicit click on **在编辑器中打开** after a successful `Excel -> DBC` conversion changes the editor document.
- **DBC merge**: add at least two files in the intended precedence order and analyze conflicts first. Blocking conflicts prevent execution; non-blocking conflicts require explicit confirmation. If a source changes externally after analysis, the application reloads and re-analyzes it, and a changed summary must be reviewed again.
- **Encoding conversion**: read one DBC and save the same CAN IDs, messages, signals, bit definitions, and physical parameters using a different text encoding such as UTF-8, GB18030, or GBK. Source and target paths must differ. Output is strictly read back and validated; conversion is rejected rather than replacing unrepresentable characters with `?`.

## Desktop Application

The Windows application exposes these nine offline navigation entries:

1. **DBC editing** -- create, open, edit, validate, and save messages and signals.
2. **Raw-frame decoding** -- decode a manually entered CAN ID and hexadecimal payload with the current DBC.
3. **Version comparison** -- compare two DBC files and inspect compatible, breaking, added, removed, modified, and likely renamed definitions.
4. **DBC health check (DRC)** -- detect bit overlap, out-of-bounds layouts, duplicates, dangling nodes, suspicious values, and damaged comments.
5. **C generation** -- preview and save C pack/unpack code with optional physical-value conversion.
6. **Matrix export** -- preview and save the complete matrix or a selected node's Tx/Rx view.
7. **File conversion** -- run isolated `DBC -> Excel` or `Excel -> DBC` file conversion without reading or modifying the editor workspace.
8. **DBC merge** -- order input files, analyze blocking and non-blocking conflicts, and load the merged result into the editor after any required confirmation.
9. **Encoding conversion** -- convert a DBC to a supported target encoding and strictly validate the result before replacement.

### File Conversion Steps

1. Open **文件转换** in the left navigation.
2. For `DBC -> Excel`, choose a source `.dbc`, review the suggested target `.xlsx` or change it with **另存为**, and click **DBC 转 Excel**.
3. For `Excel -> DBC`, choose an editable workbook exported by DBC Workbench, review the suggested target `.dbc`, select an output encoding, and click **Excel 转 DBC**. The GUI defaults to **GBK (recommended for Vector CANdb++ 3.1 on Chinese Windows)**. Select **自动** when the recorded source encoding should be restored instead.
4. Review the output path, message count, signal count, and DRC summary. Generated workbooks auto-fit columns; long comments and value tables use bounded widths with wrapping.
5. To continue editing the generated DBC, click **在编辑器中打开**. This is the only point where unsaved editor changes require confirmation.

An XLSX version-comparison report is not an editable DBC workbook and cannot be converted back to DBC; the application reports this mistake in Chinese. Failed conversions preserve any existing target instead of publishing a partial file. Empty DBC files and messages that do not yet contain signals are also supported by the Excel round trip.

Editable Excel workbooks represent `GenMsgCycleTime` as non-negative integer milliseconds. A FLOAT property with an integral value such as `100.0` exports and imports as `100`. A fractional cycle such as `12.5` is rejected before export instead of being silently rounded, and any existing target remains unchanged.

DBC Workbench records the detected source DBC encoding in trusted hidden metadata when exporting Excel. Selecting **自动** restores that record; an explicit UTF-8, GB18030, or GBK selection overrides it. If a legacy workbook contains non-ASCII text but has no source-encoding metadata, DBC Workbench refuses to guess instead of silently falling back to UTF-8. Use the GUI default **GBK** for Vector CANdb++ 3.1 on Chinese Windows, and select UTF-8 only when the target tool is known to support it.

## Command-Line Interface

The public command name is `dbc-workbench`. It exposes eight commands:

Installed packages include `cli\dbc-workbench.cmd`, which forwards this public command name to the
physical `DbcWorkbench.Cli.exe` artifact. Run it from the installation directory or add that `cli`
directory to your own command search path.

After installation, open PowerShell in the CLI directory and inspect the help:

```powershell
Set-Location "$env:LOCALAPPDATA\Programs\DBC Workbench\cli"
.\dbc-workbench.cmd --help
```

Common examples:

```powershell
.\dbc-workbench.cmd check .\network.dbc --md .\check-report.md

.\dbc-workbench.cmd diff .\network-old.dbc .\network-new.dbc `
  --md .\diff-report.md `
  --xlsx .\diff-report.xlsx

.\dbc-workbench.cmd gen-c .\network.dbc --out .\generated-c

.\dbc-workbench.cmd export .\network.dbc --md .\matrix.md
.\dbc-workbench.cmd export .\network.dbc --node ECU --md .\ecu-view.md

.\dbc-workbench.cmd excel-export .\network.dbc --out .\network.xlsx
.\dbc-workbench.cmd excel-import .\network.xlsx --out .\imported.dbc --encoding auto
.\dbc-workbench.cmd excel-import .\network.xlsx --out .\imported-utf8.dbc --encoding UTF-8

.\dbc-workbench.cmd merge .\body.dbc .\powertrain.dbc --out .\merged.dbc

.\dbc-workbench.cmd convert .\network.dbc `
  --encoding GB18030 `
  --out .\network-gb18030.dbc
```

| Command | Purpose | Usage |
| --- | --- | --- |
| `diff` | Compare two DBC versions; optionally write Markdown and Excel reports. | `dbc-workbench diff <old.dbc> <new.dbc> [--md report.md] [--xlsx report.xlsx] [--no-expand]` |
| `check` | Run the offline DRC and optionally write a Markdown report. | `dbc-workbench check <file.dbc> [--md report.md]` |
| `gen-c` | Generate a C header with pack/unpack and optional physical conversions. | `dbc-workbench gen-c <file.dbc> [--out directory] [--no-phys]` |
| `export` | Export a matrix overview or one node's Tx/Rx view as Markdown. | `dbc-workbench export <file.dbc> [--md report.md] [--node name]` |
| `excel-import` | Import an Excel workbook and write a validated DBC using the restored or explicitly selected encoding. | `dbc-workbench excel-import <input.xlsx> --out <output.dbc> [--encoding auto\|UTF_8\|UTF-8\|GB18030\|GBK]` |
| `excel-export` | Export a DBC to an Excel workbook. | `dbc-workbench excel-export <input.dbc> --out <output.xlsx>` |
| `merge` | Analyze and merge two or more DBC files in explicit input order. | `dbc-workbench merge <a.dbc> <b.dbc> [...] --out <merged.dbc>` |
| `convert` | Convert a DBC to a supported target encoding and validate the output. | `dbc-workbench convert <input.dbc> --encoding <name> --out <output.dbc>` |

Exit codes are `0` for success/no breaking result, `2` for breaking changes or DRC errors, and `1` for invalid arguments or runtime failures. Passing two DBC paths without a subcommand remains compatible with `diff`.

For `excel-import`, `--encoding` defaults to `auto` and restores the source DBC encoding recorded by `excel-export`. If a legacy workbook has non-ASCII text but no encoding metadata, the command refuses to guess and requires an explicit `GBK` or `UTF-8` selection; ASCII-only legacy workbooks still use BOM-less UTF-8 automatically. `UTF_8` and `UTF-8` are equivalent aliases. An explicit `UTF-8`, `GB18030`, or `GBK` choice overrides workbook metadata, and the success message reports the encoding actually written.

From a source build, the executable can be invoked directly:

```powershell
& .\src\DbcWorkbench.Cli\bin\Release\net8.0\DbcWorkbench.Cli.exe --help
```

## Build And Test From Source

Requirements:

- Windows and PowerShell.
- .NET 8 SDK. Pass `-DotnetPath` or set `DBC_WORKBENCH_DOTNET` when it is not available on `PATH`.
- GCC for the release smoke test's generated-C compilation. Pass `-GccPath` or set `DBC_WORKBENCH_GCC` when necessary.
- Inno Setup 6 for installer packaging.

Run these commands from the repository root. The test script builds first, then runs Core/CLI tests and WPF tests serially because the GUI tests share a WPF `Application` lifecycle.

```powershell
& .\scripts\build.ps1 -Configuration Release
& .\scripts\test.ps1 -Configuration Release
& .\scripts\smoke.ps1 -Configuration Release
```

For focused diagnosis, use the repository solution and test projects directly:

```powershell
& dotnet build .\DBCWorkbench.sln -c Release -m:1
& dotnet test .\tests\DbcWorkbench.Core.Tests\DbcWorkbench.Core.Tests.csproj -c Release -m:1
& dotnet test .\tests\DbcWorkbench.App.Tests\DbcWorkbench.App.Tests.csproj -c Release -m:1
```

## Create A Release Package

The release workflow publishes the GUI and CLI as self-contained `win-x64` applications, runs the release smoke checks, and then invokes Inno Setup:

```powershell
& .\scripts\package.ps1
```

The expected installer output is:

```text
artifacts\installer\DBC-Workbench-Setup-x64.exe
```

Current validated package:

```text
Size:    87,593,330 bytes
SHA-256: A0D16F9BD6B19003913F2485D7D1CB159A8E3EE46AA5A3D8C3B457C8B13A8CC0
```

## Current Verification Status

The current verified baseline is:

- Release build: **0 warnings, 0 errors**.
- Core and CLI tests: **355 passed**.
- GUI tests: **58 passed**.
- Excel round trip with a real-world GB18030 DBC: **passed**; the source encoding was detected and restored automatically. Message, signal, and Vector independent-signal-container counts match between the source and regenerated files; representative Chinese text is intact, `U+FFFD=0`, and DRC is Error 0 / Warning 0. The test sample is not distributed with the repository.
- Release smoke workflow: **passed**, including CLI workflows, strict GCC compilation of generated C, and GUI startup/title checks.
- Self-contained isolation: **passed** for the published GUI and CLI copied to an independent temporary directory.
- Installer acceptance: **passed** for installation, installed GUI/CLI startup, uninstall, and preservation of user-created `.dbc` and `.xlsx` sentinel files.
- Release publishing retains only the English root resources and Simplified Chinese `zh-Hans` satellite resources and contains no PDB files; the publish tree contains 478 files and is 251.01 MiB.

The package remains unsigned. These results do not prove code-signing trust, hardware compatibility, or production qualification.
An additional GBK DBC generated from the real workbook passed strict GBK decoding, Chinese-content, and model checks, and was opened in Vector CANdb++ 3.1.30 SP6 with Chinese text displayed correctly. Real project samples are not distributed with the repository.

## Repository Layout

```text
src/DbcWorkbench.Core/          Product-owned offline processing core
src/DbcWorkbench.Cli/           Command-line application
src/DbcWorkbench.App/           WPF desktop application
src/Upstream/EasyDbc/           Vendored EasyDbc source under MIT
tests/DbcWorkbench.Core.Tests/  Core and CLI tests
tests/DbcWorkbench.App.Tests/   WPF application tests
scripts/                        Build, test, smoke, and packaging entry points
installer/                      Inno Setup definition
licenses/                       Locked dependency manifest and distributed license texts
```

Only the vendored upstream project retains `EasyDbc.*` namespaces. Product-owned code uses `DbcWorkbench.Core`, `DbcWorkbench.Cli`, and `DbcWorkbench.App`.

## License And Notices

The repository is distributed under the [MIT License](LICENSE). The vendored EasyDbc source retains its upstream copyright and MIT license. NuGet and vendored dependency notices are documented in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md); the locked package list and distributed license texts are under [licenses](licenses/PACKAGE-MANIFEST.md) and are included in the installer.
