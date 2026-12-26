---
type: reference
title: 大文件索引与并行热点
tags: [agents, navigation, hotspots, large-files]
intent: 提供仓库源码与测试的精确搜索根、超长文件符号索引命令、并行波次合并冲突热点边界、视觉实拍证据定位与跨窗口令牌隐式门禁。
---

# 大文件索引与并行热点

本仓库没有 `tests/` 目录：产品与独立验证 C# 源码在 `src/`，工具与自检在 `tools/`，核心与窗口套件 PowerShell 脚本在仓库根（用 `rg <模式> . --max-depth 1 -g 'Countdown*.ps*'` 检索；全仓搜索务必加 `-g '!logs/**' -g '!assets/**'` 避免扫入日志与参考图；跨 `src/MinminCountdown.WindowVerification` 搜索多个高频符号前先加 `-c` 看各文件命中数，避免超 10 KB 截断）。

本仓库有若干超长源码、XAML 与测试文件，直接多轮分段盲读会快速消耗上下文，并行分支同时改动同一热点文件也会制造重复冲突。按以下约定处理：

## 1. 超长文件先查符号索引，再按行分段读

以下文件体量较大，改动或定位断言前先用 `rg -n` 查锚点，只读相关片段：

| 文件 | 推荐索引命令 |
| --- | --- |
| `src/MinminCountdown/MainWindow.xaml` | `rg -n 'x:Key="|x:Name="' src/MinminCountdown/MainWindow.xaml` |
| `src/MinminCountdown/MainWindow.xaml.cs` 及 4 个协作控制器 | `rg -n '^\s*(public|private|internal)\s+' src/MinminCountdown/MainWindow.xaml.cs`（现 5,223 行；标签管理、显示设置、便签批量多选与底栏反馈撤销已于 #428 拆入 4 个状态独占非分部控制器 `MainTagManagerController.cs`、`MainPreferencesController.cs`、`MainNotesBatchSelectionController.cs`、`MainFooterFeedbackUndoController.cs`） |
| `src/MinminCountdown/App.xaml` | `rg -n 'x:Key="|TargetType=' src/MinminCountdown/App.xaml` |
| `src/MinminCountdown/ApplicationTheme.cs` | `rg -n 'Token\(|ComponentAliases|ScopedPalette|WriteMainActionGradients' src/MinminCountdown/ApplicationTheme.cs`（含五窗声明式局部色板作用域 `ScopedPalette`） |
| `src/MinminCountdown/ColorEmojiRendering.cs` | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+|readonly\s+)?(class|record|struct)\s+|^\s*(public|internal)\s+' src/MinminCountdown/ColorEmojiRendering.cs` |
| `src/MinminCountdown/` 共享控件 14 拆分模块（原 `UiControls.cs` 已于 #424 拆解删除） | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+|readonly\s+)?(class|enum|struct)\s+' src/MinminCountdown/TagSelectorControl.cs src/MinminCountdown/DateAndComboAdapters.cs src/MinminCountdown/ConfirmationDialog.cs src/MinminCountdown/SecondaryWindowChrome.cs src/MinminCountdown/ScrollContextHint.cs src/MinminCountdown/UiAccessibilityAnnouncer.cs src/MinminCountdown/SpacingAndVectorIcons.cs src/MinminCountdown/DisabledStateBehavior.cs src/MinminCountdown/OverlayPopupSurface.cs src/MinminCountdown/InlineActionButton.cs src/MinminCountdown/InteractiveStatusTextBlock.cs src/MinminCountdown/NoteSelectionCard.cs src/MinminCountdown/SharedBitmapLoader.cs src/MinminCountdown/SilentDecorativeImage.cs`（`IconGeometries` 与 `SpacingTokens` 位于 `SpacingAndVectorIcons.cs`） |
| `src/MinminCountdown/ReminderWindow.cs` | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+)?(class\s+|\S+\s+\w+\s*\()' src/MinminCountdown/ReminderWindow.cs`（实现 `IReminderCenterSurface` 生产 adapter，呈现态唯一收归 `ReminderCenterViewModel.cs`） |
| `src/MinminCountdown/ReminderRulesEditorWindow.cs` | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+)?(class\s+|\S+\s+\w+\s*\()' src/MinminCountdown/ReminderRulesEditorWindow.cs` |
| `src/MinminCountdown/FloatingWindow.Notes.cs` | `rg -n '^\s*(public|private|internal)\s+' src/MinminCountdown/FloatingWindow.Notes.cs` |
| `src/MinminCountdown/` 动效 7 拆分模块（#427） | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+)?class\s+|^\s*(public|internal)\s+' src/MinminCountdown/MotionBehavior.cs src/MinminCountdown/PopupMotionBehavior.cs src/MinminCountdown/ScrollBarMotionBehavior.cs src/MinminCountdown/CheckBoxTickMotion.cs src/MinminCountdown/HeightRevealMotion.cs src/MinminCountdown/WorkspaceEntryMotion.cs src/MinminCountdown/DisclosureMotion.cs` |
| `src/MinminCountdown.Core/ReminderDeliveryCoordinator.cs` | `rg -n '^\s*(public|private|internal)\s+' src/MinminCountdown.Core/ReminderDeliveryCoordinator.cs`（#422 从 `App.xaml.cs` 迁入无界面核心，搭配 `IReminderCenterSurface.cs`） |
| `src/MinminCountdown.WindowVerification/FactRegistry.cs` 与 `ValidationHostOptions.cs` | `rg -n '^\s*(internal|private)\s+static\s+|FactDescriptor|FactShardScheduler|DefaultShardCount|Parse' src/MinminCountdown.WindowVerification/FactRegistry.cs src/MinminCountdown.WindowVerification/ValidationHostOptions.cs`（单一 84 条独立事实声明真源、参数化 4 分片与统一 CLI 选项解析；`Program.cs` 现 131 行，子批隔离看门狗在 `IsolatedBatchProcess.cs`） |
| `src/MinminCountdown.WindowVerification/WindowValidationScenarios*.cs` | `rg -n '^\s*(private|internal)\s+.*\b(Probe|Run|Observe|Validate)' src/MinminCountdown.WindowVerification -g 'WindowValidationScenarios*.cs'`（#423 拆分为 6 个聚焦文件：主文件 657 行 + `.MainWindow.cs`、`.MainWindow.Interactions.cs`、`.FloatingWindow.cs`、`.FloatingWindow.QuickAddTheme.cs`、`.Density.cs`；共享视觉树查找在 `VisualTreeLookup.cs`，外迁产品验证探针在 `ProductValidationProbes.cs`） |
| `src/MinminCountdown.WindowVerification/` 编译期夹具子命令（原 `tools/PopupValidationContract.cs` 已于 #421 迁入并删除） | `rg -n '^\s*(public|private|internal)\s+(static\s+)?' src/MinminCountdown.WindowVerification/PopupValidationContractHarness.cs src/MinminCountdown.WindowVerification/MotionValidationContractHarness.cs src/MinminCountdown.WindowVerification/TrayMenuValidationHarness.cs`（由薄 adapter `tools/Test-PopupValidationContract.ps1` 与 `tools/Test-CountdownTrayMenu.ps1` 经 `--popup-contract` / `--tray-menu` 触发） |
| `src/MinminCountdown.WindowVerification/ValidationExercises.*.cs` | `rg -n '^\s*(internal|private)\s+static\s+' src/MinminCountdown.WindowVerification -g 'ValidationExercises*.cs'` |
| `src/MinminCountdown.WindowVerification/ReminderCenterCreamPolishAndRightAxisScenario*.cs` | `rg -n '^\s*(internal|private)\s+static\s+' src/MinminCountdown.WindowVerification -g 'ReminderCenterCreamPolishAndRightAxisScenario*.cs'` |
| `src/MinminCountdown.WindowVerification/ValidationReport.*.cs` | `rg -n '^\s*private\s+static\s+' src/MinminCountdown.WindowVerification -g 'ValidationReport*.cs'`（含 `ValidationReport.Create.cs` 与预门闸/后门闸并发批次 `ValidationReport.StandaloneBatch.cs`） |
| `src/MinminCountdown.WindowVerification/VisualReferenceBaseline.cs` | `rg -n 'public const string Version|CanonicalSourcePaths|CaptureSpecs' src/MinminCountdown.WindowVerification/VisualReferenceBaseline.cs` |
| `src/MinminCountdown.Verification/VerificationSuite*.cs` | `rg -n '^\s*(private|public|internal)\s+(static\s+|sealed\s+)?' src/MinminCountdown.Verification -g 'VerificationSuite*.cs'`（主文件 296 行 + 9 个领域分部文件：`CalendarAndOrdering`、`DeploymentEquivalence`、`IsolatedBatchProcess`、`PersistenceAndRecovery`、`ReminderDelivery`、`SettingsMigration`、`TestFakes`、`ValidationReportContract`、`WorkspaceTransactions`） |
| `src/MinminCountdown.Core/SettingsContract.cs` | `rg -n '^\s*(public|private|internal)\s+(sealed\s+|static\s+|readonly\s+)?(class|record|enum|\S+\s+\w+\s*\()' src/MinminCountdown.Core/SettingsContract.cs` |
| `src/MinminCountdown/FloatingWindow.xaml.cs` | `rg -n '^\s*(public|private|internal)\s+' src/MinminCountdown/FloatingWindow.xaml.cs` |
| `src/MinminCountdown/App.xaml.cs` | `rg -n '^\s*(public|private|internal|protected)\s+' src/MinminCountdown/App.xaml.cs`（#422 迁出提醒协调器后现 1,318 行，回归组合根） |
| `Countdown.CSharp.Tests.ps1` | `rg -n '^function |Write-TestSegmentTiming|WindowVerification|#' Countdown.CSharp.Tests.ps1`（经 `tools/Countdown.WindowFactManifest.psm1` 动态消费 `--list-facts` 清单，不再硬编码 84 条事实字典） |
| `Build-CountdownApplication.ps1` | `rg -n '^function |Write-BuildSegmentTiming|COUNTDOWN_BUILD_RECEIPT' Build-CountdownApplication.ps1` |
| `tools/Countdown.NativeHelpers.psm1` | `rg -n '^function ' tools/Countdown.NativeHelpers.psm1`（1,374 行，仓内无锁内存编译缓存、隔离桌面进程启动器含作业对象与崩溃看门狗、并行 SHA-256 与拒绝联网代理唯一真源） |
| `tools/Countdown.SuiteRun.psm1` | `rg -n '^function ' tools/Countdown.SuiteRun.psm1` |
| `Countdown.Installer.psm1` | `rg -n '^function ' Countdown.Installer.psm1`（随包单文件自包含，零依赖 `tools/`） |
| `Countdown.Deployer.psm1` | `rg -n '^function ' Countdown.Deployer.psm1` |
| `tools/Test-CountdownTooling.ps1` 与 `tools/Countdown.Tooling.*.psm1` | `rg -n 'Register-ToolingCheck|Add-ToolingCheck|^function ' tools/Test-CountdownTooling.ps1 tools/Countdown.Tooling.*.psm1`（按 `XamlGuards`、`CSharpGuards`、`PowerShellGuards`、`BaselineGuards` 四模块拆分，支持 `-Check <Name>` 按检查项名称单项快跑） |
| `Countdown.Core.Tests.ps1` | `rg -n '^function |Write-TestSegmentTiming|^\s*#\s+#\d+' Countdown.Core.Tests.ps1`（核心主入口与 2 路零嵌套并发编排） |
| `Countdown.Core.Tests.Installer.ps1` | `rg -n '^\s*function |New-CountdownInstallerTestCase' Countdown.Core.Tests.Installer.ps1`（安装器事务/回滚/重试单元测试；瞬时占用测试的 `-FileLockRetryMilliseconds` 须 `>= 250`） |
| `Countdown.Core.Tests.RealInstallCheck.ps1` | `rg -n '^\s*function |^\s*#\s' Countdown.Core.Tests.RealInstallCheck.ps1` |
| `Countdown.Core.Tests.ReleaseContract.ps1` | `rg -n '^#\s|Assert-' Countdown.Core.Tests.ReleaseContract.ps1` |
| `tools/Invoke-CountdownRealInstallCheck.ps1` | `rg -n '^\s*function |^\s*#\s' tools/Invoke-CountdownRealInstallCheck.ps1` |
| `DESIGN.md` | `rg -n '^#{1,3} ' DESIGN.md`（必读 §2、§7、§9、§13 及目标界面章节）；定位 §11 现役基线用 `rg -n -m 1 -M 180 --max-columns-preview '^1\. #189' DESIGN.md`，不要按「当前状态」展开历次重拍记录。 |
| 节假日日历 | `rg -n 'class HolidayCalendar|class HolidayCalendarSource' src/MinminCountdown`（加载、缓存与年度切换在桌面应用中，时间语义见 `CONTEXT.md`） |

## 2. 并行波次串行化 4 个合并热点文件

把多张票拆给并行子代理/worktree 时，以下 4 个文件属于高频追加冲突点，不要让同一波次多个分支同时改同一段（注：#420 将 84 条独立验证事实收敛至单一 `FactRegistry.cs` 并由 `Countdown.CSharp.Tests.ps1` 动态消费 `--list-facts` 后，`Countdown.CSharp.Tests.ps1` 与 `Program.cs` 已不再因新增事实双源冲突）：

1. `src/MinminCountdown.WindowVerification/FactRegistry.cs`（84 条独立窗口验证事实单一注册表与分片声明）
2. `tools/Test-CountdownTooling.ps1`（工具自检检查项注册入口）
3. `Countdown.Core.Tests.ReleaseContract.ps1`（发布契约清单与静态回归）
4. `DESIGN.md`（现役基线锚点与最新演进段落）

建议做法：
- 并行票只改各自独立的功能源码与独立场景类文件（如 `src/MinminCountdown.WindowVerification/*Scenario.cs`），把上述热点注册或基线叙述统一留到集成波次一次落地；
- 若必须修改其中一个热点文件，同波次只安排单一 owner 写入该文件，其他票排在下一波或集成阶段。

## 3. 视觉参考图与实拍证据定位

设计提案先对齐 [产品背景](../../PRODUCT.md) 与当前授权。选中方向只确定构图；要求「先出稿」时只交付静态稿与图注，不启动源码修改或实装委派。进入开发后，实拍和行为验证仍走 [本机验证](../../README.md)。

核对画面先按场景找下面的证据。每次只看一个状态的同尺寸图；预览被省略时，文件名、尺寸和哈希只能证明文件身份，不能算目视通过。旧稿合成新状态时用无字底层，检查透明边界、旧读数残影及按钮两侧遮挡。

- **方向参考图与现役双窗基线**：`assets/ui-references/` 根级 `*-ai-optimized-*.png`（5 张方向参考图），现役版本号由 `src/MinminCountdown.WindowVerification/VisualReferenceBaseline.cs` 的 `Version` 唯一声明，对应 `assets/ui-references/main-window/864x1000/<Version>/`（9 帧）与 `assets/ui-references/floating-window/520x390/<Version>/`（5 帧）。
- **底层贴图资产**：现役「暮蓝金霞」分层海岸、列车、花瓣与四季底图位于 `assets/floating-plush/dusk-*.png`，来源、用途与哈希口径见 `assets/floating-plush/SOURCES.md`；三丽鸥官方透明立绘在仓库根 `sanrio-official-*.png`（其中 `mymelody` 与 `cinnamoroll` 随包发布，`kuromi` 于 #424 移出随包载荷仅作仓库来源归档）。原暖粉单层图（`assets/floating-plush/component-day-*.png`、`assets/main-decorations/main-*-scene-day.png`）及其分带生成/校验脚本已于 #407/#410/#417 退役移除；改动随包贴图须同步维护 `MinminCountdown.csproj` `<Content>` 与 `Countdown.ReleaseContract.psm1` `BuildAssets`（16 项，由 Tooling `release-contract:csproj-content-parity` 守卫）并经官方 Build 重新生成载荷清单。
- **版本化次级窗口与状态实拍证据**：`docs/evidence/clock-countdown-issue-253-final-surfaces/` 与 `docs/evidence/clock-countdown-issue-250-surfaces/`（提醒中心、规则编辑器、确认框、四大弹层、错误态与系统高对比度），以及同级 `issue-247-countdown-rows`、`issue-249-note-rows`、`issue-251-density-scroll-context`、`issue-255-focus-policy`、`issue-339-sliding-pill-baseline` 目录。
- **本机实拍（未跟踪）**。从当前工作树的本轮阶段日志核对场景和时间，再查 `logs/ui-captures/` 下的对应目录，避免误选其他运行。按 [本机验证](../../README.md#本机验证) 用 `Get-CountdownSuiteEvidence.ps1 -CaptureDirectory` 递归列出 PNG 和实际存在的 `failure*.txt`。`-Limit` 只限制两份路径列表，计数与图片指纹覆盖全部子目录。归档前后比较 `ImageCount` 与 `Fingerprint`，另查 `FailureCount`。同名图按相对路径区分，指纹不含失败文本。对真实桌面运行中的 `MinminCountdown.exe` 做物理边界与裁切抽检时，直接运行 `tools/Inspect-CountdownLiveWindow.ps1`（可选 `-CapturePath` 经 `PrintWindow` 截 PNG），不再手写临时 `Add-Type` 探针。

### 3.1 跨窗口视觉与令牌隐式门禁

规划或修改任一窗口（含提醒中心、规则编辑器、确认框等次级窗口）的配色、圆角、间距或共享控件前，先核对以下四处跨文件耦合契约：

- **双窗基线源码绑定（`src/MinminCountdown.WindowVerification/VisualReferenceBaseline.cs`）**：按 [ADR-0005](../adr/0005-visual-baseline-scope-and-frozen-evidence.md)，`Main.CanonicalSourcePaths`（50 项）与 `Floating.CanonicalSourcePaths`（54 项）已随原 `UiControls.cs` 14 模块拆解与 `MotionBehavior.cs` 7 模块拆解按实际渲染归属精确收窄：仅绑定实际参与各自窗口渲染的源码与现役视觉资产，排除纯次级窗 `ConfirmationDialog.cs` 与 `SecondaryWindowChrome.cs`（悬浮窗另排除主窗专属 `DisclosureMotion.cs` 与 4 个主窗控制器）。触及现役双窗绑定文件会使 14 帧基线 `sourceBinding` 失配（`CSharp` 阶段返回退出码 `75`），收尾须包含官方 `BaselineGenerate` 换版步骤并更新 `DESIGN.md` 现役锚点；已结案的 `docs/evidence/` 历史目录按 ADR-0005 保持冻结归档，不再随基线换版改写。
- **架构与质量机械防回归守卫（`tools/Countdown.Tooling.*.psm1`）**：PRD #416 及后续复盘另增一批静态与语法树守卫，改动对应区域前先确认不触发：`validation:fact-registry-parity`、`powershell:no-hardcoded-window-facts`、`validation:helper-deduplication`、`powershell:native-helpers-single-source`、`powershell:no-wpf-add-type-in-tools`、`powershell:no-wscript-shell-shortcut`、`live-window-inspector:self-test`、`ci:pwsh-run-syntax`、`tooling:child-utf8-console`、`suite:non-interactive-stage-validation`、`tooling:no-orphan-test-scripts`、`release-contract:csproj-content-parity`、`csharp:no-mainwindow-static-refs`、`xaml:no-raw-decorative-image`、`xaml:transparent-fixed-window-dpi-guard`、`csharp:no-raw-pinvoke`、`csharp:no-scattered-brush-resource-writes`、`csharp:paired-event-unsubscriptions`、`csharp:no-manager-host-downcast`、`csharp:product-validation-hook-ceiling`（产品 `*ForValidation` 上限锁定 34）。可用 `pwsh -NoLogo -NoProfile -File ./tools/Test-CountdownTooling.ps1 -Check <检查项名>` 秒级复验单项。
- **动态间距覆写探针（`src/MinminCountdown.WindowVerification/SpacingTokenWiringScenario.cs`）**：`SpacingTokensWiredAcrossWindows` 在运行态临时覆写 `SpacingUnit`、`SpacingFieldRow`、`SpacingBlockGap`、`SpacingCardPadding`，断言管理窗口、悬浮窗、提醒中心、规则编辑器与 `TagSelector` 的绑定边距同步变化，并显式校验不随 token 变化的排除字面量（如提醒中心根与顶栏 `14` DIP）。调整既有间距前先核对该探针列表，保持共享 token 绑定不断裂。
- **共享表面圆角探针（`src/MinminCountdown.WindowVerification/ValidationExercises.LayoutProbes.cs`）**：`SharedSurfaceRadii` 按 `Section`（`RadiusOverlay` `12`）、`Card`（`RadiusCard` `8`）、`WindowShell`（`0`）、`Control`（`RadiusControl` `8`）、`Chip`（`RadiusChip` `5`）对管理窗口、悬浮窗、提醒中心与规则编辑器取样；升级卡片或区块圆角等级时同步更新对应取样角色。
- **配色表同值与漂移门禁（`tools/Test-DesignTokenDrift.ps1`）**：`ApplicationTheme.Tokens` 新增或改色须采用独立 ARGB 色值（不扩充 `DESIGN.md` §13.1 同值 alias 白名单）并同步 §13.4 对比度表，`src/MinminCountdown/App.xaml` 不写入 `<Color>` 或字面色值。
- **验证类按名取控件上限冻结（`tools/Countdown.SuiteStages.psm1` 与 `tools/Test-CountdownTooling.ps1`）**：`ValidationExercises.*.cs`（上限 `204`）与 `ValidationReport.*.cs`（上限 `334`）中的 `.FindName("...")` / `Required<T>(..., "...")` 存量只减不增，已在套件启动毫秒级预检与 `Tooling` 双重拦截；新增窗口或模板部件断言一律写入对应窗口的 `*Scenario*.cs` 分部文件。

## 4. 大 diff 按文件与符号有界评审

1. 先用 `git diff --stat`、`--name-status` 和上表符号索引确定改动面，再一次只读一个文件或一个符号的 hunk；完整 diff 需要追溯时保存到本轮证据目录，模型只读当前判断所需片段。
2. 不把多个超长文件放进同一条 `git diff` 输出后依赖工具截断。结果被截断时缩小文件/行范围重读，原证据仍在完整 diff 或 transcript，不通过提高无关输出预算重复注入。
3. 评审结论逐文件记录精确行号；跨文件调用面用 CodeGraph 或 scoped grep 补齐，不能因单个 hunk 未显示就推断没有消费者。

## 5. 套件日志与编排状态读取

- 在证据根查原始票据时限定到直属 Markdown（如 `rg -n -g '*.md' --max-depth 1 <模式> <批次目录>`）。递归查证据要排除 `worktrees/**`，否则每份临时 checkout 都会重复命中同一段源码或文档。
- 改 `ValidationReport.Imaging.cs` 的 `CaptureVisual` / `WriteNewPng` 或 `MotionBehavior` / 弹层/托盘代码时，运行 `ValidationHarness`：该阶段经薄脚本 adapter `tools/Test-PopupValidationContract.ps1` 与 `tools/Test-CountdownTrayMenu.ps1` 调用 `MinminCountdown.WindowVerification` 编译期子命令 `--popup-contract` 与 `--tray-menu`（无运行期 WPF `Add-Type` 或旧 `tools/` 私有反射解析器；仅保留宿主 `ApplicationValidation.InitializeValidationApp()` 解除 `App.OnStartup` 与 `MotionValidationContractHarness.ProductionServicesAbsent` 私有字段探针，并经 `--expected-app-mvid` 双向核验候选 `MinminCountdown.dll` 的 PE MVID），验证真实 300 ms 中间帧、卡顿重试以及托盘菜单常态和键盘高亮。

- `logs/suite-runs/<run>-run.json` 与 `-summary.json` 是阶段状态的权威回执；先读它们，再看阶段日志。单份 JSON 内嵌 `Preflight` 与 `ScreenshotRetention.ConfirmationPlan.Targets` 可达 1,700+ 行，优先投影顶层 `RunId, Status, ExitCode, Source, Closeout` 及 `Stages[]` 的 `Stage, Status, ExitCode, ElapsedSeconds, BuildMode, BuildReceipt` 而非整份打印。`Countdown.Deployer.psm1` 的 `Find-CountdownDeploySuiteRun` 在同提交本 checkout 记录中按时间倒序取最新合格五阶段记录，后续单独运行 `-Stage Build` 或 `InstallValidate` 不会遮蔽既有五阶段收口证据（前提是当前 `app/` 聚合哈希仍匹配该收口的 `PayloadAggregateSha256`）。launcher 文本编码与失败摘要按 README「本机验证」处理，不把 `invalid UTF-8 text` 或乱码路径当成阶段失败证据。
- 构建与基线清单文件名区分：构建输出目录 `app/` 含 400+ 个 self-contained 运行时文件，核查构建版本与聚合哈希只投影 `app/published-payload.json` 的顶层 `schemaVersion, commit, aggregateSha256` 与 `files.Count`（无 `app/payload-manifest.json`，不裸列 `app/` 或整份展开 `files`）；部署 ZIP 内全包清单为 `package-manifest.json`；双窗口视觉基线清单为 `assets/ui-references/*/*/<Version>/manifest.json`。
- 长任务编排的小状态文件在每次合并或门禁后都可能已被其他步骤更新。编辑前重新读取；连续出现 `old_string was not found` 时，根据当前 HEAD、运行 job 和 frontier 重写整个小文件，不再叠加过期的局部替换。
- 大型 policy/门禁 JSON 先保存原始输出，再只投影 `ok`、候选 SHA、失败列表与在途计数。历史 terminal 明细可能很大，不把整份数组重复注入上下文。
- 放在 `D:\agents\run-evidence\<任务>\<批次>\worktrees\<分支>`（后代深度 `>= 2`）下的隔离 worktree 已由 `Countdown.BuildPreflight.psm1` 与 `Build-CountdownApplication.ps1` 原生支持 `-Stage Build` 与 `-Closeout`；收尾移除多个 worktree 前清理 gitignored 构建/日志目录时，收集全部目标路径按每批 `::` 拼接串 `<= 20,000` 字符（低于 Win32 24 KB 传参上限）分批传给 `invoke-safe-tree-delete.ps1 -Mode BatchPurge -TargetPaths <string> -CapabilityRoot 'D:\agents\run-evidence' -ConfirmApply -ConfirmPurge`，避免逐目录循环串行争抢删除门全局锁或超长命令行被拒，也不要对 `D:\agents` 根做宽泛 `Get-ChildItem -Recurse`。
- 诊断阶段耗时与跨阶段护航时，不要整份读取含大量 `CS1701` 警告的 `*-Core.out.log`（可达 200+ KB）：优先用 `rg -n '\[test-segment\]|BUILD_SEGMENT_SECONDS|失败|FAIL|Expected'` 从 `*.err.log` / `*.out.log` 投影分段耗时与失败行。多阶段双泳道通过环境变量 `COUNTDOWN_CORE_CONCURRENCY` 与 2 枚 `CSharp` 临时文件门闸（`MINMIN_SUITE_CSHARP_POPUPS_DONE_FILE`、`MINMIN_SUITE_CSHARP_ESCORT_DONE_FILE`；`SourceValidation` 瘦身为 `--source-smoke` 后已于 #420 移除旧 `SV_POPUPS_DONE` 与 `CORE_PRE_CSHARP_DONE` 门闸）协调护航窗，常规视觉回归默认跳过次要辅助 PNG 磁盘写入（需要人工查看辅助图时设 `MINMIN_COUNTDOWN_CAPTURE_AUXILIARY_EVIDENCE=1`），仓内脚本无锁内存字节 `Add-Type` 缓存统一经 `tools/Countdown.NativeHelpers.psm1` 落盘于 `%TEMP%\minmin-addtype-cache`（CI 可移植，不得写死 `D:\Codex\temp` 或创建指向 `app\` 的 NTFS 硬链接）。
