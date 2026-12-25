---
type: decision
title: 敏敏子倒计时技术栈决策（WPF 渐进升级优先）
tags: [architecture, stack, wpf, tauri, react, rust]
intent: "记录现行 WPF 生产栈、按 #189 执行的渐进升级路线，以及 Tauri 切片闸门的候选边界。"
---

# 敏敏子倒计时技术栈决策

## 状态

- 状态：#189 WPF 渐进升级批次已全部完成并合入 main；#209 闸门已于 2026-10-09 执行并决定停止全面重写，WPF 保持唯一生产路径。
- 记录日期：2026-10-09（闸门收口后修订）。
- 父级 PRD：[GitHub #189：WPF 渐进式 UI 精致化与现代化（替代全面重写为先）](https://github.com/Baker4real/clock-countdown/issues/189)。
- 现行生产基线：C# / .NET 10 WPF + PowerShell 7。C# 拥有用户界面、Windows 生命周期和 schema v11 设置实现；PowerShell 7 只负责安装、计划任务、验证和办公室发布路径。
- 当前目标栈：在不改变数据、安装和部署合同的前提下维护现行 WPF 基线；#189 渐进升级批次已全部交付，当前没有已批准的替代运行时。
- 闸门结果：#209 已于 2026-10-09 用隔离的 `520 x 390` Tauri 切片完成与 WPF 改版的对比，决定停止全面重写，WPF 保持唯一生产路径；证据见 [架构与语言迁移](架构与语言迁移.md) 与 `docs/evidence/clock-countdown-issue-209-tauri-candidate/`。

这次修订收回了 2026-09-20 文档中把替代栈写成既定路线的表述。Rust 在旧的候选比较中标为“不推荐”，表示它不适合作为当前全量重写的默认路线；保留 Tauri 闸门是为了用一个有界、可回滚的实验验证视觉上限，而不是把 Rust 直接升级为现行宿主。现行解释见 [架构与语言迁移](架构与语言迁移.md) 和 [#189](https://github.com/Baker4real/clock-countdown/issues/189)。

## 约束清单

| 约束 | 现行决定 |
| --- | --- |
| 项目类型 | Windows 桌面倒计时、便签和提醒工具；含主窗口、悬浮窗、提醒中心和系统托盘 |
| 现行生态 | C# / .NET 10 WPF + PowerShell 7；不因视觉批次改写 Windows 运维边界 |
| 闸门生态 | #209 已于 2026-10-09 结案并决定停止 Tauri 2 + React + Rust 全面重写；切片仅作归档证据，WPF 保持唯一生产路径 |
| 目标平台 | Windows 10/11；办公室设备可能存在离线或受管网络 |
| 视觉 | 「暮蓝金霞」单一日间主题、分层海岸与玩偶 raster、分格倒计时、圆角卡片、高自由度动效和视觉回归 |
| Windows 能力 | 单实例、托盘、开机启动、窗口位置、拖动、焦点恢复、独立多窗口 |
| 数据 | 兼容 schema v1-v11，只写 canonical schema v11；保留两代合法设置备份 |
| 发布 | 继续使用现行 Windows 安装包、哈希清单、远端事务验收和独立回读；Tauri 离线 WebView2 只属于闸门成本评估 |
| 仓库拓扑 | WPF 与 PowerShell 是生产路径；已有 Tauri 候选目录和隔离工作树不代表生产栈已切换 |
| 供应链 | 现行依赖按精确版本和发布契约管理；闸门候选依赖必须在切片前另行锁定、审查许可证并纳入闭包 |

## 现行生产技术栈

| 槽位 | 采用 | 边界 |
| --- | --- | --- |
| 应用宿主与 UI | C# / .NET 10 WPF | 继续负责主窗口、悬浮窗、提醒中心、Windows 交互和真实渲染 |
| 运维与发布 | PowerShell 7 | 继续负责薄启动 adapter、安装事务、验证、办公室部署和传输账本 |
| 数据 | schema v1-v11，规范写出 schema v11 JSON | 设置读写、两代备份、恢复证据和原子替换合同不变 |
| 验证 | 现有低影响五阶段套件（Build / Core / CSharp / SourceValidation / InstallValidate）、编译期独立窗口验证与无头核心验证（CI 覆盖 `MinminCountdown.Verification.exe verify`、全量无窗口 `Core`、`InstallValidate`、`ExternalClose` 与 `Tooling`，由双向 `ci:local-parity` 守卫） | 低影响启动器是本机验证入口；不因本票新建第二套框架 |

## 已评估、决定保留

依据 [父 PRD #296](https://github.com/Baker4real/clock-countdown/issues/296) 2026-11-14 评审的 Problem Statement 与 Out of Scope，以下自研不替换；本节只记录既定结论，不重新选型。

- **日期框**：现有日期框只以 WPF-UI 样式为基样式且模板已全部重写，父 PRD 明确不用 WPF-UI 日历日期控件替换它。
- **弹层焦点生命周期与弹层动效**：换成 WPF-UI 浮出层会重做既有焦点生命周期与弹层动效，父 PRD 因此将这类替换列为范围外。
- **控件状态动效**：现有自研消费项目动效 token，父 PRD 不改动效强度与 token 数值，也不以启用 .NET Fluent 主题重换控件体系。
- **分段指示条**：现有 WPF 自研模板已承载该控件且评审未提出功能缺口，父 PRD 不以启用 .NET Fluent 主题替换它。
- **标签多选**：现有自研直接承载任一匹配、全部匹配与无标签互斥的筛选语义，父 PRD 保留这些语义并决定不换现成组件。
- **撤销提示**：它依附现有就地撤销交互，父 PRD 明确不用 WPF-UI 提示条替换对应自研。
- **滚动条**：共享滚动条只需在现有自研样式上调整静止与交互宽度，父 PRD 明确不用 WPF-UI 自动隐藏滚动条替换。
- **图标**：图标继续使用项目统一坐标系与描边规格的矢量几何，本批只做几何去重和残留文本字形矢量化，不改用 WPF-UI 字体图标。
- **单实例激活**：它属于父 PRD 认定与跨进程命名、格式或开关约定相连的现有实现，因此保留。
- **诊断日志**：它属于父 PRD 认定与跨进程命名、格式或开关约定相连的现有实现，因此保留。
- **节假日日历**：它属于父 PRD 认定与跨进程命名、格式或开关约定相连的现有实现，因此保留。
- **命令行解析**：它属于父 PRD 认定与跨进程命名、格式或开关约定相连的现有实现，因此保留。
- **六个列表的手工视觉树**：当前数据量没有数据模板化的性能需求，改成数据模板会重写两个窗口的渲染层及绑在控件树上的验证，因此保留手工视觉树。

评审日依赖事实（2026-11-14）：WPF-UI 4.3.0、CommunityToolkit.Mvvm 8.4.2、H.NotifyIcon.Wpf 2.4.1 都是当日最新稳定版；这只是评审日记录，不表示此后仍为最新。WPF-UI 4.3.0 的 `TimePicker` 是未完成的占位：模板写死 `hour`、`minute`、`AM`，弹层只有“Todo”；本批因此不使用它，该结论不外推到其他版本。

## Tauri 闸门候选（不构成目标栈）

以下模块属于后置切片。候选中的精确版本以其独立锁文件和验证证据为准，不升级为 WPF 的生产依赖承诺。该闸门已于 2026-10-09 执行完毕（决定见「状态」节），本节保留为候选边界的历史记录。

| 槽位 | 候选 | 切片边界 |
| --- | --- | --- |
| 桌面壳 | Tauri 2 | 只验证单个 `520 x 390` 悬浮窗、窗口边界、托盘和第二实例发现 |
| UI | React + TypeScript | 只验证一条真实 WebView2 视觉/交互路径，不替换现行 WPF 页面 |
| 构建与样式 | Vite + CSS Variables（Tailwind 可选） | 以 `DESIGN.md` token 为准；不能引入远程运行时资源 |
| 后端 | Rust stable + Tauri commands/events | 只读脱敏 fixture 或隔离设置；不得取得真实生产设置写入权 |
| 系统能力 | Tauri single-instance、tray、autostart 候选插件 | 需与现有激活、启动就绪和部署回执合同逐项对比 |
| 发布 | Tauri MSI/NSIS + offline WebView2 评估 | 只做 candidate/dry-run 成本和故障面验证，不代表 deployed/live verified |

闸门通过至少需要：与 WPF 改版的第一眼识别和关键交互对比、键盘/无障碍与 reduced-motion 证据、首帧和刷新性能、单实例/托盘/窗口边界行为、离线安装和回滚成本、以及不触碰真实设置的完整资源释放。未满足前，WPF 仍是唯一生产路径。

## 明确不采用（当前决策）

- 不进行 Tauri + React + Rust 的全面重写；#209 闸门（2026-10-09）已决定停止该路线，切片仅作为归档证据保留。
- 不把 Rust 作为当前生产宿主。旧比较表中的“不推荐”结论仍适用；#209 闸门已验证不值得继续投入。
- 不改用 Electron、WinUI 3、Avalonia 或 MAUI 作为本票目标。
- 不按 shadcn/ui Nova、Lucide、Motion、react-resizable-panels、dnd-kit、Zustand 这套 React 前端栈改造（2026-10-22 评估）：除 Lucide 外都须先把 WPF 换成 WebView 宿主，且补不上 #209 列出的缺口；Nova 默认按钮与图标按钮为 32px，低于悬浮窗 36 DIP 命中下限，其通用设计语言也与 `DESIGN.md` 冲突；Motion 与现有动效 token 重复；可拖分栏与拖拽排序没有使用场景；状态继续由 `DesktopWorkspace` 与 CommunityToolkit.Mvvm 承担。Lucide 只可作为新增图标的几何参考（ISC），须服从 `DESIGN.md` 图标规格，不整体替换现有图标。
- 不把 JSON 换成 SQLite；现有 schema v11 和事务边界继续有效。
- 不因闸门准备提前修改生产入口、计划任务、安装目录、办公室部署链或用户设置路径。

## 版本与升级策略

- **.NET 10 SDK 与运行时补丁更新节奏（#299，2026-11-22 确立）**：继续停留在 .NET 10 长期支持版（LTS），不随补丁自动升入 .NET 11。当前钉值为 `global.json` 与 `.github/workflows/ci.yml` 同步锁定的 SDK `10.0.404`（对应自包含运行时 `10.0.15`，`rollForward: latestPatch`，由 Tooling `build-preflight:contract` 自动校对两者一致）。**官方每发布一个标为安全更新的 .NET 10 补丁，须在下一次常规改动合入之前更新 SDK 钉值，在本机受管目录并排安装对应 SDK、执行 Clean + R2R 重建并跑完整低影响套件**（同时核对现役视觉基线、回读产物运行时版本并记录发布包清单与体积变化）。
- 现行 WPF 与 PowerShell 依赖继续按各项目文件、发布契约和许可证证据管理。
- Tauri、React、TypeScript、Vite、Rust 或 WebView2 版本只在隔离候选中锁定和验证；生产采用另受视觉、数据、安装和部署门禁约束。
- `candidate`、`dry-run`、`deployed` 与 `live verified` 分开记录；本地切片、合成探针或 `ValidateOnly` 不得替代办公室验收。
- 包内源文件变化由 Build、Deployer 生成清单和正式部署 blob/ZIP/安装闭包门接管，不维护手工静态哈希或源码输入清单；逐项接替见 `docs/agents/release-integrity-replacement.md`。
