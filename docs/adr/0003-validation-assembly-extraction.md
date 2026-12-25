---
type: decision
title: 窗口验证完全迁出产品程序集
tags: [adr, validation, wpf, assembly-boundary, ticket-258]
intent: 记录 US34–US41 为何把完整窗口验证闭包迁到独立 runner，以及产品 seam、预检和视觉证据的约束。
---

# 窗口验证完全迁出产品程序集

状态：已采纳（2026-11-25，#258 US34–US41）。

## 背景

#273/#274 只迁出首批独立事实，产品仍编译完整 `ApplicationValidation`、`ValidationReport`、`ValidationExercises` 和窗口场景。终态验收要求正常产品只保留正常启动、最小安装/测试启动支持及两个设置 CLI，同时保留既有 59 条独立事实、完整旧报告和视觉证据，因此需要一次真正的程序集边界迁移，而不是继续在产品窗口里增加验证 partial。

## 决策

- 36 个验证源文件、窗口内联场景、验证 options、日志与设置恢复、report JSON、资源释放和退出行为全部归 `src/MinminCountdown.WindowVerification`。默认模式仍精确产出 59 条独立事实，`--validate-only` 仍产出完整兼容报告；正常产品 EXE 明确拒绝验证参数。
- 产品只对 `MinminCountdown.WindowVerification` 开放 internal，不增加公共 API。场景优先使用 WPF 路由事件、视觉树/UIA、真实对话框和既有窄 internal probe；新增 `FloatingDragProbe` 只承载原生拖拽计数快照和受保护的位置恢复，不暴露报告或场景状态。
- `MainCountdownBlockRenderer` 是产品与 runner 共用的 internal 渲染实现，避免为像素比较维护第二份排版算法。v89 的 14 帧 PNG 与状态指纹同 v87 逐字节一致，证明这次共享没有视觉漂移。
- GeometryPreflight 显式分离候选产品程序集与 runner 程序集，先在默认加载上下文绑定候选 `$AppPath` 并证明 runner 的 `MainWindow` 类型来自候选 `$AppPath`；并入编译期的弹层与托盘子命令（`--popup-contract` / `--tray-menu`）则由薄 adapter 通过 `PEReader`/`MetadataReader` 无锁读取候选 `$AssemblyPath` 的编译期模块版本标识（MVID），经 `--expected-app-mvid` 传入 runner 与内嵌 `typeof(MainWindow).Assembly.ManifestModule.ModuleVersionId` 逐位核验，失配即失败闭锁，禁止把陈旧或不同编译的 runner 内嵌副本误归因给候选产品程序集。
- runner 不进入办公室载荷，runner 哈希不混入产品 payload aggregate。视觉 manifest 记录真实生成 runner 的 executable 身份；换版、重拍、严格自检、源码/EXE/sourceBinding 门和既有像素阈值不变。

## 考虑过的方案

- **保留产品验证入口，只让 runner 调用产品**：无法满足最终产品程序集不含验证类型的要求，也会让正常 EXE 继续背负完整验证闭包。
- **把所有 private 窗口成员改成 internal/public**：迁移最快，但会把场景状态变成产品契约；改用 WPF 行为和极窄 probe 保持封装。
- **复用旧视觉 manifest**：生成 EXE 与报告源码身份已变，旧证据不能冒充当前证据；必须分配 v91 并重拍。

## 后果

- CSharp、SourceValidation、安装验证 module、Core fake host、诊断夹具、GeometryPreflight 和 Tray 工具都以 runner 为完整报告生产者；正常启动与两个设置 CLI 仍以产品 EXE 为被测对象。
- `tools/Test-CountdownValidationExtraction.ps1` 和 CSharp 程序集反射审计共同防止验证源码/类型回流；Tooling 的按名控件查找上限继续扫描 runner，不能因移动文件而清零。
- 视觉基线生成器与 source/EXE 身份随 runner 改变；历史 v87 证据保留在 Git 历史，本票 v91 及后续版本必须重新经过完整生成与比较流程，现役版本由 DESIGN.md 指向。

## 收尾补充（PRD #416 / 2026-12-25）

#258 将验证类型迁出产品程序集后，产品窗口与工具目录仍遗留四类验证边界债务：产品窗体内滞留大量验证断言/状态变异探测、`tools/` 残留运行期动态编译加私有反射的弹层与托盘夹具、84 条独立验证事实在 `WindowVerification` 与 `Countdown.CSharp.Tests.ps1` 双源手工镜像，以及 `SourceValidation` 与 `CSharp` 同轮双跑完整报告。PRD #416 阶段 B（#420–#423、#428–#429）彻底闭合上述尾项，并配齐可机检防回归守卫：

1. **产品内嵌验证钩子、断言与故障注入全面外迁（#422 / #428）**：
   - 共净迁出 **81** 处滞留在管理窗口、悬浮窗、提醒中心与托盘宿主内的产品内嵌验证钩子、断言与状态变异探测：其中产品程序集 `*ForValidation` 声明从 `67` 处收紧至 `34` 处最小运行时 seam（`FloatingDragProbe`、受控主题/动画偏好覆盖、共享 `MainCountdownBlockRenderer` 等），由 Tooling 棘轮守卫 `csharp:product-validation-hook-ceiling` 冻结上限只减不增；另将 48 处非 `*ForValidation` 验证断言与会翻转界面勾选态的探测方法外迁至 `src/MinminCountdown.WindowVerification/ProductValidationProbes.cs`。
   - #422 将 `ReminderDeliveryCoordinator` 与退避调度迁入无界面 `MinminCountdown.Core` 并建立 `IReminderCenterSurface` seam，彻底删除 `ReminderWindow.RemoveEntryThrowsForValidation` 故障注入开关（故障路径改由无窗口 `MinminCountdown.Verification` 经内存测试 adapter 毫秒级覆盖）。
   - #428 将 `RevealNoteEditor(string noteId)` 正式纳入 `IManagerWorkspaceHost`，删除产品代码对宿主接口向具体 `MainWindow` 类型的向下转型，并新增 `csharp:no-manager-host-downcast` 守卫禁止回流。
2. **弹层动效与托盘夹具并入编译期子命令（#421）**：
   - 删除原外部文本源码 `tools/PopupValidationContract.cs` 与 `tools/Test-CountdownTrayMenu.ps1` 中的内联 C# 及私有反射解析器，将全部弹层动效契约与托盘视觉夹具迁入既有 `src/MinminCountdown.WindowVerification` 项目（保持全仓 4 个 C# 项目且不混入办公室发布载荷），经 `PopupValidationContractHarness.cs`、`MotionValidationContractHarness.cs` 与 `TrayMenuValidationHarness.cs` 以编译期受管代码（`TreatWarningsAsErrors=true`）暴露 `--popup-contract` 与 `--tray-menu --evidence-directory` 子命令。
   - `tools/Test-PopupValidationContract.ps1` 与 `tools/Test-CountdownTrayMenu.ps1` 退化为极薄隔离桌面调用 adapter，保持报告 JSON 结构、300 ms 内真实 10%–90% 中间帧门槛与卡顿重试语义完全一致；删除临时补丁检查 `popup-harness:compile`，以语法树守卫 `powershell:no-wpf-add-type-in-tools` 永久禁止 `tools/` 引入依赖 WPF 的运行期 `Add-Type`。
3. **单一声明式 84 条事实注册表、4 分片调度、双重防假绿守卫与子批看门狗（#420）**：
   - 在 `src/MinminCountdown.WindowVerification/FactRegistry.cs` 建立全部 84 条独立窗口验证事实的单一声明式真源，并经 `--list-facts` 输出确定性 JSON 清单；合并重复分片逻辑为单一参数化 4 分片调度器，删除无调用方的 5/6 分片死分支及零消费的 `WorkdayCalendarModuleDeep` 兼容别名。
   - `Countdown.CSharp.Tests.ps1` 经 `tools/Countdown.WindowFactManifest.psm1` 动态消费清单并删除手工镜像的 84 条事实字典与拆分硬编码表，由 Tooling 双守卫 `validation:fact-registry-parity`（全场景声明 1:1 对齐、零孤儿）与 `powershell:no-hardcoded-window-facts`（AST 禁硬编码 + 总数锚点 84 校验）共同防假绿。
   - 为子批隔离进程新增 `IsolatedBatchProcess.cs`（Win32 Job Object `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` + `#32770`/assert/WerFault 崩溃对话框看门狗），并将 `ValidationReportContract.Seal()` 内联契约自测迁出至无窗口 `MinminCountdown.Verification`（`VerificationSuite.ValidationReportContract.cs`、`VerificationSuite.IsolatedBatchProcess.cs`），使 `Seal()` 专注纯契约核验。
4. **源码验证阶段瘦身、统一命令行解析与辅助去重收口（#420 / #423 / #429）**：
   - 保留办公室部署门五阶段名单不变，将 `SourceValidation` 瘦身为 `--source-smoke`（校验源码树产物 SHA-256、空设置双窗建关无异常与权威根 `settings.json` 逐字节不变，改用统一 `Resolve-CountdownBuildDotnet` 与系统临时目录并拆除多余源码弹层门闸），将完整 `--validate-only` 报告与 14 帧高缩放视觉基线唯一归口 `CSharp` 阶段，消除同轮双跑。
   - 全部子命令模式收归统一 `ValidationHostOptions.cs`；解除运行期私有反射阻塞后，将独立窗口验证内 70 余份重复视觉树/自动化查找辅助与 4 份重复 `App.OnStartup` 解除反射收敛为单一 `VisualTreeLookup.cs` 与 `ApplicationValidation.InitializeValidationApp()`，全项目 145 个 `.cs` 文件（其中 144 个声明统一命名空间 `MinminCountdown.WindowVerification;` + `GlobalUsings.cs`）完成规范收敛，将 7,844 行 `WindowValidationScenarios.cs` 拆分为 6 个聚焦文件，由 `validation:helper-deduplication` 锁定辅助定义上限为 1，同时继续守住 `validation:control-name-lookups`（`ValidationReport=334` / `ValidationExercises=204`）只减不增。
   - 阶段 B 全量合流后于 2026-12-25 在 144 DPI 隔离桌面完成唯一一次官方视觉基线换版 `2026-12-25-v110`（14/14 帧 PNG 与 `v109` 逐字节一致），全量五阶段 `-Closeout`、编译期 `ValidationHarness` 与 `Tooling` 零延后全绿收口。
