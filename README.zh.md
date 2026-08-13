# DBC Workbench

简体中文 | [English](README.md)

## 项目来源

DBC Workbench 基于 [ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc) 开发，并在仓库中按上游 MIT 许可证保留和使用部分源码。

- 上游项目：[ArchieWoo/EasyDbc](https://github.com/ArchieWoo/EasyDbc)
- 上游版权：`Copyright (c) 2021 Wu Qi`
- 本项目定位：面向 Windows 的独立 DBC 桌面工具和 CLI，不是 EasyDbc 上游官方产品，也不由上游项目维护或背书。

DBC Workbench 在上游解析、生成和 Excel 能力的基础上，增加了从零编辑 DBC、手工帧解码、DRC、版本对比、C 代码生成、矩阵导出、合并、编码转换、安装器和发布验收流程。完整第三方声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

DBC Workbench 只处理本机文件。它不连接 CAN 硬件，也不发送或接收实时 CAN 帧。原始帧解码只处理用户手工输入的 CAN ID 和十六进制载荷。`gen-c` 只生成 C 源码，不编译、不烧录，也不控制 ECU。Diff 和 DRC 结果仅作为工程辅助信息，不构成车辆、安全、协议或标准认证。

## Windows 安装

发布包采用 self-contained `win-x64` 形式，不要求用户另行安装 .NET 运行时。

1. 从 Release 附件下载 `DBC-Workbench-Setup-x64.exe`。
2. 运行安装程序并按向导完成安装。
3. 从开始菜单或安装后的快捷方式启动 **DBC Workbench**。

当前安装包未进行代码签名，Windows SmartScreen 可能显示“未知发布者”。继续运行前，请使用下方 SHA-256 校验安装包。当前安装包已在独立目录完成真实安装，已启动安装后的 GUI 和 CLI，并已验证卸载会删除程序文件，同时保留用户自行创建的 `.dbc` 和 `.xlsx` sentinel 文件。

## 快速开始

下面用一个完整例子说明如何从零创建报文和信号，再用手工 CAN 帧验证解码结果。所有步骤都在本机离线完成。

### 1. 新建 DBC 和报文

1. 启动 DBC Workbench，进入左侧 **DBC 编辑**。
2. 点击 **新建**。新文档默认包含节点 `ECU`。
3. 在 **新增报文** 页签填写：
   - 报文名称：`VehicleStatus`
   - CAN ID：`0x100`
   - DLC：`8`
   - 扩展帧：不勾选
   - 发送节点：`ECU`
4. 点击 **新增报文**。

发送节点必须已经在 DBC 中声明，因此这个从零示例使用新文档自带的 `ECU` 节点。

### 2. 给报文新增信号

1. 在左侧报文列表选择 `VehicleStatus`。
2. 切换到 **新增信号** 页签。
3. 填写以下参数：
   - 信号名称：`VehicleSpeed`
   - 起始位：`0`
   - 位长：`16`
   - 字节序：`Intel`
   - 数据类型：`Unsigned`
   - Factor：`0.01`
   - Offset：`0`
   - 最小值：`0`
   - 最大值：`655.35`
   - 单位：`km/h`
   - 接收节点：`ECU`
   - 多路复用：留空
4. 点击 **新增信号**，确认信号出现在中央信号表格中。

![DBC Workbench 中刚新增完成的 VehicleStatus 报文和 VehicleSpeed 信号](docs/images/dbc-workbench-editor.png)

5. 点击 **保存 DBC**，选择目标路径；建议保存后再用 **打开** 重新读取一次，确认文件可以正常回读。上图特意保留了新增信号后、执行保存和回读前的界面状态。

### 3. 输入 CAN ID 和十六进制数据解码

1. 进入左侧 **原始帧解码**。当前编辑中的 DBC 会直接用于解码，也可以点击 **打开 DBC** 载入其他文件。
2. 输入 CAN ID：`0x100`。
3. 保持 **扩展帧** 不勾选。
4. 输入 DATA：

   ```text
   10 27 00 00 00 00 00 00
   ```

5. 点击 **解码**。`VehicleSpeed` 应显示 Raw `10000`、物理值 `100`、单位 `km/h`。

![DBC Workbench 手工原始帧解码结果](docs/images/dbc-workbench-decoder.png)

Intel 16 位原始值为 `0x2710 = 10000`，再按 `10000 x 0.01 + 0` 得到 `100 km/h`。输入字节数必须与报文 DLC 一致，标准帧/扩展帧选择也必须与 DBC 定义一致。该页面只解码手工输入的数据，不连接 CAN 硬件。

## 其他桌面工作流

- **版本对比**：选择旧版和新版 DBC，执行分析后可查看兼容、破坏性、新增、删除、修改和疑似重命名定义，并导出 Markdown/Excel 报告。
- **DBC 体检**：选择 DBC 后检查位重叠、布局越界、重复定义、悬空节点、可疑值和损坏注释；存在 Error 时应先修复再发布。
- **生成 C**：选择 DBC，按需启用物理值函数，预览后保存 pack/unpack C 代码。
- **矩阵导出**：导出全局报文/信号矩阵，或选择节点后导出该节点的 Tx/Rx 视角。
- **文件转换**：进入 **文件转换** 后，选择源文件；工具会自动建议同目录、带 `-converted` 后缀的目标路径，也可以通过 **另存为** 修改。路径合法且互不相同时转换按钮才会启用。转换过程与 DBC 编辑器完全独立，不会替换当前文档，也不会询问是否放弃未保存修改。只有 `Excel -> DBC` 成功后，用户主动点击 **在编辑器中打开** 才会切换当前文档。
- **DBC 合并**：按目标优先级添加至少两个 DBC，先执行冲突分析。阻塞冲突禁止合并；非阻塞冲突必须明确确认。源文件在分析后若发生外部修改，工具会重新读取并重新分析，摘要变化时必须再次确认。
- **编码转换**：读取一份 DBC，在保持 CAN ID、报文、信号、位定义和物理参数不变的前提下，另存为 UTF-8、GB18030、GBK 等目标字符编码。源路径和目标路径不能相同；工具会严格回读并验证输出。目标编码无法表示某个字符时会拒绝转换，不会用 `?` 静默替换。

## 桌面应用

Windows 应用左侧提供以下 9 个纯离线入口：

1. **DBC 编辑**：新建、打开、编辑、校验并保存报文和信号。
2. **原始帧解码**：使用当前 DBC 解码用户手工输入的 CAN ID 和十六进制载荷。
3. **版本对比**：比较两份 DBC，查看兼容、破坏性、新增、删除、修改和疑似重命名定义。
4. **DBC 体检（DRC）**：检查位重叠、布局越界、重复定义、悬空节点、可疑值和损坏注释。
5. **生成 C**：预览并保存 pack/unpack C 代码，可选生成物理值转换函数。
6. **矩阵导出**：预览并保存全局矩阵或指定节点的 Tx/Rx 视角。
7. **文件转换**：执行独立的 `DBC -> Excel` 或 `Excel -> DBC` 文件转换，不读写当前编辑工作区。
8. **DBC 合并**：明确输入顺序，分析阻塞和非阻塞冲突，并在需要时经用户确认后把合并结果载入编辑器。
9. **编码转换**：将 DBC 转换为受支持的目标编码，并在替换结果前执行严格解析验证。

### 文件转换步骤

1. 进入左侧 **文件转换**。
2. `DBC -> Excel`：选择源 `.dbc` 后确认自动建议的目标 `.xlsx`，或点击 **另存为** 修改，随后点击 **DBC 转 Excel**。
3. `Excel -> DBC`：选择由 DBC Workbench 导出的编辑工作簿，确认自动建议的目标 `.dbc`，再选择输出编码并点击 **Excel 转 DBC**。GUI 默认选择 **GBK（Vector CANdb++ 3.1 / 中文 Windows，推荐）**；需要保持来源编码时可改选 **自动**。
4. 查看输出路径、报文数、信号数和 DRC 统计。生成的 Excel 会自动调整列宽，长注释和值表会限制最大宽度并换行。
5. 需要继续编辑生成的 DBC 时，再点击 **在编辑器中打开**。当前编辑器有未保存修改时，此时才会出现放弃修改确认。

版本对比导出的 XLSX 是报告，不是 DBC 编辑工作簿，不能转换回 DBC；选择错误时界面会给出中文提示。转换失败不会用半成品覆盖已有目标文件。空 DBC 和“已有报文、暂时没有信号”的编辑状态也支持 Excel 往返。

Excel 编辑工作簿中的 `GenMsgCycleTime` 以非负整数毫秒表示。FLOAT 类型但值为整数（例如 `100.0`）可以导出并回导为 `100`；带小数的周期（例如 `12.5`）会在导出前明确拒绝，不会静默四舍五入，也不会覆盖已有目标文件。

DBC Workbench 导出 Excel 时会在隐藏的可信元数据中记录检测到的源 DBC 编码。选择 **自动** 时会恢复该记录；显式选择 UTF-8、GB18030 或 GBK 会覆盖元数据。旧工作簿如果没有来源编码记录且包含中文等非 ASCII 文本，工具不会再静默猜成 UTF-8，而会要求明确选择编码。对 Vector CANdb++ 3.1 和中文 Windows，使用默认的 **GBK**；只有确认目标工具支持 UTF-8 时才选择 UTF-8。

## 命令行工具

公开命令名为 `dbc-workbench`，提供 8 个子命令：

安装包内提供 `cli\dbc-workbench.cmd`，将公开命令名转发到物理产物
`DbcWorkbench.Cli.exe`。可在安装目录中直接运行，也可以自行把该 `cli` 目录加入命令搜索路径。

安装后可在 PowerShell 中进入 CLI 目录并查看帮助：

```powershell
Set-Location "$env:LOCALAPPDATA\Programs\DBC Workbench\cli"
.\dbc-workbench.cmd --help
```

常用命令示例：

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

| 命令 | 用途 | 用法 |
| --- | --- | --- |
| `diff` | 对比两个 DBC 版本，可输出 Markdown 和 Excel 报告。 | `dbc-workbench diff <旧.dbc> <新.dbc> [--md 报告.md] [--xlsx 报告.xlsx] [--no-expand]` |
| `check` | 执行纯离线 DRC，可输出 Markdown 报告。 | `dbc-workbench check <文件.dbc> [--md 报告.md]` |
| `gen-c` | 生成含 pack/unpack 和可选物理值转换的 C 头文件。 | `dbc-workbench gen-c <文件.dbc> [--out 目录] [--no-phys]` |
| `export` | 导出矩阵总览或指定节点的 Tx/Rx Markdown 视图。 | `dbc-workbench export <文件.dbc> [--md 报告.md] [--node 节点名]` |
| `excel-import` | 导入 Excel 工作簿，并按自动恢复或显式选择的编码写出经过验证的 DBC。 | `dbc-workbench excel-import <输入.xlsx> --out <输出.dbc> [--encoding auto\|UTF_8\|UTF-8\|GB18030\|GBK]` |
| `excel-export` | 将 DBC 导出为 Excel 工作簿。 | `dbc-workbench excel-export <输入.dbc> --out <输出.xlsx>` |
| `merge` | 按明确的输入顺序分析并合并两份或更多 DBC。 | `dbc-workbench merge <a.dbc> <b.dbc> [...] --out <merged.dbc>` |
| `convert` | 将 DBC 转换为受支持的目标编码并验证输出。 | `dbc-workbench convert <输入.dbc> --encoding <名称> --out <输出.dbc>` |

退出码：`0` 表示成功或没有破坏性结果，`2` 表示发现破坏性变更或 DRC Error，`1` 表示参数或运行错误。为保持兼容，直接传入两个 DBC 路径而不写子命令时仍按 `diff` 执行。

`excel-import` 的 `--encoding` 默认值是 `auto`：优先恢复 `excel-export` 写入工作簿的源 DBC 编码。旧工作簿没有编码元数据但包含非 ASCII 文本时，命令会拒绝猜测并要求显式选择 `GBK` 或 `UTF-8`；纯 ASCII 工作簿仍可自动输出无 BOM UTF-8。`UTF_8` 与 `UTF-8` 是等价别名。显式选择 `UTF-8`、`GB18030` 或 `GBK` 会覆盖工作簿元数据，成功信息会报告实际写出的编码。

源码构建后可直接调用可执行文件：

```powershell
& .\src\DbcWorkbench.Cli\bin\Release\net8.0\DbcWorkbench.Cli.exe --help
```

## 从源码构建与测试

环境要求：

- Windows 和 PowerShell。
- .NET 8 SDK。如果 SDK 不在 `PATH`，通过 `-DotnetPath` 传入路径，或设置 `DBC_WORKBENCH_DOTNET`。
- Release smoke 会实际编译生成的 C 代码，因此需要 GCC；必要时通过 `-GccPath` 或 `DBC_WORKBENCH_GCC` 指定。
- 打包安装程序需要 Inno Setup 6。

在仓库根目录运行以下命令。测试脚本会先构建，然后串行执行 Core/CLI 测试和 WPF 测试；GUI 测试共享 WPF `Application` 生命周期，不能并发运行。

```powershell
& .\scripts\build.ps1 -Configuration Release
& .\scripts\test.ps1 -Configuration Release
& .\scripts\smoke.ps1 -Configuration Release
```

需要针对性排查时，可直接使用解决方案和测试项目：

```powershell
& dotnet build .\DBCWorkbench.sln -c Release -m:1
& dotnet test .\tests\DbcWorkbench.Core.Tests\DbcWorkbench.Core.Tests.csproj -c Release -m:1
& dotnet test .\tests\DbcWorkbench.App.Tests\DbcWorkbench.App.Tests.csproj -c Release -m:1
```

## 创建发布包

发布流程会把 GUI 和 CLI 发布为 self-contained `win-x64` 应用，执行 Release smoke，然后调用 Inno Setup：

```powershell
& .\scripts\package.ps1
```

预期安装包输出为：

```text
artifacts\installer\DBC-Workbench-Setup-x64.exe
```

当前已验收安装包：

```text
大小：   87,593,330 bytes
SHA-256: A0D16F9BD6B19003913F2485D7D1CB159A8E3EE46AA5A3D8C3B457C8B13A8CC0
```

## 当前验证状态

当前已验证基线为：

- Release 构建：**0 个警告，0 个错误**。
- Core 和 CLI 测试：**355 项通过**。
- GUI 测试：**58 项通过**。
- 真实 GB18030 DBC 样本的 Excel 往返：**通过**，自动检测并恢复来源编码；源文件和回转文件的报文、信号及 Vector 独立信号容器数量一致，代表中文完整、`U+FFFD=0`，DRC 为 Error 0 / Warning 0。测试样本不随仓库分发。
- Release smoke：**通过**，覆盖 CLI 工作流、生成 C 的严格 GCC 编译，以及 GUI 启动和标题检查。
- self-contained 隔离验证：**通过**，已将发布后的 GUI 和 CLI 整树复制到独立临时目录并启动验证。
- 安装器验收：**通过**，覆盖安装、安装后 GUI/CLI 启动、卸载，以及用户 `.dbc` 和 `.xlsx` sentinel 文件保留。
- Release 发布仅保留英文根资源和简体中文 `zh-Hans` 卫星资源，不携带 PDB；发布目录为 478 个文件、251.01 MiB。

安装包仍未签名。上述结果不能证明代码签名信任、硬件兼容性或生产资格。
另使用实际工作簿生成 GBK DBC，严格 GBK 解码、中文内容和模型检查通过，并已在 Vector CANdb++ 3.1.30 SP6 中实际打开确认中文正常显示。实际工程样本不随仓库分发。

## 仓库结构

```text
src/DbcWorkbench.Core/          产品自有的纯离线处理核心
src/DbcWorkbench.Cli/           命令行应用
src/DbcWorkbench.App/           WPF 桌面应用
src/Upstream/EasyDbc/           按 MIT 许可证保留的 EasyDbc 上游源码
tests/DbcWorkbench.Core.Tests/  Core 和 CLI 测试
tests/DbcWorkbench.App.Tests/   WPF 应用测试
scripts/                        构建、测试、smoke 和打包入口
installer/                      Inno Setup 定义
licenses/                       锁定依赖清单与随安装包分发的许可证正文
```

只有 vendored 上游项目保留 `EasyDbc.*` 命名空间；产品自有代码使用 `DbcWorkbench.Core`、`DbcWorkbench.Cli` 和 `DbcWorkbench.App`。

## 许可证与第三方声明

本仓库按 [MIT License](LICENSE) 发布。仓库中的 EasyDbc 上游源码保留原版权和 MIT 许可证。vendored 源码与 NuGet 依赖的声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)；锁定包清单和随安装包分发的许可证正文位于 [licenses](licenses/PACKAGE-MANIFEST.md)，并已纳入安装器。
