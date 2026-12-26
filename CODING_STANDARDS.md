---
type: reference
title: 编码标准
tags: [code-review, wpf, focus, validation]
intent: 评审改动时逐条检查、需要判断的编码规则
---

# 编码标准

评审本仓库的改动时逐条检查下面的规则。能机械判定的规则做成 Tooling 检查或测试（例如 `tools/Test-CountdownTooling.ps1` 的 `visual-baseline:design-anchors`、`validation:control-name-lookups`、`xaml:focus-visual-style-null`），不写在这里。

## 代码后台的本地值会盖掉样式

按 WPF 依赖属性的取值优先级，代码后台赋的本地值高于样式 setter、样式触发器和模板触发器。代码里给一类控件统一赋值，会把样式和模板对同一属性的安排一并盖掉，XAML 里看起来对，运行时不生效。

- diff 在代码后台给依赖属性赋值时（尤其是 `ConfigureControls` 这类按类型批量配置的循环），到 XAML 里查同一属性有没有样式 setter、模板或触发器在管；有的话，确认代码只给本该覆盖的控件赋值，否则改在样式里表达。
- diff 改了 XAML 样式里某个属性的值时，反查代码后台有没有给同一属性赋本地值；有的话，这条样式改动对那些控件不生效，记为缺陷。

反例：`App.xaml` 的 `ComboBox` 与 `DatePicker` 样式都把 `FocusVisualStyle` 设成 `{x:Null}`，获焦时由模板把输入面边界换成 2px `ActiveBrush`；`MainWindow.xaml.cs` 的 `ConfigureControls` 却在循环里给键盘路径控件统一赋 `MainKeyboardFocusVisual`，本地值盖掉了样式，键盘进入时叠出两道描边。同一个循环也给模板自带常驻 `FocusRing` 的页签和按钮套了这层装饰。前几轮评审都没发现，先后在 `468dcb4f`（页签与按钮）和 `8b18cb0f`（输入框）修掉；现在由 `FocusVisualState.DrawsOwnKeyboardFocus` 判断哪些控件自己画焦点。

## 焦点断言看实际获焦的元素

WPF 把 `FocusVisualStyle` 装饰层画在实际拿到键盘焦点的元素上，复合控件的焦点常落在模板部件上：`DatePicker` 的 `IsTabStop` 为 False、`KeyboardNavigation.TabNavigation` 为 Once，Tab 焦点落在模板里的打开日历按钮 `PART_Button`。只读外层控件属性的焦点断言，可能对着一个永远不获焦的元素通过。

- 验证代码里关于焦点的断言（焦点可见、单层描边、焦点样式）读实际获焦的元素：Tab 进入后取 `Keyboard.FocusedElement`，或对复合控件读具体的模板部件。
- 评审时对 diff 里新增或改动的每条焦点断言，确认被检查的元素就是焦点会落到的那个；对不上就记为缺陷。

反例：`ValidationReport.KeyboardAndDialogs.cs` 的 Tab 路径焦点可见判定原先读日期框自身的 `FocusVisualStyle`，日期框挂着装饰层样式就通过了；装饰层实际画在 `PART_Button` 上，双层描边因此没被拦下。`8b18cb0f` 把这条判定改为读 `PART_TextBox` 的边框，`WindowValidationScenarios.MainWindow.cs` 与 `WindowValidationScenarios.MainWindow.Interactions.cs` 的单层描边检查也加上了两个日期框的 `PART_Button`。

## 键盘焦点约定写在样式上，新窗口要进焦点核对

键盘焦点只画一套：模板自己画焦点的样式在样式里把 `FocusVisualStyle` 设成 `{x:Null}`，焦点环由 `FocusVisualState.IsKeyboardFocusVisible` 点亮，这个状态由 `App` 静态构造注册的类处理器替所有控件维护，控件不用逐个接线；焦点由宿主模板画的部件（日期框的打开日历按钮）标 `FocusVisualState.HostDrawsFocus`，不点亮自己的环。模板不画焦点的停靠点挂 `App.xaml` 的 2px 暖边 `MainKeyboardFocusVisual`；`ScrollViewer` 默认可获焦，列表滚动区也算。漏了 setter 的样式、没挂暖边的滚动区，WPF 在键盘获焦时都会另画一层系统默认虚线框。XAML 样式漏写 setter 由 Tooling 的 `xaml:focus-visual-style-null` 静态拦下；代码里建的样式和滚动区靠沿 Tab 走一圈的焦点核对，它只覆盖进了核对的窗口。

- diff 新增窗口、弹层，或在没有核对的界面里新增可 Tab 控件时，确认它进了某条焦点核对（主窗 Tab 路径、`FloatingKeyboardFocusDrawnOnce`、`SecondaryWindowKeyboardFocusDrawnOnce`）；没进的记为缺陷。
- diff 为焦点给单个控件接线（订阅获焦或鼠标事件改 `IsKeyboardFocusVisible`、在代码里清 `FocusVisualStyle`）时，确认这是样式表达不了的特例，并写明原因。

反例：基础按钮、分段、勾选与单选这些 `App.xaml` 样式原先没清 `FocusVisualStyle`，焦点环也只在逐个调用 `FocusVisualState.Attach` 的控件上点亮。主窗靠 `ConfigureControls` 逐个接线，代码里新建的行内编辑 / 删除按钮一度漏接；悬浮窗、提醒中心、提醒规则编辑器、设置恢复与激活失败窗没有接线，按钮和勾选框显示系统默认虚线框，悬浮窗有的按钮清了装饰层却点不亮焦点环，几个窗口的滚动列表停在 Tab 上也显示系统虚线框。焦点核对当时只覆盖主窗，这些都没被拦下。改成全局点亮时，日期框打开日历按钮自己的环又会和整框边界叠成两层，原先只看宿主边界的判定看不出来。

## 验证探针收尾复原它改过的窗口状态

同一个窗口的验证探针按顺序跑，共用一份窗口状态：工作区、展开态、筛选、键盘焦点、打开的弹层和滚动偏移。探针改了状态却不复原，后面的探针就从错的起点开始，失败报在别的探针里，离原因很远。`ScrollViewer` 的偏移最容易漏：内容收起时显示的偏移归零，请求偏移却还记着，内容再展开就回到旧位置（WPF 的 `ScrollContentPresenter.CoerceOffsets` 只重算 `_computedOffset`）。

- diff 新增或改动探针时，逐项核对它改过的状态都在 `finally` 里复原；滚动过的 `ScrollViewer`（包括 Tab 走过、`BringIntoView` 带动的）先滚回原位，再收起内容。
- 探针内同时覆写多个进程级验证作用域（如 `OverrideHighContrastForValidation` 与 `OverrideAnimationPreferenceForValidation`）时，严格使用嵌套 `using` 按后进先出（LIFO）顺序释放，禁止交错手工 `Dispose()` 破坏前序主题或动画状态快照。
- `OverrideAnimationPreferenceForValidation(true)` 仅覆写 `ApplicationTheme.ClientAreaAnimationEnabled` 标志，不会自动改写 `Application.Resources` 中已落盘的 `Motion*Duration`（Windows Server 与 GitHub Actions `windows-latest` 默认 `SystemParameters.ClientAreaAnimation == false`，前序 `theme.Apply()` 会把各时长 token 写成 `00:00:00`）；进入该作用域并测试读取 `Motion*Duration` 的动效前须调用 `theme.Apply()`，退出作用域后在 `finally` 再次 `theme.Apply()` 还原宿主实况。
- 非空 `ReminderCenterWindow` 的 `OnClosing` 会拦截普通 `Close()`，验证夹具的 `finally` 收尾统一调用 `ForceClose()`（由 Tooling 的 `validation:reminder-center-finally-force-close` 静态守住），必要时一并核对窗口 `IsLoaded == false` 与 `ApplicationTheme.PaletteChanged` 订阅基线零增长。
- 探针内打开的 `Popup`（如 `PreferencesPopup`、`FilterPopup`）必须在返回前或 `finally` 中对称关闭，避免在前景锁环境下滞留并拉高 `PaletteChanged` 订阅基线；向 `Popup` 注入原生鼠标悬停前，须先对 `Popup` 自身内容根（独立 `HwndSource`）与目标控件执行 `UpdateLayout()`，仅刷新宿主 `Window` 不能保证弹层坐标就绪（反例：#403 `MainTagLifecycleAndPickerScenario.WithPopupPointerHover` 与 #404 `ThemeLayeredControlSurfaceScenario.VerifyHighContrastAndRestore`）。
- 探针收尾漏掉的状态记为缺陷，即使按当前顺序后面的探针碰巧通过。

反例：悬浮窗 `ProbeKeyboardFocusScenarios` 在展开的快速新增表单里沿 Tab 走一圈，命令区 `FloatingNotesCommandScroller` 被带着滚下约 78 DIP，收尾只调了 `SetQuickAddExpanded(false)`。下一个探针 `ProbeBottomCommandScenarios` 点开表单时，命令区回到旧偏移，表单顶部卷出视口，`ToggleExpandsWithFilterTags` 报错；v68 基线因此连败两次，最后在收尾先调 `ScrollToHome()` 才修好。#370 首轮 `BaselineGenerate` 亦因探针内动画偏好作用域晚于高对比度作用域释放而在严格自检失败。

## 系统高对比度交互态的前景与背景按同一系统表面配对

Windows 高对比度主题下，`SystemColorRole.Window` 与 `SystemColorRole.Control` 不保证同色（经典「高对比黑」里两者碰巧均为 `#000000`，而在自定义或浅底高对比主题里 `Control` 与 `Window` 可呈现不同底色）。交互控件在常态、悬停、按下或键盘聚焦触发器中切换背景画刷时，若前景仍保持 `WindowText` 而背景切到映射到 `Control` 的画刷（或反之），在 `Window != Control` 的系统主题下就会出现底色跳变与对比度失配。

- diff 新增或修改带悬停 / 键盘聚焦背景触发器的控件样式（如幽灵按钮、行内动作、列表项、分段胶囊）时，逐态核对前景与实际最顶层可见背景层（如叠在 `Surface` 之上的 `FocusCapsule`）的 `SystemColorRole` 是否成对（`Window` 配 `WindowText`、`Control` 配 `ControlText`、`Highlight` 配 `HighlightText`）；日间消费 `Control` 角色悬浮色而前景属 `WindowText` 时，须在 `ApplicationTheme.IsSystemContrast == true` 触发器中显式切回 `Window` 角色背景资源。
- 验证代码断言高对比度交互态时，注入 `Window != Control` 的自定义高对比调色板，并对最终呈现在用户眼前的顶层可见 `Border`（而非被上层同尺寸容器遮住的底层 `Surface`）取值；仅测单一黑底调色板或读被遮挡层的记为缺陷。

反例：#370 提醒中心第二行幽灵延伸按钮（「完成便签 / 打开来源」）前景绑定 `InlineActionEditBrush`（`WindowText`），悬停与键盘聚焦背景复用 `OverlayHoverBrush`（`Control`）。经典高对比黑下 `Window` 与 `Control` 同为纯黑，常规高对比探针与读底层 `Surface` 的断言均未报警；改用 `Window != Control` 调色板并检查顶层 `FocusCapsule` 后暴露表面分裂，`87f8e64` 为幽灵模板补充 `contrastHoverBackgroundKey: "SecondaryCapsuleHoverBrush"`（`Window`）才闭合。

## 进程级静态事件与 LayoutUpdated 订阅在完成、中断与卸载时配对注销

挂载在控件、控制器或验证夹具上的进程级静态事件（如 `ApplicationTheme.PaletteChanged`、`SystemEvents.*`、`CompositionTarget.Rendering`）以及视觉树 `LayoutUpdated` 会把订阅者钉成强引用根或高频回调源；控件离开可视化树、窗口关闭或动画中断后，订阅者与整棵子树都无法回收，且后续触发还会回调到已失效元素。产品源码中的静态事件与按目标接收方区分的 `LayoutUpdated` 配对退订同时由 Tooling 的 `csharp:paired-event-unsubscriptions` 静态守卫检查。

- diff 新增进程级静态事件或 `LayoutUpdated` 订阅时，核对是否在所有终结路径（正常完成、取消/中断、控件 `Unloaded` 或窗口 `Closed`）对同一目标接收方配对注销，或改用不持强引用的弱订阅；只注销其中一条路径或错配目标接收方的记为缺陷。
- 复用同一控制器对象重复附着时，确认不会叠加重复订阅，重附着前先清理旧订阅或幂等去重。

反例：#306 `ScrollBarMotionController` 在附着滚动条时订阅 `ApplicationTheme.PaletteChanged`，只依赖控件存活期刷新画刷，未在 `Unloaded` 卸载路径配对注销；控件移除后仍被主题静态事件强引用。`1f89a0e` 补齐 `Unloaded` 注销与重新加载重订阅后消除泄漏。

## 多字段校验局部修正只清除已通过字段的错误态

表单同时存在多个受校验字段（如起止时间、日期加时间、名称加数值）时，用户通常逐项修改。任一字段输入变更就一把清空整组错误态，会让另一个仍处于非法值的字段失去红框与错误提示，形成「看起来已修好、提交却仍失败」的假通过状态。

- diff 在输入变更处理器里清理 `InputErrorState` 或表单错误文案时，核对是否只清当前被修改且已合法（或等待重新提交）的单个字段，不连带清掉其他仍非法兄弟字段的错误态。
- 联合规则（例如「结束时间晚于开始时间」）只在联合条件本身恢复合法时清除联合错误，同时保留各字段独立格式错误。

反例：#313 表单错误边框扩展到成对输入字段后，修改其中一项的局部修正分支一并清除了另一项仍非法字段的 `InputErrorState` 边框，导致非法兄弟字段静默恢复常规边框。`1f89a0e` 改为按字段独立评估并仅清除已通过字段后修复。

## 滚动视口边缘渐隐遮罩与内部粘性置顶锚点解耦

WPF 在 `ScrollViewer` 的 `PART_ScrollContentPresenter`（或其父容器）上挂载 `LinearGradientBrush` `OpacityMask` 时，会先将整个子树合成为一张离屏表面，再按视口坐标乘以遮罩 Alpha。若子树内同时有元素通过 `TranslateTransform` 反向抵消滚动偏移以“粘性置顶”在视口顶部，该置顶元素恰好落在顶缘低 Alpha 渐隐带内，会被遮罩一起半透明洗白；同时若粘性元素自身带内缩边距或圆角，滚入其后方的正文还会在顶距与圆角缝隙露出残字。

- diff 为包含粘性置顶头（日期条、分组标题、固定表头）的滚动区挂载或修改边缘渐隐 `OpacityMask` 时，核对置顶锚点是否位于渐隐遮罩宿主之外，或遮罩渐隐起点是否已下移至置顶锚点底沿下方，确保置顶元素保持 `100%` 不透明度。
- diff 实现子树内 `TranslateTransform` 粘性置顶时，核对是否配有同宽度、同卡片/画布不透明底色且同步位移的顶缘护板遮住内顶沿与圆角缝隙，防止正文半行残字穿透。

反例：`FloatingWindow.ScrollContext.cs` 在 `PART_ScrollContentPresenter` 上挂了顶缘 `18` DIP（`40% → 100%` Alpha）渐隐遮罩，而 `FloatingWindow.Notes.cs` 的 `UpdateNoteDateStampStickyOffsets` 把 `18` DIP 高、带 `9` DIP 顶距的绿色日期条用 `TranslateTransform` 钉在视口顶缘；结果长便签滚到底部时（`v87` `long-notes-day-bottom.png`），置顶日期条整体被洗白发虚，且上方 `9` DIP 缝隙漏出半截汉字残影（#365）。

## 面板子项原位重锚定保持幂等，装饰图退出读屏树

- diff 在 `Panel.Children` 中重排已有子项相对锚点的位置时，禁止先取 `IndexOf(anchor)` 再 `Remove(child)` 后直接用旧索引 `Insert`：当 `child` 原先位于 `anchor` 之前时，移除会使 `anchor` 索引前移 1 位，导致同一调用每次刷新奇偶互换视觉树与键盘 Tab 顺序。须先移除再重新计算 `IndexOf(anchor)`（如幂等辅助 `MoveChildBefore`），已紧邻锚点前则直接跳过（反例：#410 首轮基线暴露 `MainWindow.xaml.cs` 的 `MoveChild` 致 `CrossInterfaceKeyboardOrder` 奇偶翻转，由 `24299e4` 修复）。
- 纯装饰性角色插画或空态贴图禁止直接用普通 `<Image>` 落入 UIA 树，统一使用 `SilentDecorativeImage`（`OnCreateAutomationPeer()` 返回 `null`）避免屏幕阅读器误朗读装饰节点，并由 Tooling 的 `xaml:no-raw-decorative-image` 静态守卫检查（反例：#408 `CountdownEmptyMascot`/`NotesEmptyMascot` 曾进入 UIA 树，由 `b99679a` 修复）。

## 进程入口迁移保留完整异常与收尾边界

- diff 迁移进程入口、报告宿主或启动/关闭逻辑时，逐项对照初始化、设置快照、正常输出、`catch` / `finally`、全局异常处理器、退出码和资源释放；任一项留在旧入口或改变顺序都记为缺陷。
- 同步 `catch` 能包住主流程不等于边界等价：检查 `try` 之前的初始化、`finally` 内的恢复，以及 Dispatcher、AppDomain、后台任务异常是否仍产生既定错误输出和日志。用对应失败路径的行为测试证明，不以成功路径通过代替。

## 发布包格式变更同时迁移全部生产者与消费者

- diff 改变包内文件、清单或安装前置条件时，先列出全部包生成入口、安装/验证消费者和文档命令，逐项证明它们使用同一新格式；真实安装探针、本机安装说明和 CheckOnly 都属于验收面，漏项记为缺陷。
- 至少用真实打包→解包→CheckOnly 行为覆盖改动、多出、缺少文件；已有真实安装 Prepare 入口时还要跑 Prepare→DryRun。不能只验证部署主路径，也不能通过绕过新完整性门让旧消费者继续通过。

## 用户文本彩色 Emoji 展示、安全截断与 TextBox 叠层保活

WPF 内置文本引擎会把 `Segoe UI Emoji` 的彩色字体层退化成前景色单色轮廓；`ColorEmojiText` 在命中彩色字符时改用 `InlineUIContainer` 填充 `Inlines`，这会清空 `TextBlock.Text` 并在 `CharacterEllipsis` 截断或 UTF-16 代理对切片时引入隐蔽边界。静态代码检查无法区分 UI 装饰铬与用户输入的倒计时标题、便签正文或标签名，评审时逐项核对：

- diff 新增或修改展示用户输入文本的 `TextBlock`（标题、便签正文、标签芯片、筛选/搜索摘要、撤销条、提示语、确认框或提醒标题）时，确认走 `ColorEmojiText.SetText` / `ColorEmojiText.Content` 与 `ColorEmojiText.TruncateSafe`，不用裸 `TextBlock.Text` 赋值或按 UTF-16 `char` 下标 `Substring` 拆裂代理对；纯 UI 装饰符号（`♡`、`✓`、`✕`、`→`）与 `U+FE0E` 文本变体保持单色。
- 对已接入 `ColorEmojiText` 的 `TextBlock` 做空态隐藏、文本比较或屏幕阅读器播报时，读取 `ColorEmojiText.GetSourceText` 或同时在 XAML 触发器检查 `ColorEmojiText.HasColorEmoji == False`（不能只看 `TextBlock.Text == ""`）；`UiAccessibility.Announce` 的纯文本路径须保留字面 `target.Text = text` 以满足 `#216` 合同。
- 在 `TextBox` 上叠加 `Adorner`（如 `ColorEmojiTextBoxBehavior`）时，直接装饰 `PART_ScrollContentPresenter` 内的 `TextBoxView`，并在 `ApplicationTheme.PaletteChanged` 后核对装饰器存活状态（`AdornerLayer.GetAdorners`）加 `DispatcherPriority.Render` 延迟重同步，防止高对比度切换静默丢层（反例：2026-12-18 `ColorEmojiRenderingScenario` 高对比度实拍初版装饰 `ScrollContentPresenter` 致 `pinkPixels=0`）。

## 列表渲染与来源揭示消费已排序投影，拖拽期间阻断并发快捷键与结构刷新

基础设置数组（`Settings.Countdowns` / `Settings.Notes`）保留稳定存储顺序，用于提醒中心同计划时刻平局排序和删除撤销原位索引；所有面向用户的列表渲染——包括提醒中心「打开来源」临时揭示分支——必须消费工作区已排序投影（`snapshot.AllCountdowns` / `snapshot.VisibleCountdowns` / `snapshot.AllNotes`），禁止直接从原始 `Settings.Countdowns` 筛选渲染，否则在自定义排序或存在早建已到期记录时会打乱顺序并破坏「未到期总在已到期之前」硬分区。

- diff 修改列表渲染或临时来源揭示逻辑时，核对数据源是否为工作区已排序投影，并用「基础存储序含更早创建的已到期项 + 自定义未到期顺序」反例验证硬分区与主角归属不退化。
- diff 在列表上引入多步指针拖拽（暂缓每秒刷新重建）时，核对全局快捷键守卫（`MainShortcutScopeIsSafe`）在拖拽活跃期返回 `false`，且工作区变更回调（`RefreshAll`）对非 tick 的列表结构变化（新增/删除/改名/改期/改序/筛选）立即取消拖拽，防止陈旧拖拽预览在松手时覆盖刚撤销或后台提交的数据；同时保留单纯每秒时间 tick 不打断拖拽的契约。

反例：PRD #411 独立代码审查发现 `MainWindow.xaml.cs` 的 `RenderCountdowns` 在 `_reminderSourceCountdownId != null` 时从 `snapshot.Settings.Countdowns` 筛选，导致自定义顺序下点「打开来源」退回创建顺序并把早建已到期项排到未到期之前；同次审查发现拖拽期间 `Ctrl+Z` / `Ctrl+2` / `Ctrl+F` 未被 `MainShortcutScopeIsSafe` 拦截且外部新增倒计时未取消拖拽，已于 `352d0d6` 修复并补齐实窗回归。

## 跨 DPI 与几何验证禁止同义反复自证

向运行中窗口注入 `WM_DPICHANGED` 或工作区变化时，若测试辅助始终按 `current * factor` 构造理想 `suggestedRect`，且断言只读逻辑 `ActualWidth`/`ActualHeight`，测试就退化为对测试夹具算术的自证，无法拦住 Windows `SetDisplayConfig` 在透明分层窗（`AllowsTransparency="True"` / `WS_EX_LAYERED`）上下发缩水矩形或物理 HWND 与固定画布失配的问题。固定尺寸透明窗的 XAML 锁尺与物理对账接线已由 Tooling 的 `xaml:transparent-fixed-window-dpi-guard` 静态守住；验证代码本身是否同义反复需在评审时判断：

- diff 新增或修改跨 DPI / 跨屏几何验证时，核对是否包含至少一条**对抗性缩水或错算输入**（如缩小版 `suggestedRect`、外部 `SetWindowPos` 后发 `WM_DISPLAYCHANGE`），并同步核验 Win32 物理 `GetWindowRect` 与内容/装饰元素边界不被硬切；仅注入理想比例矩形或仅断言逻辑宽高的记为缺陷。

反例：`FloatingWindow` 在 144 DPI 启动后经系统 `SetDisplayConfig`（`Display 4107`）切至 120 DPI 时缩成 `542×407 px`（二次缩放 `120/144`），右侧库洛米（`DuskStation` 右沿 `507 DIP`）与底部被窗口边界硬切；原有 `CrossDpiScreenReaderAndHighContrastScenario` 因只调用等比 `InjectDpiChangeForValidation` 且只看逻辑宽高、14 张视觉基线又全为冷启动单 DPI，未能拦下。现已在 `FloatingWindow` 锁定 `520×390` 并接入 `GetWindowRect`/`SetWindowPos` 物理对账，并补齐对抗性缩水矩形与外缘像素防裁切回归。
