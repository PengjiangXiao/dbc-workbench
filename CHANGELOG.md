# 更新日志 (Changelog)

## v2.0.0 (2026-12-16)

本次版本围绕商用级 DBC 工具对标与离线工程闭环进行了全面升级，涵盖核心引擎增强、行业示例集、企业级协议/文件支持与 **Fluent Precision** 双主题 UI 重构。

### 新增功能

#### 1. 编辑闭环、位布局可视化与反向组帧
- **Golden 行业示例包 (`samples/`)**：内置 5 份典型工程 DBC（经典新能源动力网、CAN FD 64B ADAS、J1939 重卡、版本对比变体、DRC 冲突演示）与 2 份 EV 驾驶循环日志（`.asc` / `.csv`），开箱即可体验全部功能。
- **全量编辑与 50 步撤销重做**：支持报文/信号/节点完整 CRUD 与复制、值表 (`VAL_`) 多行文本编辑、`GenMsgCycleTime` / `VFrameFormat` / `GenSigStartValue` 无损往返编辑，以及 `Ctrl+Z` / `Ctrl+Y` 撤销重做。
- **交互式 `8×8` / `64×8` 位布局矩阵 (`BitLayoutMatrixControl`)**：实时高亮信号字节/位分布与非互斥重叠冲突，支持点击空白位快速填入起始位、复用分支过滤及紧凑/标准行高切换。
- **反向组帧编码器 (`FrameEncoder`)**：支持按物理值或枚举值表快捷选择反向生成 CAN / CAN FD 十六进制载荷，并与 C11 生成代码字节级一致。

#### 2. 总线分析、日志回放与 ECU 级 C11 代码生成
- **经典 CAN / CAN FD 总线负载率与 ECU 通信拓扑 (`BusLoadAnalyzer` / `NetworkTopologyBuilder`)**：按 ISO 11898-1 计算标称与最坏位填充负载率、帧位利用率与总线健康度，提供交互式 ECU 通信拓扑图（点击节点高亮 Tx/Rx 链路，支持滚轮缩放与拖拽平移）。
- **离线 CAN 日志回放与多信号波形 (`CanLogParser` / `BlfLogParser` / `SignalPlotControl`)**：支持 **Vector 二进制 `.blf`**（含 zlib `LOG_CONTAINER` 与 `CAN_MESSAGE` / `CAN_MESSAGE2` / `CAN_FD_MESSAGE` / `CAN_FD_MESSAGE_64`）、`.asc` 与 `.csv` 日志离线解码，支持最多 6 路信号归一化叠加波形、交叉十字读数、时间轴缩放平移、极值保留抽稀与 CSV 导出。
- **ECU 级 C11 代码生成 (`gen-c`)**：新增 `--node <ECU>` 按目标节点裁剪 Tx/Rx、`--enums` 生成 `VAL_` 枚举宏、`--init` 生成初始值结构体函数、`--e2e` 生成 E2E 校验钩子，并已通过 GCC `-std=c11 -Wall -Wextra -Werror` 编译与运行互验。

#### 3. 企业级收口能力
- **高级 DBC 实体编辑与无损往返**：
  - `SIG_GROUP_` 信号组增删改与信号重命名/删除级联更新。
  - `BO_TX_BU_` 附加发送节点编辑、序列化与无损往返校验。
  - 全局 / 节点 / 报文 / 信号四级 `BA_DEF_` / `BA_` 自定义属性查看、新增、编辑与移除。
  - **J1939 29 位 CAN ID 解析 (`J1939IdDecoder`)**：自动解码 `Priority / PGN / DA / SA`。
- **自定义 OEM Excel 通信矩阵映射模板 (`OemExcelMappingTemplate` / `OemExcelImporter`)**：内置标准编辑工作簿（严格往返）、中文 OEM 平铺/合并单元格矩阵、通用英文 S/R 节点矩阵 3 套模板，并支持 JSON 模板导入导出。

#### 4. Fluent Precision 双主题 UI 重构
- **Daylight Slate 浅色 / Obsidian Dark 深色双主题**：统一 `{DynamicResource}` 样式系统，同步 Win32 DWM 原生深色标题栏与 `ToolTip` / `DataGrid` / `ComboBox` / `TabControl` / `ScrollBar` 视觉表现；修复浅色/深色代码预览区对比度。
- **统一 46px 顶部命令栏与 `Ctrl+K` 全局检索**：集成文件与未保存状态点、实时 DRC 状态徽章（点击一键体检当前文档）、深浅主题切换与跨页面/报文/ID/PGN/信号瞬时跳转弹窗。
- **可折叠分组侧边栏**：保留全部 11 个工作流入口并分为 4 组，收起后切换为图标 + 2~3 字简称窄轨，无裁切重叠。

### 验证与分发包记录
- Release 全量编译（`scripts/build.ps1 -Configuration Release`）：**0 警告，0 错误**。
- 自动化测试（`scripts/test.ps1 -Configuration Release`）：`DbcWorkbench.Core.Tests` **383/383 通过**，`DbcWorkbench.App.Tests` **63/63 通过**。
- 端到端冒烟（`scripts/smoke.ps1 -Configuration Release`）：**通过（退出码 0）**。
- GitHub Actions CI（`.github/workflows/ci.yml`）：支持 `ubuntu-latest`（Core/CLI + Linux 发布）与 `windows-latest`（全量构建与测试）。
- 分发产物校验：
  - `DBC-Workbench-Setup-x64.exe`：`87,842,970` bytes · SHA-256 `E0DF984549EF85FDA95923B4771E6DEAFEBC75272863CE98684535CA1C15D3D4`
  - `DBC-Workbench-win-x64-portable.zip`：`118,541,790` bytes · SHA-256 `5C01CE8043F22AFA718303C67C834F5083408BA3921B533EFB0C4EDA7AC5E830`
  - `DBC-Workbench-cli-linux-x64.tar.gz`：`40,685,625` bytes · SHA-256 `63A6E45A5EC91570219141827B52F284FDA7AB0E1E5D4BADD8FD3F731A0898FD`
