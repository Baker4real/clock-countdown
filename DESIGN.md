---
type: reference
title: 暮蓝金霞设计系统
tags: [design-system, notes, wpf, dusk-blue-gold, single-day-theme]
intent: 固化单一日间「暮蓝金霞」方向的视觉、组件、跨窗映射与主题契约，作为全应用七大表面实现与视觉验收的唯一依据。
---

# 暮蓝金霞

## 1. 视觉主题与氛围

「暮蓝金霞」是应用全部七处表面（悬浮窗 `FloatingWindow`、管理窗口 `MainWindow`、提醒中心 `ReminderWindow`、提醒规则编辑器 `ReminderRulesEditorWindow`、确认对话框 `ConfirmationDialog`、设置恢复与单实例激活窗 `SettingsRecoveryWindow` / `InstanceActivationFailureWindow`、托盘菜单 `TrayIconHost` 及共享弹层/日历/滚动条/错误与提示）的唯一视觉方向：薄雾紫 `#EEEAF9` 与珍珠白 `#FFFEFD` 清透海岸层次、暮蓝墨 `#313456` 与站台靛 `#484371` 沉稳读数与釉面主行动、珐琅玫红 `#AD304B` 关键秒位强调、霞金 `#FFE2A4` 晚霞点缀、危险深红 `#992E3D` 独立风险反馈，配海岸冷紫与轻瓷结构层。界面面向每天反复查看倒计时和便签的使用者，优先让人一眼读出「还剩多久」「还有什么没做完」，分层海湾与三丽鸥玩偶装饰只承担情绪价值，不抢走注意力。

设计读取：这是桌面时间与便签管理控件，面向高频工作台使用者，用暮蓝金霞海湾氛围、珍珠白/薄雾紫表面、站台靛釉面主行动、海岸冷紫边界与圆角分段控件表达，保留项目既有的分层海湾与三只三丽鸥玩偶（玉桂狗、美乐蒂、酷洛米）视觉锚点，以及用户已有四色标签创建色板与历史标签颜色。

已退役方向：旧版「暖纸时间轴」（方向 B）与旧版「便签暖粉日间」（#407 随 PRD #377 全应用统一退场）均不再作为现行视觉主题；旧暖粉专属画刷、无消费者死资源键及 6 张旧暖粉贴图（`component-day-*.png` ×4、`main-*-scene-day.png` ×2）已退出生产代码、发布包载荷与现役基线 `sourceBinding`，并于 #417 连同两套旧暖粉逐像素门禁一并从仓库移除。静态方向依据为 PRD #377 的 38 张方向稿（稿 01–38，见 §11）；真实 WPF 渲染与自动化行为事实是唯一验收依据。

拨盘：视觉冒险度 7/10（有明确海岸暮色记忆点，但控件形态仍是标准分段/单选/按钮）；动效强度 3/10（高频操作只保留短促、可中断的状态反馈，键盘与系统关闭客户区动画时即时到达终态）；信息密度 6/10（原生表格数字、分格与徽章提高扫读密度，卡片间保留呼吸）。

## 2. 色板与角色

应用固定为单一日间主题（「暮蓝金霞」）：没有夜间色板、没有自动/夜间模式、没有主题切换入口。旧设置中的 `Auto` / `Night` 偏好一律按日间解释。

#220/#304/#407：Windows 系统对比度适配不是应用主题，不提供应用内切换入口。系统开启对比度主题时，全部窗口与弹层/菜单把语义画刷投影到系统窗口底、文字、控件面、高亮、高亮文字和禁用文字；控件边界、焦点、文本选区、选中项及打开的弹层/菜单同样适配。玩偶、分层海湾插画与手写体装饰隐藏，悬浮窗透明装饰承载面改为系统窗口底；管理窗口顶部与底部装饰带占位（`MainDecorationBandSpacer`、`CountdownDecorationSpacer`、`CountdownDecorationBottomSpacer`、`NotesDecorationSpacer`）同步置为 `Collapsed`，命令栏与内容卡之间只保留 `SpacingBlockGap`（12 DIP）而不留空白带，并将释放的高度让给列表，关闭系统对比度后恢复原样。

运行中开关或更换系统配色立即更新既有界面（主题画刷整枚替换，见 §13.1），保留业务行、焦点、草稿与选区；后续打开的窗口也使用当前系统状态。关闭后恢复本文定义的暮蓝金霞原色、用户已有标签底色和装饰显示。此能力以运行态行为探针验收，不新建应用主题或单独视觉基线。

本节定义暮蓝金霞核心色板、海岸结构层与七大表面组件语义映射：现值以 `src/MinminCountdown/ApplicationTheme.cs` 的 `Tokens` 配色表为唯一真源，承载文字、图形或焦点的现值与对比度门槛见 §13.4，允许的同值 alias 见 §13.1。38 张静态方向稿仅用于视觉方向对齐，不作为像素门禁的期望值。

### 核心暮蓝金霞色板与海岸结构层

| 角色族 | 核心色值与 token | 跨七大表面职责 |
| --- | --- | --- |
| 核心主色 | 暮蓝墨 `#313456`（`DuskInk` / `Ink`）、站台靛 `#484371`（`PlatformIndigo` / `Body` / `MainActionFocus`）、珐琅玫红 `#AD304B`（`EnamelRose` / `PrimaryCountdownNumber`）、霞金 `#FFE2A4`（`SunsetGold`） | 主标题、正文、秒位与关键数字、单层键盘焦点、到站与晚霞点缀 |
| 核心表面与危险 | 薄雾紫 `#EEEAF9`（`LavenderMist` / `Canvas` / `Background` / `ReminderPage` / `StatusBar`）、珍珠白 `#FFFEFD`（`Pearl` / `Card` / `Panel` / `OverlaySurface` / `ReminderCard` / `MainActionText`）、危险深红 `#992E3D`（`DuskDanger` / `Danger` / `InlineActionDanger`） | 窗口画布、卡片与弹层/菜单纸面、主按钮浅白文字、删除与校验错误独立语义 |
| 海岸结构层 | 冷紫边 `#D2CCE2`（`MainCoastEdge` / `PeachLine` / `WhisperBorder` / `OverlayBorder`）、柔字 `#595675`（`MainCoastMuted` / `Muted`）、过期底 `#F6F4FA`（`MainCoastExpired` / `Expired`）、输入槽边 `#807B96`（`MainCoastField` / `ControlBorder` / `InputSlotBorder`）、轻瓷 `#F9F8FE`（`MainCoastCeramic` / `CardAlt` / `SecondaryCapsule`）、悬停雾紫 `#E0DAF1`（`MainCoastTint` / `OverlayHover` / `SegmentSelected`）、釉面顶/底 `#585383` / `#403969`（`EnamelTop` / `EnamelBase` / `MainAction`）、釉面足 `#2C254E`（`MainEnamelFoot`） | 卡片/弹层/菜单分隔边、辅助文字、到期弱化底、输入与次级胶囊边界、下拉/菜单/日历悬停、主按钮微渐变与底座 |

### 七大表面组件映射（#407 跨窗核对）

| 表面 | 画布与卡片 | 文字与结构边 | 主次操作与危险反馈 | 弹层/菜单与滚动条 |
| --- | --- | --- | --- | --- |
| `FloatingWindow` | 分层暮色海湾 + `FloatingVectorCardBrush`（`#EBFFFEFD` 12 DIP） | `DuskInk` / `PlatformIndigo` / `EnamelRose` 秒位 / `MainCoastMuted` | 釉面靛主行动与激活页签、轻瓷次按钮（含筛选空态「清除筛选」）、居中 319 DIP `FloatingNoteEntry` | 原生 `MotionContextMenu` 便签「…」菜单、共享标签选择器与局部 4 DIP 滚动条 |
| `MainWindow` | 顶部暮色海岸页头 + `Pearl` 画布/便签卡、`Expired` 过期底 | `DuskInk` / `PlatformIndigo` / `MainCoastEdge` 1 DIP 结构线 | 釉面靛主行动、轻瓷次胶囊、双幽灵行内编辑/删除、海岸轻瓷筛选未选芯片 | 筛选/标签管理/显示设置三大业务弹层（珍珠白 + 冷紫边 + `#1E313456` 阴影）、4→10 DIP 共享滚动条 |
| `ReminderWindow` | `LavenderMist` 页底 + `Pearl` 12 DIP 单层卡片（外 12 / 内 8 同心圆角） | `DuskInk` 标题 / `MainCoastMuted` 计划时间 / `WarningTint`+`WarningAccent` 相对时间 | 釉面靛「知道了」、轻瓷「稍后提醒」、透明幽灵第二行「完成便签 / 打开来源」 | 稍后提醒 `MotionContextMenu`（珍珠白 + 冷紫边 + 雾紫高亮）、外置窄轨 4→10 DIP 滚动条 |
| `ReminderRulesEditorWindow` | 顶部海岸裁剪景 + `LavenderMist` 页底 + `Pearl` / `MainCoastCeramic` 卡片 | `DuskInk` / `PlatformIndigo` / `MainCoastField` 输入边 | 仅窗口级「完成」釉面靛主行动，表单提交与取消均为轻瓷次按钮 | 共享主题下拉与单框 8 DIP 日期选择器、共享 4→10 DIP 滚动条 |
| `ConfirmationDialog` | `LavenderMist` 底 + `Pearl` 取消钮（`SizeToContent.Height`，144 DPI 2–4 行零滚动条） | `DuskInk` 标题 + `PlatformIndigo` 24 DIP 行高正文 + 语义圆标 | 安全默认「取消」轻瓷/珍珠白；危险删除/退出 `#992E3D` 配 `#FFFEFD` 白字，完成确认 `#403969` 配 `#FFFEFD` 白字；单层 `MainActionFocus` 焦点环 | 超长正文启用共享暮蓝 `ScrollBar` 样式，支持系统高对比度往返 |
| `SettingsRecoveryWindow` / `InstanceActivationFailureWindow` | `LavenderMist` 底 + `FloatingCoastRule` 原生 1 DIP 边（回退 8 DIP 圆角单框） | `DuskInk` / 错态 `DuskDanger` 标题 + `PlatformIndigo` 25 DIP 正文 | 釉面靛主按钮与珍珠白次按钮，统一 `RadiusControl` 8 DIP 圆角与 2 DIP `EnamelBase` 焦点环 | 无弹层；恢复结果状态行用 `DuskInk` 在浮窗首行礼貌播报 |
| `TrayIconHost` 托盘菜单 | 珍珠白 `OverlaySurface` + 1 DIP 冷紫 `OverlayBorder` + `#1E313456` 阴影 | `DuskInk` 常规项 + 1 DIP 冷紫分隔线 + `DuskDanger`「退出」 | 普通项悬停/键盘高亮为雾紫 `#E0DAF1` + 暮蓝墨 `#313456`（8.81:1）；危险「退出」为深红 `#992E3D` + 珍珠白 `#FFFEFD`（7.41:1） | `SharedMenuStyles` 全局统一；高对比下切至系统 `Highlight` / `HighlightText` |

### 画布与表面

| 角色 token | 用途 |
| --- | --- |
| `CanvasBrush` | 主窗口/次级窗口页面画布薄雾紫底（`#EEEAF9`）；管理窗口内容区局部映射 `PearlBrush`（`#FFFEFD`） |
| `BackgroundBrush` | 悬浮窗底与确认框/启动窗薄雾紫画布底（`#EEEAF9`） |
| `CardBrush` | 主窗口区块卡、确认框浅按钮与规则预览表面（珍珠白 `#FFFEFD`） |
| `PanelBrush` | 内嵌输入面、白纸便签卡、规则编辑器引导与表单卡（珍珠白 `#FFFEFD`） |
| `CardAltBrush` | 次级区块表面、筛选未选芯片与普通静态浅槽底（海岸轻瓷 `#F9F8FE`） |
| `OverlaySurfaceBrush` / `OverlayBorderBrush` / `OverlayShadowBrush` | 四大业务弹层、下拉、日历与共享菜单的珍珠白表面（`#FFFEFD`）、1 DIP 冷紫细边（`#D2CCE2`）及暮蓝弥散阴影（`#1E313456`）；透明安全槽为左右 10、上 6、下 14 DIP |
| `OverlayHoverBrush` | 下拉选项、日历天/月/年未选中悬停、托盘/共享菜单普通高亮及提醒中心幽灵延伸动作悬停/聚焦的雾紫浅底（`#E0DAF1`） |
| `FloatingVectorCardBrush` | 悬浮倒计时次项与便签卡的半透明珍珠白矢量衬底（`#EBFFFEFD`），12 DIP 圆角配 1 DIP `WhisperBorderBrush` |
| `MainPrimaryCountdownTopBrush` / `MainPrimaryCountdownMiddleBrush` / `MainPrimaryCountdownBottomBrush` | 首条未到期倒计时主角卡的暮色霞光三段水平渐变端点（`#E4DEFB → #F6E6ED → #FFE4D4`）；已到期项不套用 |
| `EmptyStateHaloBrush` / `CompletedNoteStrikeBrush` | 双工作区空态 136 DIP 珍珠白光晕、已完成便签 1 DIP 半透明柔紫灰细删除线（`#80595675`） |
| `CharacterPanelBrush` | 兼容保留的已折叠容器语义（`#EEEAF9`） |
| `StatusBarBrush` | 窗口底部状态条薄雾紫底（`#EEEAF9`） |

### 文字与结构线

| 角色 token | 用途 |
| --- | --- |
| `InkBrush` / `DuskInkBrush` | 主文字、区块标题、列表标题、提醒中心标题与来源标签（暮蓝墨 `#313456`） |
| `BodyBrush` / `PlatformIndigoBrush` | 正文、卡片副标题、字段标签、确认框正文（站台靛 `#484371`） |
| `MutedBrush` / `MainCoastMutedBrush` | 辅助文字、占位文、单位字、时间戳、数量（柔紫灰 `#595675`） |
| `PeachLineBrush` / `MainCoastEdgeBrush` | 1px 结构边界、区块分隔线与原生 DWM 边色（冷紫边 `#D2CCE2`） |
| `ControlBorderBrush` / `MainCoastFieldBrush` | 复选框、单选圈、筛选芯片、输入槽与滚动条的高辨识边界角色（`#807B96`，系统对比度下映射 `WindowText`） |
| `WhisperBorderBrush` | 三级边界第一级：静态轻卡、分段槽、共享矢量卡、提醒中心条目卡外框及中部水平分隔线的容器柔边（`#D2CCE2`） |
| `SecondaryCapsuleBrush` / `SecondaryCapsuleBorderBrush` | 三级边界第二级：次级软胶囊常态轻瓷填充（`#F9F8FE`）与冷紫细边（`#807B96`） |
| `SecondaryCapsuleHoverBrush` / `SecondaryCapsuleHoverBorderBrush` | 次级软胶囊悬停升亮珍珠白填充（`#FFFEFD`）与站台靛边（`#484371`）；`SecondaryCapsulePressedBrush` 为雾紫按压填充（`#E0DAF1`） |
| `InputSlotBrush` / `InputSlotBorderBrush` / `InputSlotInsetBrush` | 三级边界第三级：纯白输入内槽（`#FFFFFF`）、海岸输入槽边（`#807B96`）与顶缘 1 DIP 雾紫微内凹层（`#E0DAF1`） |
| `InputSlotHoverBorderBrush` | 输入槽悬停边（釉面顶 `#585383`）；有效键盘焦点由 `MainActionFocusBrush`（`#484371`）承担 |
| `ActiveBrush` / `EnamelBaseBrush` | 悬停与按压反馈、非输入控件的键盘焦点边界、复选与单选的选中图形（釉面底 `#403969`） |
| `ActiveHoverBrush` | 未选中页签、已激活的筛选命令等悬停时的深暮蓝边（`#313456`）；输入槽悬停用 `InputSlotHoverBorderBrush` |
| `SelectionBrush` | 文本选区高亮（独立语义色，#151，暮紫 `#635495`）：按 `0.4` SelectionOpacity 合成在白纸输入面上肉眼可辨；不得复用 1px 结构线色 |
| `WorkspacePanelBrush` / `WorkspacePanelLineBrush` | 主窗口装饰带以外的透明面板底与边界（`#00FFFEFD` / `#00D2CCE2`） |

### 强调与控件

| 角色 token | 用途 |
| --- | --- |
| `MainActionBrush` / `MainActionTopBrush` | 主行动纯色语义底端（`#403969`）与顶端（`#585383`）；勾选、日历等继续消费冻结纯色画刷 |
| `MainActionGradientBrush` | 主按钮实际表面的冻结纵向微渐变：顶部 `#585383` 至底部 `#403969`，圆角内顶缘叠 1 DIP `MainActionInnerHighlightBrush`（`#14FFFFFF`） |
| `MainActionHoverBrush` / `MainActionHoverTopBrush` | 主行动悬停底端（`#484371`）与顶端（`#585383`）；按钮表面使用 `MainActionHoverGradientBrush`（`#585383 → #484371`），叠加 `#1EFFFFFF` 悬停高光后实测最亮端仍 ≥ 5.2:1 |
| `MainActionPressedBrush` / `MainEnamelFootBrush` | 主行动按压暮蓝墨（`#313456`）与管理窗釉面按钮底足（`#2C254E`） |
| `MainActionTextBrush` | 主行动按钮珍珠白文字与图标（`#FFFEFD`）；常态最亮端对比度 `6.9957`、底端 `10.3860`，悬停最亮端 `6.9957`（叠加高光后 ≥ 5.2），均远超 5.1:1 |
| `MainActionFocusBrush` | 文本框、下拉框、日期框、主操作按钮、确认框按钮与浮窗选中胶囊的单层 2 DIP 站台靛键盘焦点边（`#484371`） |
| `PinkAccentStrongBrush` | 悬浮窗实心主按钮（「＋ 添加便签」）与悬浮窗激活分段胶囊；与 `MainActionBrush` 共用站台靛釉面底（`#403969`） |
| `PinkTintBrush` | 主窗口顶部激活页签滑动胶囊底（雾紫 `#E0DAF1`） |
| `PinkTintSoftBrush` | 提醒中心倒计时来源图标霞玫薄底与幽灵删除悬停柔底（`#F6E6ED`；管理窗与规则编辑器局部映射 `MainCoastCeramicBrush`） |
| `PinkBlockBrush` | 主项数字色块雾紫底（`#E0DAF1`） |
| `SecondaryBlockBrush` | 次项数字色块轻瓷底（`#F9F8FE`） |
| `PrimaryCountdownNumberBrush` / `EnamelRoseBrush` | 悬浮窗秒位与主项分格数值的珐琅玫红强调色（`#AD304B`） |
| `FloatingDayPrimaryCountdownAccentBrush` | 悬浮窗主项左强调轨（`#AD304B`）；不得复用玩偶阴影资源 |
| `PeachTintBrush` | 便签页激活分段滑动胶囊与选中筛选芯片的淡薰衣草底（`#E5DFFD`） |
| `SegmentSelectedBrush` / `SegmentSelectedForegroundBrush` | 分段选中底（`#E0DAF1`）与暮蓝墨文字（`#313456`） |
| `PeachRailBrush` | 激活分段胶囊左强调轨、已激活的筛选命令边框、选中筛选芯片的描边与勾号、日期分组标题圆点（暮紫 `#635495`） |
| `PeachBadgeBrush` / `PeachBadgeMutedBrush` | 激活分段数量徽章底（`#D5CCF3`，文字 `InkBrush`）与未激活分段数量徽章底（`#EEEAF9`，文字 `BodyBrush`） |

### 便签与提醒

| 角色 token | 用途 |
| --- | --- |
| `NoteBrush` / `NoteWhiteBrush` | 便签卡片珍珠白底（`#FFFEFD`），边界用 `NoteLineBrush` / `PeachLineBrush`（`#D2CCE2`） |
| `NoteTimelineBrush` | 便签日期轨道的 1px 冷紫线（`#D2CCE2`） |
| `NoteActiveRailBrush` / `NoteCompletedRailBrush` | 日期轨道上未完成（`#635495`）/ 已完成（`#595675`）便签的轨道标记 |
| `DangerBrush` / `DuskDangerBrush` | 删除文字与图标、确认框危险主钮、字段错误文字与出错字段边框（危险深红 `#992E3D`），与站台靛主行动和焦点明确区分 |
| `SuccessBrush` | 完成/成功语义（`#484371`） |
| `StatusSuccessBrush` | 管理窗口真实操作成功的温润森绿文字（`#2F6B4F`）；停留 3 秒后经 200ms 淡出，悬停/焦点暂停，错误常驻 |
| `InlineActionEditBrush` / `InlineActionDangerBrush` | 管理行「编辑 / 删除」双幽灵动作及提醒中心第二行「完成便签 / 打开来源」幽灵延伸动作的常态站台靛（`#484371`）与危险深红（`#992E3D`）图文；常态透明零外框，hover/focus 浮现雾紫/柔底胶囊 |
| `ExpiredBrush` / `MainCoastExpiredBrush` | 已到期倒计时弱化冷紫浅底（`#F6F4FA`） |
| `TagBrush` / `TagPalettePeachBrush` / `TagPaletteNoteYellowBrush` / `TagPaletteCoralBrush` | **用户已有四色标签创建色板（绝不改写）**：暖白 `#FFF7E8`、蜜桃 `#FBAE90`、便签黄 `#FEF5DC`、珊瑚 `#F9DFDB`，以及持久化磁盘 `Tags[].Color` 完整保留 |
| `TagChipTextBrush` / `TagChipBorderBrush` | 记录上的共享标签芯片暮蓝墨文字（`#313456`）与 1 DIP 冷紫细边（`#D2CCE2`），系统对比度下均映射 `WindowText` |
| `WarningAccentBrush` / `WarningTintBrush` | 提醒中心发生项相对时间徽章琥珀文字/图标（`#AD4A10`）与浅底（`#FDEDD8`，对比度 4.86:1） |
| `ReminderCardBrush` / `ReminderPageBrush` | 提醒中心条目卡珍珠白底（`#FFFEFD`）配 1 DIP `WhisperBorderBrush` 冷紫柔边，页面薄雾紫底（`#EEEAF9`），原生窗铬外缘请求 1 DIP `MainCoastEdge` 冷紫边 |
| `SourceNoteIconBrush` | 提醒中心便签来源图标雾紫底（`#E0DAF1`）；倒计时来源图标用 `PinkTintSoftBrush` 底加 `EnamelRoseBrush` 玫红边 |
| `DecoTextBrush` / `DecoTextSoftBrush` | 主窗口与悬浮窗手写体装饰文案（`#807B96` / `#595675`，装饰类，§13.5） |

### 日期印记 pastel 轮换

| 角色 token | 用途 |
| --- | --- |
| `StampPinkBrush` / `StampPinkTextBrush` | 粉色印记底（`#FEEFF1`）/ 当日数字（`#D41F57`） |
| `StampBlueBrush` / `StampBlueTextBrush` | 蓝色印记底（`#EEF5FE`）/ 当日数字（`#1D6BB0`） |
| `StampGreenBrush` / `StampGreenTextBrush` | 绿色印记底（`#EDF6E8`）/ 当日数字（`#26732D`） |

分层海湾与三只玩偶（`assets/floating-plush/dusk-{bay,tram,cinnamoroll,mymelody,kuromi,petals}.png`）是随包版本化的 raster 资产，来源与合成契约见[素材说明](assets/floating-plush/SOURCES.md)。#407 起旧暖粉 6 张单层贴图（`component-day-*.png` ×4 与 `main-*-scene-day.png` ×2）已退出运行时加载与发布载荷，#410 移出现役 `sourceBinding`，并于 #417 连同两套旧暖粉逐像素脚本一并从仓库移除。

标签颜色规则（#407 显式保留）：新标签名称下方依次列出暖白 `#FFF7E8`、蜜桃 `#FBAE90`、便签黄 `#FEF5DC`、珊瑚 `#F9DFDB` 四个单选圆点（由独立 `TagBrush` / `TagPalette*Brush` 令牌提供，不随暮蓝金霞换肤而改写）。每色有中文可访问名，可点击或用方向键切换，选中标记与键盘焦点分别可辨。新建时保存所选颜色；打开管理弹层、新建或删除成功后按现有标签数重算默认色，**绝不改写磁盘已有 `Tags[].Color`**。

标签管理行、筛选中的具体标签和三处标签选择器（倒计时、便签、悬浮快速新增）在名称前显示 `10 × 10 DIP` 色块，圆角 3 DIP、`ControlBorderBrush` 细边 1 DIP。色块按已保存颜色填充，缺失或无法解析时回退 `TagBrush`；筛选的「无标签」没有色块，具体标签的帮助文本说明颜色。系统对比度下，色块和单选圆点统一用系统控件底、窗口文字边，选中轮廓用系统高亮。

## 3. 排版规则

- 中文 UI 使用 `UiFontFamily`，按序 fallback：`Microsoft YaHei UI` → `Microsoft YaHei` → `DengXian` → `Segoe UI` → `Arial` → `sans-serif`。手写体装饰文案使用 `HandwrittenDecoFontFamily`，在手写字族之后复用同一尾部回退链；渲染不得依赖 webfont 或联网字体。用户输入与展示的彩色 Emoji 与彩色符号（如 `🌸`、`🎉`、`❤️`、`⭐`、`1️⃣`、ZWJ 与肤色变体等）经 Windows 原生 DirectWrite / Direct2D 彩色字体管线按原色呈现（输入槽保留原生 `TextBox` 与输入法合成，展示面保持透明/渐变底与完整可访问名），UI 装饰/图标与 `♡`、`✓`、`✕`、`→` 或显式 `U+FE0E` 文本变体保持暮蓝金霞单色。
- 数字使用表格数字（`Typography.NumeralAlignment=Tabular`）并保持半角；中西文与数字之间留自然空格。剩余时间、北京时间、截止时刻、月薪、今日已赚与数量文字均表格对齐；月薪与今日已赚使用同一套本地数字格式（N2，当前区域千位分隔 + 两位小数）。
- 表格数字专用字族例外（#148/#197）：数字色块数值和日期印记的数字统一使用 `NumeralFontFamily`（`Bahnschrift SemiCondensed` → `Bahnschrift` → `Microsoft YaHei UI` → `Microsoft YaHei` → `DengXian` → `Segoe UI` → `Arial` → `sans-serif`）并保持表格对齐；其余界面文字继续使用 `UiFontFamily`，单位字不使用该例外。
- 中文截止与日期在数字与「月」「日」之间留空格（如 `7 月 15 日 18:00`），两窗同一格式；本合同由倒计时截止行先行消费，便签日期由便签列表票消费同一格式（#153：日期选择器选中日期文本 `yyyy 年 M 月 d 日` 与便签列表组头、提醒摘要同套空格）。
- #225：可见日期统一由 Core `DateDisplay` 提供。完整日期为 `yyyy 年 M 月 d 日`，计划时间与规则摘要在完整日期后附 `HH:mm`，主窗口北京时间状态附 `HH:mm:ss`；截止行与便签下次提醒为 `M 月 d 日 HH:mm`。日期选择器绑定同一完整日期格式。便签组头保留今天／昨天前缀、同年省略年份、跨年显示年份和其余日期的 `· 周X`，既有中文空格不变。三行日期印记保留原设计；设置文件 `yyyy-MM-dd` 不属于显示格式，保持不变。
- 设计坐标字号统一收敛为约 `1.25` 比例的 `13 / 16 / 20 / 26 / 32` 阶梯：`13px` caption、`16px` body、`20px` H2、`26px` H1、`32px` display（display 只由管理窗口页面主标题消费）。原 `17px` 装饰与 `18px` 字段标签已并入阶梯；字段标签保持 SemiBold。
- 管理窗口等比收缩（#237）：在上述阶梯上整体落低一档——区块标题消费 `20px`（H2），列表条目、输入内容与便签日期组头消费 `16px`（body），字段标签、便签正文、「下次提醒」摘要（#227）、倒计时截止辅助行（#221）、便签批量操作栏（#235）、徽章、装饰文案与辅助文字消费 `13px`（caption）。`13px` 是关键文字下限，不再继续下探；悬浮窗与提醒中心、规则编辑器等次级窗口不随之降档。
- 主窗口的真实 DIP 布局以 `864 x 1000` 首选尺寸为设计基准与基线构图尺寸（由 `1165 x 1350` 按约 `0.74` 等比收缩，办公室 `1920 x 1080`@100% 工作区一屏放下、无纵向滚动）；窗口实际尺寸随所在显示器工作区收缩时（下限约 `720 x 560`，见 §8 #211）业务内容滚动而非缩放，字号阶梯始终直接以真实 DIP 渲染，不再经过整窗非整数 Viewbox 缩放。等比收缩只作用于布局尺寸：文字不低于 `13 DIP`、命中区不低于桌面紧凑下限 `24 DIP`，`1px` 线与 `2px` 焦点环不随比例缩细。日期与状态辅助文案只承担辅助扫读，关键状态不得再通过额外字号台阶挤入布局。
- 字重只用 Regular、SemiBold；层级主要靠位置、颜色和间距建立。区块标题、列表标题与选中态使用 SemiBold。
- 正文允许换行，标题和数量不换行；长便签由正文区域吸收宽度，操作区保持稳定尺寸（#249：便签卡标签排在正文与提醒摘要下方，不再挤窄正文，见 §4「便签卡与行内命令」）。

## 4. 组件样式

### 数字色块分格

剩余时间由“数值圆角色块 + 单位字”成对构成：

- 每个分格是圆角矩形色块，内部只放数值，色块外侧紧跟小号单位字（`天 / 时 / 分 / 秒`）。
- #229：悬浮窗省略值为 0 的“天”分格，保留小时、分钟、秒；天精度不足一天时显示“少于 1 天”，不留空列。非 0 天与管理窗口的领域格式保持原规则。
- 分格宽高比近似 `1:1` 偏竖长（AI 稿实测约 `64 x 96` px，宽高比约 `2:3`），圆角约为短边的 `1/4`；四个分格等距排布，分格横向间距约等于分格宽度的三分之一。
- 管理窗口与悬浮窗共用同一分格几何口径，各自保留坐标口径：悬浮窗按 `1:1` DIP（主项 `28 x 42`、次项 `20 x 30`），管理窗口按真实 DIP（主项 `38 x 57`、次项 `34 x 51`，数值字号主项 `20`、次项 `16`，分格间距统一 `10`，约块宽四分之一到三分之一）；长数值只加宽色块，不改竖长比例。
- 主项（列表第一项，含“距离下班”）的分格底为 `PinkBlockBrush`，数值为 `PrimaryCountdownNumberBrush`。
- 次项分格底为 `SecondaryBlockBrush`，数值为 `InkBrush`。
- 单位字始终为 `MutedBrush`，字号小于数值约 `1/3`，不进入色块。悬浮窗单位字使用 `TypeCaptionFontSize`；管理窗口单位字固定 `13 DIP`，不得靠缩小字号硬塞进剩余时间列；长剩余时间（如 `999 天`）先压缩分格内边距与分格间距，最后才在辅助下限档之上收缩数值字号。
- 悬浮窗倒计时表面为固定 `194 DIP` 右对齐列；分格后仍需完整单行显示，不得省略。
- 管理窗口普通主项数值实际渲染字号为 `20–22 DIP`，大于本行标题（`16 DIP`）。管理窗口色块使用完整 `228 DIP` 列（四分格次项在 `10 DIP` 间距下恰好需要 `226 DIP`，留 `2 DIP` 余量），四分格主项先将间距压至 `4 DIP`；悬浮主项必要时将间距压至 `2 DIP`，再对长数值执行已有有界字号适配（管理窗口下限 `13 DIP`）。两窗显式覆盖 `999 天 13 时 18 分 59 秒` 的真实色块单行、无裁切和标题层级。
- 悬浮主项在百万天数仍无法以 `12 DIP` 下限容纳时，先将分格内边距和组间距压至零，再适配数字字号；色块最小宽度、`13 DIP` 单位字和 `194 DIP` 列保持不变。最长截止日期在有滚动条时也保留至少 `2 DIP` 的文字测量余量。#247：管理窗口主项同一口径，百万天在 `13 DIP` 下限仍放不进 `228 DIP` 列时，先把分格内边距和组间距压至零，再适配数值字号；主项色块最小 `38 x 57`、`13 DIP` 单位字和 `228 DIP` 列不变。
- 数值不得换行、不得裁切；管理窗口与悬浮窗的数值都允许压缩分格内边距而不是压缩字号到不可读。
- #239：秒位发生变化时直接切换，不再淡入；管理窗口与悬浮窗的主项和次项数值始终保持透明度 `1`，不启动秒位动画。

### 「超期待！」徽章

- 形态：圆角胶囊，底 `PinkBadgeBrush`，文字 `InkBrush` 字重 SemiBold（#148 换绑：旧白字对 `PinkBadgeBrush` 实测 2.05 不达信息文本门槛，`InkBrush` 实测 7.60）。
- 字号：悬浮窗使用 `TypeCaptionFontSize`（当前 `13 DIP`），仍满足 `12 DIP` 关键状态下限；空间不够先减内边距，不再缩字号到下限以下。
- #229 位置：悬浮窗徽章位于截止行日期右侧，垂直居中，间距约 `12 DIP`；标题独占数字列左侧空间，四个汉字完整单行显示。
- 触发范围：两窗都只挂在“距离下班”主项上。主窗口不渲染“距离下班”条目，因此管理窗口倒计时列表不显示该徽章；普通倒计时即便承担视觉主项也不挂徽章；筛选激活时“距离下班”不参与悬浮窗列表，徽章随之不显示。
- 不可点击、不可聚焦、不参与命中测试。

### 并排分段切换控件

管理窗口有两处同构控件：命令栏的「倒计时 / 便签」工作区页签，以及便签列表工具条的「未完成 / 已完成」状态分段。两者统一采用**对称暖边容器槽 + 底层滑动全圆角胶囊**，不再在胶囊外绘制底部指示条。

- 容器槽：两处都使用 `CardAltBrush` 浅槽底、`1 DIP` `PeachLineBrush` 冷紫边与 `RadiusControl`（8 DIP）圆角，上下内边距对称。命令栏最小高度 `51 DIP`，页签槽 `216 × 50 DIP`，`Padding="3,2,2,2"`；槽内倒计时段宽 112 DIP、间隔 2 DIP、便签段宽 95 DIP。两段各用 `14 × 14 DIP` 共享时钟或便签描边图标，跟随文字前景，图文相隔 6 DIP。便签状态槽四边为 `Padding="2"`，所在工具条总高 `42 DIP`。槽内图文与胶囊垂直居中，不挤压右侧命令。
- 滑动胶囊：独立的底层视觉胶囊与当前激活段模板 `Surface` 的真实布局矩形重合，不可命中、退出自动化树，不参与兄弟排版。工作区页签使用 `PinkTintBrush`，便签状态分段使用 `PeachTintBrush`；按钮自身选中态 `Surface` 的底与边保持透明，不在滑动过程中提前闪出静态选中底。胶囊圆角取自身短边一半，位置与宽度按 §9 过渡，不再使用横向缩放，也不存在 `3 DIP` 直角底条。
- 状态与焦点：未激活段透明无底无边，文字 `InkBrush`，仅悬停时由按钮自身表面浮现 `CardAltBrush` 与 `ActiveHoverBrush` 暖边；选中段不叠第二层悬停底或边。按压缩放与单层常驻 `2 DIP` 键盘焦点环保留，鼠标点击后不残留焦点环。日间滑动胶囊边框为 0；系统对比度主题下为 `2 DIP` `ActiveBrush`（映射 `Highlight`）轮廓，关闭后恢复暖粉/暖蜜桃无边框填充。
- 页签几何：页签模板 Surface 高 `38 DIP`、圆角 `19 DIP`（外环 `44 DIP`、圆角 `22 DIP`）。页签右侧稳定显示设置齿轮、`筛选`、`标签` 命令按钮与一个数量文字（`N 个倒计时` / `N 个待办`），数量不换行。#304：齿轮（`41 × 41`）、`筛选`（`99 × 41`）与 `标签`（`98 × 41`）三枚命令按钮统一 `41 DIP` 高度并在命令栏内垂直居中（按钮间 8 DIP、距数量 12 DIP），数量文字与它们共用同一垂直中线；命令栏右缘对齐当前工作区内容区右缘（倒计时页 `835` / 便签页 `829`），命中区不低于既有下限。
- 便签状态几何与内部标记：分段模板 Surface 高 `32 DIP`、圆角 `16 DIP`（外环 `36 DIP`、圆角 `18 DIP`）。激活段保留左缘 `3 DIP` 宽、`12 DIP` 高、左距 `11 DIP`、圆角 `1.5 DIP` 的 `PeachRailBrush` 圆头短轨，完整落在半圆弧内，与 `InkBrush` 半粗文字相隔 6 DIP，对 `PeachTintBrush` 的对比度为 3.44:1。表面常态与选中态边框均显式透明，不得泄漏 `#707070` 冷灰边。激活段徽章底 `PeachBadgeBrush`、文字 `InkBrush`（#148 换绑，实测 8.69）；未激活段徽章底 `PeachBadgeMutedBrush`、文字 `BodyBrush`（#148 换绑，实测 6.09）。徽章文字不换行，数量位数变化时滑动胶囊即时贴合最新激活段位置与宽度。
- 两段必须并排同屏可见、同时可点击；不再使用“点击标题切换、另一段隐藏”的单标题形态。状态分段只切换列表视图，不改变未完成/已完成两个平行章节彼此独立收放的语义（见 §5）；两处的可访问名称、选中切换状态与 Tab 顺序不变。
- 悬浮窗工作区切换（倒计时/便签）继续使用既有实心胶囊：激活段底 `PinkAccentStrongBrush`、文字白 SemiBold，未激活段无底、文字 `InkBrush`；高 `36 DIP`、圆角 `18 DIP`。以 AI 便签稿为准，AI 倒计时稿中较浅的胶囊底不采用（见 §12）。
- 底部命令胶囊和记录上的共享标签芯片用 `RadiusPill`；滑动胶囊随实际高度取短边一半，容器槽用 `RadiusControl`。

### 提醒规则单选组

倒计时页的提醒规则区改为一组三选一单选（`RadioButton`），标签依次为 `不提醒`、`按时间提醒`、`自定义提醒`。

- 组左侧是 `提醒规则` 标签与一个 `?` 帮助图标；帮助图标可聚焦并在悬停/聚焦时给出说明。
- 选中单选圈为 `ActiveBrush` 实心圆点带同色描边（#151 换绑：对编辑卡画布实测 3.27 ≥ 3:1 非文本门槛；装饰浅粉 `IconAccentBrush` 实测 2.13，不得承载选中态）；未选中为 `ControlBorderBrush` 描边空心圈（#217）。
- 语义映射（照既有语义执行，不新增解释）：`不提醒` = 清空规则；`按时间提醒` = 创建 `absoluteOnce` 到点规则（offset 0）；`自定义提醒` = 打开现有 0~8 条规则次级编辑器。
- 该组不再包含“设为现在”控件。

### 输入框图标与占位文

- 只给需要图形提示的字段预留前导槽。管理窗口的倒计时名称、截止时刻和便签搜索从 `36 DIP` 起排，悬浮窗展开搜索从 `32 DIP` 起排，图标不碰光标或首字。月薪、上下班时间、标签新建/改名/搜索、两窗便签正文、规则时刻与数值、自定义稍后时刻不留图标槽，正文从 `11–12 DIP` 起排。
- 占位文一律 `MutedBrush`，常态文字 `InkBrush`；文本框、下拉触发器与单框日期选择器统一使用 `InputSlotBrush` 纯白内槽、`InputSlotBorderBrush` 玫瑰陶土细边及 `InputSlotInsetBrush` 顶缘微内凹层，圆角与控件同等。悬停边用 `InputSlotHoverBorderBrush`，有效焦点为单层 2 DIP `MainActionFocusBrush`。文本选区高亮使用独立语义色 `SelectionBrush`（#151），不复用结构线色。
- 共享文本框由 `PART_ContentHost.Margin` 一次承接控件的水平与垂直内边距，宿主自身 `Padding=0`。空值未聚焦、空值聚焦、输入首字三态下，静默占位文、光标与首字左缘偏差不超过 1 DIP，输入后占位文消失，光标高度与纵向位置不变。`TextBoxSinglePaddingAndPlaceholderAlignment` 量真实文本视图和字符矩形，不以声明的内边距代替。
- 按钮可见 Surface `Margin=0`，2 DIP 焦点环以 `Margin=-3` 外扩，同行可见顶/底缘差不超过 0.5 DIP。
- 字段标签在输入框上方，文字 `BodyBrush`。
- 规定的图标与占位文：

| 字段 | 图标 | 占位文 |
| --- | --- | --- |
| 倒计时名称 | 铅笔 | `例如：生日、考试、旅行…` |
| 截止日期 | 日历 | 默认填入当前北京时间日期 |
| 截止时刻 | 时钟 | `HH:mm:ss`（默认填入当前北京时间时刻，#328） |
| 设置标签 | 标签页 | `选择标签` |
| 便签内容 | 无图标 | `写下要记住的事情吧…` |
| 便签日期 | 日历 | 默认填入当前北京时间日期 |
| 搜索便签 | 放大镜 | `搜索关键词…` |

- 图标描边语言统一（#154 写入合同）：输入框内图标一律单色描边（`MutedBrush`、1.6、圆头），放大镜为描边圆环 + 右下手柄，与铅笔/日历同规格，不得用实心填充；字段标签旁不再放第二枚搜索镜（搜索便签字段的图标只在输入框左缘内嵌一处）。筛选漏斗是命令条图标中唯一实心字形：`InkBrush` 填充 + 同色描边平滑边缘——1.8px 纯描边漏斗在现役 Aliased 确定性捕获口径下对角笔画消失（v22 实证「筛选」只剩两字而「标签」图标可见），实心字形在任何栅格化下可识别。筛选摘要（`筛选 · N`）只更新具名文字 `FilterButtonText`，不得整体替换按钮内容销毁图标。

### 手写体装饰文案

- 使用 §3 的手写字族：主窗口文案用 `DecoTextBrush`，悬浮窗文案用 `DecoTextSoftBrush`，主窗口随管理窗口降档消费 `TypeCaptionFontSize`（13px），可带轻微旋转（不超过 `±3°`）。
- 悬浮窗外壳（#149 写入合同）：悬浮窗按 `1:1` DIP 渲染，其手写体装饰文案在 `520 x 390` 外壳上保持 `TypeCaptionFontSize`（当前 13 DIP，如便签工作区左右下角装饰），与管理窗口降档后同档，不按主窗口设计坐标放大；字族、颜色与不可命中规则两窗一致。
- 位置为固定装饰层，`IsHitTestVisible=False`，不参与布局测量，不遮挡任何控件或可点击热区。
- 已确认落点：主窗口倒计时页顶部装饰带波浪线下、酷洛米左侧（`每一个期待，都值得被认真对待 ♡`）；主窗口页面右下角（`生活很忙，但别忘了可爱 ♡`）；悬浮窗倒计时工作区左下（`加油！美好的事情正在靠近 ~`）；悬浮窗便签工作区左下（`Have a nice day!`）与右下（`Live a sweeter day ♡`）。
- 倒计时页手写体装饰层落点（#154 写入合同）：两处文案都是 `CountdownWorkspace` Canvas 的直接子级（绝对设计坐标 `Canvas.Left/Top`，右上 `(395,55)` 右对齐宽 305，落在装饰带波浪线下、酷洛米左侧、编辑卡顶边之上，不压任何玩偶；右下 `(653,718)` 右对齐宽 182），不是编辑卡或正文 Grid 的布局成员——不参与表单测量、不挤字段、不可点、不挡命中（用户故事 #147-55「只是情绪，不是布局成员」）。与便签页装饰带落点（`NotesWorkspace` Canvas 直接子级）同一层级语言。
- 文案本身不是契约，可随实现微调；字族、颜色、落点层级与不可命中规则是契约。

### 提醒中心两行按钮布局

提醒中心每条目的操作区固定为两行（#320/#374：默认宽度 `460 DIP` 与最小宽度 `400 DIP` 下均恰为两行，互不重叠、不被裁切）：

- 第一行（核心处置层，上外边距 `8 DIP`）：`知道了`（主行动 `PrimaryButton`，`MainActionGradientBrush` 暖珊瑚玫瑰微渐变底、浅白文字、左侧 `15 × 15 DIP` 白圈对勾图标，`MinHeight = 34`、`MinWidth = 84`、水平内边距 `10 DIP`）、`稍后提醒`（单一菜单触发按钮，常态绑定 `CardAltBrush` 清透浅暖瓷底与 `SecondaryCapsuleBorderBrush` 柔和陶土细边、悬停与按压继续复用共享次级胶囊平滑过渡，左侧 `14 × 14 DIP` 铃铛图标、右侧矢量下拉箭头，`MinHeight = 34`、`MinWidth = 108`、水平内边距 `10 DIP`，#372/#374）。
- 第二行（次级延伸层，上外边距消费 `SpacingUnit` `8 DIP`）：`完成便签`（仅便签来源，左侧 `14 × 14 DIP` 等比圆圈对勾图标）、`打开来源`（左侧 `14 × 14 DIP` 等比外链图标），统一采用轻量幽灵图标文字按钮（`MinHeight = 30`、`MinWidth = 0`、水平内边距 `8 DIP`，常态全透明背景与零外框，图文前景绑定 `InlineActionEditBrush` `#FF7A4B3A`；指针悬停经 `120ms` ease-out 浮现 `OverlayHoverBrush` `#FFFCEAE3` 暖蜜桃浅底与 `1 DIP` `SecondaryCapsuleHoverBorderBrush` 暖边，按压执行 `0.97` 微缩放，键盘聚焦点亮单层 `2 DIP` `ActiveBrush` 焦点环与暖蜜桃胶囊，禁用态走 `0.45` 降透与系统对比度禁用文字映射，系统对比度开启时映射系统窗口色与 `1 DIP` 边框，#374）。
- 共同左轴精确保持（#367 改定旧 #150 居中规则，#373/#374 延续）：来源类别文字、条目正文标题、长标题展开按钮、无前导重复时钟图标的原计划时间流式容器（`ReminderEntryScheduleFlow`）、送达错误行、第一行、第二行及自定义稍后表单共享同一纯文本左对齐阅读轴（偏差不超过 `0.5 DIP`）；第二行按钮保持固有宽度不拉伸填满整行，倒计时来源只有 `打开来源` 时同样紧贴该左轴。
- 两行只包含该来源实际存在的动作；所有按钮图标化：图标在左、文字在右，图标与文字间距约 `8 DIP`。
- `稍后提醒` 菜单按钮挂载 `MotionContextMenu`，经 `SharedMenuStyles.Apply`（#309/#360）套用纯暖瓷表面、透明安全槽、弥散阴影与无框菜单项，并由 `PopupMotionBehavior` 执行 140/90ms 锚定微缩放；自动化角色为 `Menu` 与 `MenuItem`，菜单固定五项：`10 分钟后`、`30 分钟后`、`1 小时后`、`明天 09:00` 与 `自定义`，「明天 09:00」与「自定义」之间有不可聚焦 1 DIP 分隔线。方向键、Enter、Esc 可用，按 Esc 关闭菜单并把焦点归还 `稍后提醒` 菜单按钮。
- 选前四项预设档位只需一次选择即立即按该档位稍后；条目初始不预先创建自定义时间输入控件，首次选择 `自定义` 时才懒创建并展开日期、可键入时间（`HH:mm`，#329 复用 `TimeInputBehavior` 支持直接键入与上下键步进）与次级「确认稍后」按钮，再次选择复用同一批控件；自定义稍后时间仍必须严格晚于当前北京时间，无效格式或非未来时间的错误紧邻自定义输入下方显示，按 #303/#313 为出错的日期与/或时间字段挂接 `InputErrorState.HasError`（出错无焦点 1 DIP `DangerBrush`、出错有焦点 2 DIP `DangerBrush`、有效有焦点 2 DIP `MainActionFocusBrush`，零布局位移）、同步各出错字段的 `AutomationProperties.HelpText`（修正即清）并在提交失败时聚焦首个出错字段（失焦校验不抢焦）。送达确认前与失败重试期间禁用处置（含 `稍后提醒` 菜单按钮与自定义确认），`打开来源` 始终可用。由独立窗口验证项目产出 `ReminderCenterTwoRowLayoutAndLazyCustomSnooze`、`ReminderCenterSnoozeMenuBehaviorAndDomainSemantics`（#320）、`ReminderCenterCustomSnoozeTypeableTimeInput`（#329）与 `SecondaryWindowsFormErrorBordersSpread`（#313）验证事实。
- 顶栏计数胶囊与收起降权（#215/#373）：左侧保留 `26 DIP`（`SecondaryWindowTitleFontSize`）SemiBold `提醒中心` 主标题，右侧紧跟待处理数量圆角计数胶囊（`AutomationId = ReminderCenterCountBadge`，左外边距 `10 DIP`、内边距 `9,2 DIP`、圆角 `9 DIP`，`PinkTintSoftBrush` 柔粉浅底配 `1 DIP` `PeachLineBrush` 暖边；内部数量文字消费 `SecondaryWindowMinorFontSize` `13 DIP` SemiBold、`InkBrush` 前景、表格数字对齐与单行不换行，绑定 `CountText` 与 `AccessibleCountText`，系统对比度映射系统窗口色与边框）。右侧动作组为紧凑次级胶囊 `全部知道了`（`SecondaryButton`，左侧 `14 × 14 DIP` 铃铛图标，`MinHeight = 34`、水平内边距 `11 DIP`，对当前全部条目批量执行 `知道了`，见 §5）与最右端窗口级轻量幽灵图标文字按钮 `收起`（`AutomationId = ReminderCenterMinimizeToTaskbar`，可访问名「收起提醒中心到任务栏」，`MinHeight = 34`、`MinWidth = 0`、水平内边距 `8 DIP`、左外边距消费 `SpacingUnit` `8 DIP`；左侧 `13 × 13 DIP` 横线矢量图标配「收起」可见文案，常态全透明零外框与 `BodyBrush` 图文，指针悬停或键盘聚焦平滑浮现 `SecondaryCapsuleHoverBrush` 暖胶囊底与 `1 DIP` `SecondaryCapsuleHoverBorderBrush` 暖边并点亮外层单层 `2 DIP` `ActiveBrush` 焦点环，点击把窗口最小化到任务栏）。`460 DIP` 默认宽度与 `400 DIP` 最小宽度下顶栏各元素互不重叠、不裁切文字，顶栏空白处拖拽避开两枚按钮命中区，有条目时仍拒绝直接关闭（#215）。
- 提醒中心出现时不激活、不抢焦点、不持续置顶；窗口显示在任务栏，窗口标题随条目数显示为 `提醒中心（N 条）`；窗口可见但未激活时新提醒到达会闪烁任务栏按钮（#215）。
- 条目正文（便签正文或倒计时名称）作为 H2 标题，消费 `SecondaryWindowSectionFontSize`（20）与 SemiBold、`LineHeight = 28`（`BlockLineHeight`）；来源类别降为 `SecondaryWindowMinorFontSize`（13）与 Regular，整行可访问名继续包含来源类别与完整正文（#223、#321）。
- 长标题两行截断与展开（#321）：条目正文不超过两行时不截断、不渲染展开入口；超过两行时收起态以 `MaxHeight = 56`（两行）加省略号（`TextTrimming.CharacterEllipsis`）收尾，并在标题下方呈现紧凑次级按钮「展开全文」（`SecondaryButton`、`SecondaryWindowMinorFontSize` 13），避免长便签把动作按钮挤出视口。点击或键盘 Space / Enter 切换全文完整可见与再收起（文案在「展开全文」与「收起」之间切换），同一按钮原位保留、Tab 可达并维持单层常驻焦点环；可访问名同步说明当前展开/收起状态与完整对象（「展开标题（当前收起）：…」/「收起标题（当前展开）：…」），整行可访问名始终保留完整正文。送达失败禁用处置时仍保留该展开入口可用；标题字号（20）与字重（SemiBold）不变，相对时间原位更新不改变展开状态、焦点与滚动位置。由独立窗口验证项目产出 `ReminderCenterLongTitleDisclosure` 验证事实。
- 跨天相对时间四档进位与原计划时间去重（#223/#367/#371/#373）：条目右上角相对时间胶囊徽标（`ReminderEntryPendingBadge`，保留 `13 × 13 DIP` 矢量时钟图标、`WarningTintBrush` 底与 `WarningAccentBrush` 图文，实际文字对比度至少 `4.5:1`）对负偏移先夹取为零，不足 `60` 秒为 `刚刚`，满 `60` 秒且不足 `60` 分钟为 `已过 N 分钟`（`1..59`），满 `60` 分钟且不足 `24` 小时为 `已过 N 小时`（`1..23`），满 `24` 小时及以上按整天向下取整显示 `已过 N 天`（N 均向下取整）。复用既有时钟原位更新可见文字与无障碍名称，保留同一条目容器、ViewModel、长标题展开状态、自定义稍后草稿、焦点和滚动位置，不重新确认送达；失败信息继续独立可见。下方原计划时间行移除重复的第二枚前导时钟图标，直接以 `WrapPanel`（`ReminderEntryScheduleFlow`，上外边距 `5 DIP`、右预留 `44 DIP`）左对齐排布「`计划：yyyy 年 M 月 d 日 HH:mm`」与「`（北京时间）`」两个不可拆字原子文本段（统一消费 `SecondaryWindowMinorFontSize` `13 DIP` 与 `MutedBrush`），在 `460 DIP` 默认宽度同行显示、缩窄至 `400 DIP` 最小宽度放不下时将「`（北京时间）`」整段换入次行左对齐；全窗口字重只用 Regular/SemiBold。
- 同心圆角、清透暖瓷卡片与单屏双卡容量（#150/#372/#374）：提醒中心窗口底色采用温润暖奶油 `ReminderPageBrush`（`#FFFDF6EF`），条目只有一层清透暖瓷白卡片（`ReminderCardBrush` `#FFFFFDFA` 底 + `1 DIP` `WhisperBorderBrush` 容器柔边，不再嵌套外层容器），外层卡片圆角绑定区块表面令牌 `RadiusOverlay`（`12 DIP`）；左上角 `40 × 40 DIP` 来源图标方块（`ReminderEntrySourceIcon`）圆角由字面量 `10 DIP` 收正为卡片令牌 `RadiusCard`（`8 DIP`），建立外 `12` 内 `8` 的同心圆角秩序（便签来源保持 `SourceNoteIconBrush` 暖黄底配 `1 DIP` `NoteLineBrush` 暖边及居中 `18 × 18 DIP` 等比文档图标，倒计时来源保持 `PinkTintSoftBrush` 柔粉底配 `1 DIP` `PinkAccentStrongBrush` 粉边及 `17 × 17 DIP` 时钟图标；图标块不可点击且是纯装饰，不携带独立可访问名，来源名称留在整行可访问名与行内来源标签上）。卡片内边距继续绑定 `SpacingCardPadding`（`14 DIP`）、卡间下外边距绑定 `SpacingUnit`（`8 DIP`）、中部 `1 DIP` `WhisperBorderBrush` 柔边水平分隔线上外边距绑定 `SpacingBlockGap`（`12 DIP`）、送达错误行与第二行动作组上外边距绑定 `SpacingUnit`（`8 DIP`），标题与原计划时间上外边距收紧为 `5 DIP`、第一行动作上外边距为 `8 DIP`；标准单行标题便签来源卡片总高度不超过 `202 DIP`，默认 `460 × 520 DIP` 窗口首屏完整呈现至少两张标准提醒卡并自然露出第三张卡片顶缘。
- 外置窄轨纵向滚动槽与全状态垂直右轴锁定（#375）：根内容网格（`ReminderCenterContentRoot`）维持四边 `14 DIP` 安全边距，顶栏右外缘距窗口右边界 `14 DIP`；下方滚动视口（`ScrollViewer`）右外边距设为 `-12 DIP` 向右伸入窗口右侧安全带，使 `PART_VerticalScrollBar` 的 `10 DIP` 命中轨落在卡片右外缘之外（距窗口右边界 `2 DIP`）。滚动视口按 `ComputedVerticalScrollBarVisibility` 动态同步内部条目宿主右外边距——纵向滚动条折叠时为 `12 DIP`，可见占去 `10 DIP` 轨道列宽时切换为 `2 DIP`（`2 + 10 = 12 DIP`），确保单条无溢出与十条以上溢出两种状态下，`460 DIP` 与 `400 DIP` 宽度中的条目卡片右外缘始终停在距窗口右边界 `14 DIP` 处，与顶栏最右端「收起」按钮右外缘偏差不超过 `0.5 DIP`。纵向滚动条局部前景在日间静止态绑定温润浅陶土色 `SecondaryCapsuleHoverBorderBrush`（`#FFCFA090`），`4 DIP` 静止细滑块与卡片右边框保持约 `8 DIP` 呼吸间隙、绝不粘连或重叠；指针悬停 `10 DIP` 命中轨或拖拽滑块时展开至 `10 DIP`（仍保 `2 DIP` 间隙）并点亮 `ActiveBrush`，系统对比度开启时静止态映射 `ControlBorderBrush`（`WindowText`）、展开/拖拽映射 `ActiveBrush`（`Highlight`）；共享 `ScrollContextHint` 边缘渐隐继续绑定滚动视口且不遮挡顶栏。由独立窗口验证项目产出 `ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock` 验证事实。
- 提醒中心保持无关闭按钮；有条目时拒绝直接关闭，Esc 不关闭有条目的中心，只把焦点移到首条目的 `知道了`（`知道了` 被失败态禁用时落到始终可用的 `打开来源`，#150）。窗口级不再拦截 Enter 执行焦点条目的命令，按钮键盘激活交给控件原生行为——Enter/空格只作用于当前聚焦按钮自身（#215）。

### 日期披露

每个日期实例拥有独立的 `Button` 和内容面板。标题展示相对日期或完整日期、数量和箭头；箭头向下表示展开，向右表示收起。日期轨道使用 1px 暖色线与圆点，属于时间语义而不是选中装饰。

- 分组标题卡左侧为 `PeachRailBrush` 圆点，标题 `M月d日 · 周X` 使用 `InkBrush` SemiBold。
- 右侧 `N 条` 数量使用 `MutedBrush`，紧跟展开箭头。
- 每个日期分组的收放状态独立持久化，互不联动。

### 便签卡与行内命令

- 便签卡圆角 `8px`，1px 边界；黄卡底 `NoteBrush`、边界 `NoteLineBrush`，白卡底 `NoteWhiteBrush`、边界 `PeachLineBrush`。内边距 14px，卡间距 8px（#153：两者分别消费 `SpacingCardPadding` 与 `SpacingUnit`，日期章节间距消费 `SpacingBlockGap`，不再写字面量）。
- 卡内组织（#249）：便签卡分三列——完成勾选、内容列、右上动作槽，标签不再占与正文争宽的独立中列。内容列自上而下连续排列正文、提醒摘要与标签：摘要紧接正文（间隔 3），与正文同为 13/18 行高，随内容列宽度换行，时钟图标对齐摘要首行；标签在其下 6 DIP 处起排、与正文左对齐，在内容列内先折行再省略，折行后的芯片行之间留 4。正文吸收动作槽以左的全部宽度，内容列与动作槽相隔 12（内容列右缘 `SpacingUnit` 加动作自带的左间距 4）。完成勾选框、正文首行与 `编辑` / `删除` 以动作高度 33 为首行带，共用同一中线；动作槽顶对齐，在每张卡停在同一右上位置，不随正文高度、选择或提醒来源强调移动（来源强调边界加粗到 2px 时内边距同步收 1px）。`NoteRowContentGeometryBehavior`（`GeometryPreflight` 的 `NoteRowContentGeometry`）在无标签短正文、140 字长正文、提醒摘要、五枚标签与 30 字长标签、未完成出现纵向滚动条、搜索、多选、提醒来源与已完成的排布下钉住：不裁切、不重叠、内容不伸进动作槽、动作不被滚动条遮挡，选择前后卡内几何不变；打开提醒来源时整张来源卡（不只是获焦的编辑所在首行带）滚进列表视口。
- 便签正文显式消费 `TypeCaptionFontSize`（#237 由 body 随管理窗口降一档），带显式行高 18（`BlockLineHeight`，与悬浮窗 13/18 一致，#153）；多行正文与「下次提醒」摘要之间保持可扫读的间隔，摘要消费 `TypeCaptionFontSize`，不得大于正文（#227，主窗口真实 DIP 直接渲染）。
- 标签芯片（#364）：管理窗口倒计时行、便签卡与悬浮便签卡共用 `SharedTagChip`。文字为 `# 标签名`，水平内边距 8 DIP、垂直 2 DIP，`RadiusPill` 全圆角、1 DIP `TagChipBorderBrush` 暖边、`TagChipTextBrush` 深暖墨字。日间使用已保存颜色或 `TagBrush`，系统对比度下用控件底、窗口文字与边。集合先折行，单枚最大宽 148 DIP、不折字，超长以省略号收尾并由 `ToolTip` 提供全名。
- 管理窗口便签行命令只保留 `编辑`、`删除`，移除重复的 `…`（#227）。倒计时行与便签行统一由 `InlineActionButton` 创建双幽灵动作：常态全透明、零外框，`编辑` 使用 `InlineActionEditBrush` 图文，`删除` 使用 `InlineActionDangerBrush` 图文；hover/focus 分别浮现暖蜜桃胶囊与柔红胶囊/危险细边，常驻单层 2 DIP 焦点环保留。键盘可依次到达两项，Enter 打开对应记录或安全默认的删除确认，取消确认后焦点返回删除按钮；确认与撤销合同保留，几何与状态语言见 §4「主窗可操作性与紧凑命中」。
- 悬浮窗的 `…` 菜单继续保留，但自 #319 起改为懒创建并跨卡复用的原生 `ContextMenu` / `MenuItem`（消费 `SharedMenuStyles` 与 `PopupMotionBehavior`，详见 §10）；筛选、标签管理、显示设置与标签选择器继续由 `PopupFocusLifecycle` 统一管理弹层焦点生命周期（打开聚焦首项、层内 Tab 循环、Esc 关闭归还触发按钮）。删除主窗口重复菜单不改变这些弹层的合同。
- 未完成便签按跨日期组的全局可见行索引黄白交替，第一行黄、第二行白；筛选或删除后按新顺序重算，不用记录 ID 决定颜色。已完成卡片统一白底（#227）。
- 状态与日期已经由上级章节表达，不在无提醒卡片内重复；已完成正文用 `MutedBrush`，叠加 `CompletedNoteStrikeDecoration` 自定义 1 DIP 像素对齐细删除线。日间为半透明暖灰棕，系统对比度下随配色切换为不透明窗口文字色。
- 便签页直接按日期分组，不放单一选项的下拉框。搜索属于列表卡顶部的固定工具条，Ctrl+F 聚焦搜索框。编辑已有便签时显示 `编辑便签` 标题，取消后返回新增态；次行提醒摘要和搜索清除见 §4「工作台密度与列表工具条」。
- 状态区分组标题卡使用 `NoteBrush` 暖黄底，左侧 `PeachRailBrush` 圆点，`M月d日 · 周X` 标题与右侧 `N 条` 数量加展开箭头。
- 空态与条目标题：倒计时与便签的空态文案统一允许换行（`TextWrapping=Wrap`），长文案不裁切。管理窗口倒计时列表条目标题与便签列表组头用 `TypeBodyFontSize`（16 DIP），「新增倒计时」「显示设置」区块标题用 `TypeH2FontSize`（20 DIP）。

### 业务弹层与筛选

- 显示设置、筛选、标签管理与共享标签选择四个业务弹层，以及共享下拉、日历浮层和原生菜单，统一在外层预留左右 10、上 6、下 14 DIP 透明阴影安全槽。内部可视 Surface 使用 `OverlaySurfaceBrush` 纯暖瓷白、1 DIP `OverlayBorderBrush` 暖瓷细边、`RadiusOverlay` 圆角和 `OverlayDiffuseShadow`（`#1E3B190D`、模糊 20、深度 6、方向 270°）弥散投影；系统对比度下去除投影并映射 1 DIP 系统硬边。`OverlaySurfaceBordersMeetContrastWithoutShadow` 是兼容事实名，验收的是这套暖瓷表面与投影，不对装饰细边套用控件的 3:1 门槛。
- 定位只量可视 Surface，不把透明槽算进边框。筛选和标签管理弹层右缘对齐当前命令栏内容右缘（首选尺寸下倒计时页 `835 DIP`、便签页 `829 DIP`）。窄窗横滚时，取命令栏右缘与当前滚动视口右缘中靠左的一条。先按可用宽度给标签换行，再贴齐右缘，保证 `720 × 560 DIP` 下弹层左右都不越出客户区，最后一枚长标签也能滚入视口。实拍保留完整阴影槽，合成参考帧时按实际可视面定位。
- 命令栏「筛选」按已应用条件数即时切换。非零时显示半粗 `筛选 · N`，用 `PeachTintBrush` 浅底与 `PeachRailBrush` 强调边（3.44:1，系统对比度下为高亮轮廓），悬停保留激活底并加深边线；归零时恢复次级外观和「筛选」。只更新文字与可访问名，保留漏斗图标。
- 「无标签」与具体标签同在 `FilterTagOptions` 芯片组，彼此互斥、间距 `0,0,8,8`。仅选中至少两个具体标签时显示「匹配方式」（默认「任一匹配」，另可选「全部匹配」），否则完全折叠且不能聚焦。便签日期行的 `日期` 标签用 `BodyBrush`；单框日期选择器与右侧「清除」同高 40 DIP、垂直对齐。「重置筛选」上方的 1 DIP `PeachLineBrush` 分隔线上下各留 `SpacingBlockGap`。
- 四个业务弹层打开聚焦首项（筛选为「无标签」）、层内 Tab 循环、Esc 关闭并归还焦点。`FilterMatchModeDisclosureAndOverlayFocusLifecycle` 与 `MainWindowPopupAxesFilterPreferencesHeaderAndMotion` 分别核对焦点路径、可视右轴、筛选状态与显示设置的取消行为。标签色板与色块见 §2。
- 标签管理弹层行内改名与删除（#308/#313）：新建标签区块（`新标签名称` 输入框与 `新建` 按钮）继续按原布局呈现，提交空名、重名或保存失败时同样为 `NewTagInput` 挂接 `InputErrorState.HasError`（1/2 DIP `DangerBrush` 零位移）、同步 `AutomationProperties.HelpText` 并将焦点放回 `NewTagInput`，修正输入或关闭弹层后立即清除；每个已有标签行移除「保存」按钮，仅保留名称输入框（`TextBox`，上限 30 字符）与行内「删除」按钮（`InlineActionButton` `TagManager`/`Delete`，`DangerButton`，65×39/7 DIP）。改名由名称输入框按 `Enter` 或失焦（`LostKeyboardFocus`）自动提交一次，且仅在去除首尾空白后的名称确实变化时才提交，未变化（含仅增删首尾空白）不产生提交也不重建行；提交成功后同步倒计时行、便签卡、筛选标签与两处标签选择器（#298），并保持键盘焦点落回当前行或目标控件。重名或空名（含纯空白）校验失败时，错误行贴在该标签行输入框正下方（`DangerBrush`、`TypeCaptionFontSize`、上边距 `SpacingUnit`、`TextWrapping=Wrap`、礼貌直播区），来源输入框挂上 `InputErrorState.HasError` 错误边框与同步帮助文本，保留用户输入文本并把键盘焦点放回该输入框；用户修正输入时该行错误与错误边框立即清除。按 `Esc` 关闭弹层前先放弃所有未提交改名与行内错误、归位原标签名再关层并归还焦点给 `TagManagerButton`，不得因关层失焦误提交；点击「删除」保持取消为安全默认的确认框与「只解除关联、不删记录」语义，行内存在未提交或无效编辑时点击删除不陷入焦点循环也不抢先改名。由独立窗口验证项目产出 `TagManagerAutoSaveOnEnterAndBlur`、`TagManagerRenameErrorsEscDiscardAndDelete` 与 `MainAndFloatingFormErrorBordersSpread` 验证事实。

### 悬浮窗底部命令区

便签工作区的底部命令区限高 `170 DIP`，滚动热区和所有操作都在 `x ≤ 396` 的可用范围内。快速新增默认收起，展开时与常驻命令共用底栏。

- 收起时居中排列实心胶囊「＋ 添加便签」、搜索与设置。点击主按钮原地展开表单，它变为次级「收起」（可访问名「收起快速新增便签表单」），此时只有表单内的「添加」用实心主行动。点击「收起」或添加成功后收起；高度揭示可中断，外壳完全折叠后才恢复居中命令。
- 「搜索便签」和「设置」在两态都可用。搜索的三态与焦点路径见 §10。设置齿轮为 `15 × 15 DIP` 框内的 1.1 DIP 描边六齿轮廓，外轮廓与孔同心（`FloatingSettingsGearConcentric`）。收起时齿轮与「设置」左右并排，展开时在 38 DIP 宽按钮内上下排列，点击打开管理窗口的显示设置弹层。
- 展开时，`FloatingNoteEntry` 宽 `319 DIP` 且严格水平居中于悬浮窗中轴 `x = 260`（`x = 100.5..419.5`，#407 `4A` 与 272 DIP 便签纸面 `x = 124..396` 及顶栏分段胶囊对称同轴，且不遮挡左右玩偶脸部与滚动条），珍珠白底、四边 1 DIP 冷紫边闭合、圆角 6 DIP。顶槽通常高 24 DIP，内含 `18 × 3 DIP` 靛紫短标。撤销提示在短标右方；显示 28 DIP 高的撤销按钮时，顶槽增至 29 DIP，字段尾部留白从 6 DIP 减至 1 DIP，日期和提醒入口仍完整可见。按钮消失后恢复常态尺寸。
- 底部 1 DIP 分隔线下，**选择标签、添加、收起、搜索、设置**共用一行。顶槽和分隔线之间的字段区 `FloatingNotesCommandScroller` 独立滚动，接入共享边缘渐隐。滚到底或出现校验错误时，顶边、短标和操作行均固定，操作互不遮挡。
- 每次展开先将字段区滚回顶部，不重置便签列表的滚动位置。常态零规则首次展开时，正文框、日期框和提醒入口完整可见，正文框至少显示两行。日期与带铃铛的「提醒规则」同行；有规则时按钮显示「提醒规则 N」，下方显示「已配置 N 条提醒规则」，清零后摘要折叠、按钮不带数字。校验错误在对应字段旁单独显示。`FloatingQuickAddActionPinnedInErrorState` 核对实际可见区域与命中，`QuickAddReopensAtTop` 覆盖手动收起和提交后重开。

### 提醒中心的条目与处置

提醒中心是温润暖奶油窗底（`ReminderPageBrush`）上的单一滚动列表，每项只有一层 `12 DIP`（`RadiusOverlay`）清透暖瓷白卡片（`ReminderCardBrush` 底 + `1 DIP` `WhisperBorderBrush` 柔边，配左上角 `8 DIP` `RadiusCard` 的 `40 × 40 DIP` 来源图标同心方块），不再嵌套外层卡片，并通过外置窄轨纵向滚动槽保持无溢出与多条溢出全状态的卡片右外缘与顶栏「收起」按钮垂直右轴锁定（#372/#375）。每项稳定显示“便签”或“倒计时”来源、来源正文/名称和无前导重复时钟图标的原计划北京时间（#367/#373：完整时刻与「（北京时间）」是两个不可拆字的原子文本段，由 `WrapPanel` 在默认 `460 DIP` 自然同行、最小 `400 DIP` 放不下时把时区整段换到下一行并保持共同左轴；`ReminderCenterEntryVisualIdentity`、`ReminderCenterLeftAxisFlowAndMotionMenu` 与 `ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock` 共同守住两档宽度、左右双轴与四档进位相对时间）；两类都在第一行 `34 DIP` 核心处置层提供“知道了 / 稍后提醒”、在第二行 `30 DIP` 轻量幽灵延伸层提供“打开来源”，只有便签在第二行额外提供幽灵“完成便签”，**任何条目都不提供删除**。稍后提醒由第一行的“稍后提醒”菜单按钮承载共享暖粉原生菜单（10、30、60 分钟、明天 09:00 与自定义），选预设档位一次选择即完成稍后；仅首次选择“自定义”时懒创建并展开日期、可键入 `HH:mm` 时间框（#329）与确认按钮，自定义时间仍必须晚于当前北京时间，无效格式或非未来时间的错误紧邻这些输入控件下方。真实渲染和送达写盘完成前禁用处置，失败信息在条目内可见，但**打开来源始终可用**；Tab 导航必须覆盖该来源实际存在的动作和自定义控件，不能因失败态或长正文跳出当前条目。正文与来源标签均使用主文字 token（`InkBrush`），正文为 H2 半粗标题，来源为 caption 常规标签（#223）。提醒中心与规则编辑器可从窗口头部拖动；提醒中心首次显示贴齐工作区右上，之后保留手动位置。

“全部知道了”以单次事务批量写入处置 key，领域语义与逐条“知道了”一致：任一条失败则整体保留原条目，按既有退避节奏继续用单次事务重试原批次中仍活动的发生项；后续新到达的提醒不进入原失败批次，已失效的发生项不复活，不新增持久化状态字段（#223）。

### 删除撤销、完成反馈与脏退出（#155 / #233）

- **主窗口便签多选与批量操作（#235）**：单击卡片正文或空白选择单项，Ctrl+单击切换单项，Shift+单击选择锚点至当前卡片的可见范围；行内完成、编辑、删除仍执行各自动作。Tab 可到达卡片，Ctrl+空格切换选择，上下方向键移动选择，Shift+上下扩展范围，Esc 清除选择。选中卡使用 `PeachTintBrush` 底与 `ActiveBrush` 边，焦点仍有 Active 边界，不改变卡片几何；未选中卡继续按位置黄白交替。卡片名称包含选择状态，独立礼貌直播区播报「已选择 N 条」，它不替代唯一的待办总数直播区。
- 有选择时，列表工具条（分段与搜索，#251）与列表之间显示「已选择 N 条 / 完成所选 / 删除所选 / 取消选择」操作条；已完成分段不提供再次完成。筛选、分段或日期折叠会移除隐藏项的选择，分钟刷新和仍可见记录的数据更新保留有效选择。卡片聚焦且属于当前选择时 Delete 进入整批确认；行内操作按钮上的 Delete 保持单项删除。
- 批量删除只确认一次，取消为安全默认；确认后以单次事务删除全部所选及规则状态。任一写入失败整批不变，保留选择和错误提示。唯一最近撤销载荷可以包含多条便签：一次撤销恢复全部记录、原持久顺序和规则状态；同 ID 冲突或写盘失败整批不恢复，并保留撤销供重试。批量完成同样以单次事务逐条推进 cursor、处置已送达发生项、清除活动稍后并移除对应提醒中心条目；成功提供一次整批重新打开撤销，按撤销提交时刻推进 cursor，不恢复旧提醒状态。与单项完成／删除共用10秒唯一槽，不引入通用历史栈。

破坏性动作的退路合同，五界面统一「确认框以取消为安全默认」：

- **删除确认**：主窗口倒计时/便签行与悬浮窗便签 `…` 菜单的删除共用 `ConfirmationDialog`（取消为 `IsDefault` + `IsCancel`，Enter/Esc/取消都不删除）；确认按钮文案「确认删除」配 `DangerButton`。#155 起该对话框参数化 `confirmText` / `confirmStyleKey`，但删除场景默认值不变。
- **短时撤销**（#214 / #414）：撤销出现在发起操作的那个可见窗口。悬浮窗删除便签后，入口在悬浮窗底部状态行（`FloatingDeleteUndoLine`，常态折叠，不进入基线帧）；管理窗口删除或点击「恢复时间排序」后，入口仍在主窗口底部状态条（#151 `MainStatusBarSurface`）。两处共享同一份唯一最近操作撤销载荷：删除消息为「已删除倒计时/便签「X」。」，按钮可访问名「撤销删除倒计时/便签「X」」，自定义顺序下删除倒计时并在 10 秒内撤销时同时还原基础索引、提醒状态与删除前的自定义顺序位次；「恢复时间排序」消息为「已恢复按截止时间排序。」，按钮可访问名「撤销恢复按截止时间排序」，10 秒内撤销恢复先前自定义顺序与主角卡「优先关注」徽章（期间新增的未到期项留在末尾）。10 秒后自动收起；焦点停在撤销按钮上或鼠标悬停时计时暂停，移开后按剩余时间继续。撤销期间 `Ctrl+Z` 执行同一次撤销。撤销在单一候选事务中提交，只保留最近一次操作载荷，不引入通用撤销栈；写盘失败时原状态与撤销槽完整保留。删除确认框正文包含「删除后 10 秒内可撤销」，取消仍是安全默认。
- **完成便签确认**：提醒中心「完成便签」先弹确认框（标题「完成便签」，确认按钮「确认完成」配 `SecondaryButton`，取消为安全默认）再提交；取消时便签、条目与可完成状态全量保留。送达失败后的退避重试路径不经确认。「全部知道了」保持批量「知道了」，不另加确认。
- **脏退出确认**（#213）：悬浮退出、托盘退出、悬浮窗关闭与 Alt+F4 每次都先弹出「退出敏敏子倒计时」确认框，正文包含「退出后不再提醒」。有未保存内容时额外列出——显示设置脏（沿用 `HasUnsavedSettingsEdits` 语义）、倒计时/便签编辑器脏、悬浮快速新增正文非空。确认按钮「退出」配 `DangerButton`，取消为安全默认。取消则留在应用，悬浮窗与提醒派发继续运行，不残留没有窗口的进程。管理窗口关闭/隐藏继续只 `Hide` 并保留草稿，不经过该确认。管理窗口「最小化」与 `Ctrl+M` 只收起管理窗口，悬浮窗保持可见。应用运行期间托盘图标常驻；单击恢复悬浮窗；菜单为「打开管理窗口 / 打开悬浮窗 / 复位窗口位置 / 退出」；「打开管理窗口」恢复管理窗口并保留草稿与筛选。
- **外部关闭**（#295）：退出不是由应用自己的界面发起，而且已经没有仍打开、可见的窗口能做退出确认框的所有者，就是外部关闭，典型是任务计划程序停止任务。这时不弹确认：应用直接正常结束，退出码 0；诊断日志先记一条 `ExitConfirmationSkippedExternalClose`（外部关闭、跳过确认），再照常记 `ProcessExited`，不记 `ExitConfirmationOffered` 与 `FatalUnhandledException`。未保存的编辑器草稿、显示设置和快速新增正文按进程被结束处理，不额外保存，与被 `Stop-Process` 结束时一致。悬浮窗被外部关掉时管理窗口仍打开且可见，不算外部关闭，照上一条在管理窗口上确认。退出确认框只挂在仍打开的窗口上，不以已关闭的窗口作所有者。机制：任务计划停止任务时先向任务进程的窗口发 `WM_CLOSE`，进程不响应才在允许硬终止时结束它（`ITaskSettings::AllowHardTerminate`）；悬浮窗 `ShowInTaskbar="False"`，WPF 为此给它挂了一个不可见的所有者窗口（标题 `Hidden Window`），所有者收到 `WM_CLOSE` 就销毁自己，系统随之销毁悬浮窗，悬浮窗只收到 `Closed`，不经 `Closing` 与关闭桥。.NET 认不出这个进程的主窗口，`Process.CloseMainWindow()` 与不带 `/F` 的 `taskkill` 关不掉应用（[#279 实测](docs/evidence/clock-countdown-issue-279/README.md)）。回归检查在 CSharp 阶段的 `ExternalClose` 段：真实 EXE 首帧就绪后，向悬浮窗的所有者投递 `WM_CLOSE`。任务的上次结果判断不了外部关闭是否正常：任务计划停止任务后，`LastTaskResult` 一律记 `0x00041306`（被用户终止），与进程退出码无关，修复前崩溃退出码 1（[#279 实测](docs/evidence/clock-countdown-issue-279/README.md)）与修复后正常退出码 0（[#288 实测](docs/evidence/clock-countdown-issue-288/README.md)）都是这个值。判据是应用自己的退出码 0，加上诊断日志里的 `ProcessExited`（之前一条 `ExitConfirmationSkippedExternalClose`）。管理窗口仍打开时，用户取消确认后应用新建一个悬浮窗实例并重建托盘控制器，诊断日志记 `FloatingWindowRecreatedAfterExternalClose`；托盘恢复、单实例激活、复位窗口位置与提醒派发都使用新实例，不再对已销毁窗口调用 `Show()`。新实例按默认位置显示，被销毁窗口的快速新增草稿不保留，管理窗口的草稿与筛选保持原状；确认框打开期间暂停旧悬浮窗的时钟更新与提醒派发，取消后恢复。

### WPF-UI 局部主题边界（#205 / #314）

`ConfirmationDialog` 以 `Wpf.Ui.Controls.MessageBox` 承载确认框，但 WPF-UI 只在确认框窗口级 `Window.Resources` 中合并 `ThemesDictionary`（固定 `Light`）和 `ControlsDictionary`。该局部资源字典在进程内只构建一次并由各确认框实例共享，配色变化（含运行中切换系统对比度主题）时通过既有的 `ApplicationTheme.PaletteChanged` 通知刷新映射；WPF-UI 的 `Application.Current.Resources` 不得被修改，也不得把其隐式样式提升到主窗口、悬浮窗或其他次级窗口。

确认框在窗口资源作用域内把 WPF-UI 的 MessageBox、按钮和危险色资源键映射回本设计系统的暮蓝金霞 token（`BackgroundBrush` 薄雾紫、`InkBrush` 暮蓝墨、`BodyBrush` 站台靛、`CardBrush` 珍珠白、`PeachLineBrush` 冷紫边、`ControlBorderBrush`、`MainAction*` 站台靛釉面、`DangerColor` 危险深红 `#992E3D`、`RadiusControl` 8 DIP 圆角等），绝不引入默认 WPF 蓝色或旧暖粉色板。标题栏不再重复显示标题文字，正文里的 `ConfirmationHeading` 是可见树里唯一的标题，而窗口 `Title` 与窗口可访问名保持原标题；WPF-UI 的 Primary 按钮承载「取消」，并在真实模板加载后设置 `IsDefault` + `IsCancel`；Secondary 按钮承载参数化的确认文案（危险删除/退出用 `Danger` 深红底配 `#FFFEFD` 浅白字，完成确认用 `Primary` 站台靛底配 `#FFFEFD` 浅白字），配单层 `MainActionFocusBrush` 键盘焦点环。窗口以 `SizeToContent.Height`（`MinHeight=230`、`MaxHeight ≤ 420`）随内容自然取高，使 144 DPI 下标准 2–4 行确认文案（稿 27/28/31）正文零滚动条，超长文案仍由共享暮蓝 `ScrollBar` 滚到底。`ConfirmationCancelButton`、`ConfirmationConfirmButton`、正文和滚动容器的自动化 ID 保持既有契约，调用方继续使用同步 `Show` / `ShowDialog` / `Close` seam。

确认框 HWND 初始化后请求原生圆角、投影和 1 DIP 冷紫边（`PeachLineColor`）。系统接管边框时内容根为直角、无边框、内留 1 DIP；不支持时仅由内容根绘制 1 DIP 冷紫边、圆角 8 DIP，不嵌第二层外框。标题左侧的 22 DIP 装饰圆标不可命中、不进入自动化树，危险删除和退出用危险深红警示，普通完成用站台靛对勾，系统对比度下隐藏。正文行高 24 DIP，引用的对象名称统一使用中文直角引号「」。Enter/Esc 安全默认与焦点归还契约不变。

### 辅助技术与快捷键（#156）

- **装饰退出朗读**：手写体装饰文案（倒计时页两处、便签页装饰带一处、悬浮窗两处角落文案）与便签分段数量徽章内的裸数字一律使用 `SilentTextBlock`——不产生自动化 peer，元素整体退出自动化树，是 Web aria-hidden 的 WPF 等价映射；不再被当作独立内容控件朗读（旧「装饰文案」可访问名废除）。纯装饰图标（描边 Path、提醒中心来源图标块）继续不携带可访问名。数量语义由分段按钮可访问名「查看未完成/已完成便签，共 N 条」与命令栏数量文字承担，不因退出朗读而丢失。
- **标签关系**：主窗口全部带可见文字的字段（名称、截止日期、截止时刻、显示精度、月薪（元）、上班时间、下班时间、便签内容、便签日期、搜索便签、筛选弹层日期、新标签名称）通过 `AutomationProperties.LabeledBy` 指向可见标签，输入不再携带与标签重复的显式自动化名——同一字段只被读一遍；原更丰富的语境（「悬浮窗显示精度」「按便签日期筛选」）降级为该输入的帮助文本。不把 Web aria 属性原样搬到 WPF：一律映射为自动化名、帮助文本与标签关系。图标按钮与提醒规则单选继续有显式可访问名。
- **一处数量状态区域**：命令栏数量文字（`N 个待办` / `N 个倒计时`）是唯一的数量 polite 直播区（`AutomationLiveSetting.Polite`），#222 以无框纯文字呈现，不带卡片底、边框或图标；文字只在数值真正变化时更新，分钟级刷新不空播；分段徽章数字、分段名与筛选结果消息不再各自承担数量播报。工作区由页签选中状态与可访问名称表达，切页不再显示或重复播报“当前工作区”；筛选结果和业务操作消息保持各自原有语义。
- **讲述人播报（#216）**：直播区文本只经 `UiAccessibility.Announce` 更新。文本真正变化后，对该元素的自动化 peer 触发 `LiveRegionChanged`；相同文本不播报。播报级别仍是元素上既有的 `AutomationLiveSetting`：状态消息、字段错误、筛选结果和数量文字为礼貌，提醒送达失败为强制。悬浮窗底部在鼓励语模式下退出自动化树；金额模式与日历状态模式留在树中，可访问名等于当前底部文案。#229 金额隐藏时使用“今日已赚 ¥••••”，提供 Invoke 和键盘操作，但整个自动化子树不得含未遮罩金额。
- **Ctrl+F 分工**：主窗口便签页 Ctrl+F 聚焦便签搜索（与悬浮窗「Ctrl+F 搜索便签」的记忆一致）；倒计时页没有正文搜索，Ctrl+F 仍打开筛选弹层；悬浮窗 Ctrl+F 保持既有行为（切到便签工作区、展开并聚焦搜索）。
- **输入与提交（#224 / #308 / #328）**：管理窗现有 Ctrl+1/2/F/T/M/S、Ctrl+Shift+S 在文本输入焦点下生效；Ctrl+S 按当前工作区保存倒计时或便签。弹层或模态框打开时，全局快捷键不穿透。倒计时名称、截止时刻、新标签名称、月薪及工时单行字段 Enter 提交各自表单；设置与标签弹层使用局部 Enter，仍复用既有校验并聚焦首个无效字段。行内改名与放弃见「业务弹层与筛选」。两窗便签正文 Enter 换行，Ctrl+Enter 提交；管理窗口正文槽高 46 DIP，悬浮快速新增正文高 42–88 DIP，长正文可在输入框内纵向滚动。主要操作按钮 ToolTip 标示真实快捷键。
- **行删除与文本编辑（#224）**：管理窗倒计时/便签行和悬浮便签行内控件聚焦时，Delete 进入该记录既有删除确认，取消为安全默认；确认后仍提供撤销。文本焦点 Delete 保留字符编辑，Ctrl+A/C/V/X/Z 保留文本编辑语义；仅离开文本输入且当前窗口无弹层时，Ctrl+Z 才消费撤销。
- **倒计时键盘调序（#414）**：管理窗未到期倒计时行内按钮（「编辑」/「删除」）聚焦时，支持 `Alt+↑`（上移一位）、`Alt+↓`（下移一位）与 `Alt+Home`（一键移至首位）；按住连发（`IsRepeat`）抑制为单次移动，首项上移/置首与末项下移静默不写盘。重排并重建列表后，键盘焦点精确留在被移动倒计时的原触发按钮上，并经底栏礼貌直播区播报新位次。存在筛选条件、提醒来源临时揭示、内联编辑、业务弹层打开、指针拖拽激活或未到期不足两条时禁用且不干扰草稿。
- **筛选清除的可访问名**：筛选弹层便签日期「清除」按钮的可访问名为「清除便签日期筛选」，不是只读一个「清除」。
- **窗口复位/贴边入口**：悬浮窗提供两个非拖动入口——托盘菜单「复位窗口位置」与悬浮窗内 `Ctrl+R`；两者共用同一复位实现（隐藏或最小化先恢复为可见正常态，再把窗口夹回工作区；`Reanchor` 只在越界时移动，未越界的手动位置保持不变）。完成任务不依赖拖无边框窗，不做方向键微移。

### 次级窗口与共享控件

次级提醒规则编辑器沿用 `CanvasBrush`、`NoteBrush`、`PeachLineBrush`、`InkBrush`、`MutedBrush` 和 `DangerBrush`，取消时不改变主表单草稿。窗口内仅窗口级「完成」使用实心主行动（`PrimaryButton`），表单内的「添加规则 / 保存修改 / 保存副本」与「取消编辑」、窗口级「取消」均使用次级样式（`SecondaryButton`）；表单存在未提交输入时点「完成」自动校验并提交该规则，校验失败时拦住关闭并保留未提交输入，不悄悄丢弃（#322）。规则列表按内容取高，超过列表上限或剩余窗口空间时在列表内纵向滚动，表单以 `SpacingBlockGap`（12 DIP）紧随列表之后，规则少或手动拉高窗口时均不拉开列表与表单间的空白；末尾规则卡不再追加底部外边距（#322）。日历模式使用频率、间隔、开始日期、本地时刻和类型化选择器：周选择星期，月选择日期或最后一天，年选择月份及日期或最后一天；无效间隔与选择器分别归位到对应控件；所有日历控件保持连续 Tab 顺序；不显示自由格式 RRULE、例外日期、次数或截止日期。主题化日历的翻月按钮可访问名称固定为「上一个月」和「下一个月」。日历月视图固定为 7 个星期标题加 6 行 × 7 列日期格、年与十年视图为 3 × 4，同一视图的格子尺寸一致，日期格不小于 `32 × 30 DIP`，由 `DatePickerCalendarMonthGridLaidOut` 钉住。

规则编辑器分三层：

- 顶栏左侧是「提醒规则」与 `N / 8 条` 计数胶囊，右侧是 `36 × 36 DIP` 无框矢量关闭按钮（「关闭提醒规则编辑器」），拖拽区避开按钮。关闭和底部「取消」都放弃整份规则草稿。下拉或日历打开时，Esc 先收起当前弹层；没有弹层消费时，Esc 即使在编辑某条规则也直接放弃草稿并关闭窗口。只想退出单条编辑用「取消编辑」。
- 规则列表为空时显示铃铛与两行引导：“当前不提醒”“在下方设置提醒方式，再选择「添加规则」。”添加后换成规则卡。表单与「添加规则 / 保存修改 / 保存副本」及「取消编辑」放在同一张独立暖白卡上。引导卡与表单卡均为 `PanelBrush` 底、1 DIP `PeachLineBrush` 边、`RadiusOverlay` 圆角，四边内距 14 DIP。月份和日期下拉未选时显示「选择月份」「选择日期」静默占位，选中隐藏、清空恢复。固定间隔与提前量右侧标「分钟」，日历间隔单位随周期切换为「天 / 周 / 个月 / 年」。
- 窗口级「完成 / 取消」靠右固定在卡片外的画布底部。工作区高 `688 / 826 / 1032 DIP` 时核对底栏与缩放手柄可达；手动缩小到最小 `560 × 300 DIP` 时，给列表预留空间，列表与表单各自纵向滚动，字段、错误和单条操作都能滚入视口，顶栏和窗口级操作不随之滚走。规则列表与提醒中心列表均接入共享滚动边缘渐隐。

便签编辑区只显示“管理提醒规则”命令和规则数量摘要；倒计时编辑区改用「提醒规则单选组」（见 §4），不再提供独立的“管理提醒规则”入口，规则数量摘要也不显示。绝对一次、固定间隔、日历重复、新增、编辑、复制与删除集中在共享次级窗口；由倒计时进入时额外显示“倒计时相对”和提前分钟输入，错误紧邻该输入。

设置恢复窗与单实例激活失败提示窗（#406）先加载配色资源，再创建不透明无边框窗口（`WindowStyle.None`、`AllowsTransparency=false`）。`DwmWindowChrome` 请求原生圆角、投影和 `FloatingCoastRuleColor` 边框。系统接管时内容根留出 1 DIP 内边距。系统不支持或边框请求失败时，内容根改用 8 DIP 圆角和单层 1 DIP `FloatingCoastRuleBrush` 边框。标题空白可拖动，按钮不触发拖动。

两窗用 `LavenderMistBrush` 作底，正文用 `PlatformIndigoBrush`，行高 25 DIP，对比度至少 4.5:1。按钮复用 `PrimaryButton` 与 `SecondaryButton`，高度 44 DIP，圆角 8 DIP（统一消费 `RadiusControl`，#407）。靛蓝主按钮的文字对比度至少 5.1:1，次按钮用 `PearlBrush` 填充和 `FloatingCoastRuleBrush` 描边。字号取 `SecondaryWindow*FontSize`。已打开的窗口随系统对比度切换表面、边框、文字与按钮配色，关闭系统对比度后恢复。

#228 文案合同要求规则编辑器类型与行摘要使用“提醒一次 / 每隔一段时间 / 截止前提醒 / 按日历重复”，保留具体日期、时刻、间隔和提前量。便签不暴露“截止前提醒”，类型化领域记录、稳定 rule ID 与持久化 JSON 不随文案变化。

恢复选择窗显示备份的北京时间。左侧“不改设置，退出”初始获焦，此时按 Enter 退出。右侧“恢复备份并继续”是默认按钮，可按 Tab 移至该按钮后用空格确认。Esc 或关闭窗口都退出。恢复失败时只保留“退出”。选择前说明若原文件可读会逐字节另存。成功回读后，浮窗列表顶部按实际结果告知已另存或无法读取而未另存。状态行用 `DuskInkBrush`，自动换行，提供与文字一致的可访问名，只礼貌播报一次。正常启动时折叠该行，日历状态与撤销入口各自保留。

未能打开已有窗口时，提示先从任务栏或托盘打开，或关闭提示后重试。持续无响应时提示保存其他工作并正常重启电脑。“知道了”支持 Enter 与 Esc。

#323 规则编辑器日常字段词表与实时一句话预览：表单不再出现“日历频率 / 重复间隔 / 日历选择”等实现用语，改为日常说法并与字段可访问名及 `AutomationProperties.LabeledBy` 标签关系保持一致；每日周期无须选择具体哪几天时「具体哪几天」行收起（存在选择错误时仍展示错误）。表单底部常驻「规则预览」只读行（`CardBrush` 底 + 1px `PeachLineBrush` 边 + `RadiusCard` 圆角 + `SecondaryWindowMinorFontSize`），随任一输入变化实时更新，并与保存后规则行摘要共用同一套 `ReminderRulesEditorViewModel.Describe(ReminderRule)` 文案生成（有效草稿用 `InkBrush`，输入未补全或越界时以 `MutedBrush` 显示「请完善上方设置以生成预览」，系统对比度下自动映射到系统配色）；四个规则类型名称、类型化领域记录、规则 ID 与持久化 JSON 不变：

| 原实现用语 / 旧文案 | 最终日常说法 | 对应控件 / AutomationId | 可访问名与标签关系 |
| --- | --- | --- | --- |
| 日历频率（旧可访问名：日历重复频率） | 重复周期 | `ReminderRuleCalendarFrequency` | `Name` =「重复周期」，`LabeledBy` 指向「重复周期」标签；校验错误使用「请选择支持的重复周期。」 |
| 重复间隔（旧可访问名：日历重复间隔） | 每隔几个周期 | `ReminderRuleCalendarInterval` | `Name` =「每隔几个周期」，`LabeledBy` 指向「每隔几个周期」标签；校验错误使用「每隔几个周期必须是 1 到 999。」 |
| 日历选择 | 具体哪几天 | `ReminderRuleCalendarSelector` | `Name` =「具体哪几天」，`LabeledBy` 指向「具体哪几天」标签；星期复选与月/日/最后一天控件同步挂接该标签关系 |
| 日历重复月份（旧可访问名） | 具体月份 | `ReminderRuleCalendarMonth` | `Name` =「具体月份」 |
| 日历重复日期（旧可访问名） | 具体日期 | `ReminderRuleCalendarDay` | `Name` =「具体日期」 |
| 显式选择最后一天（旧可访问名） | 最后一天 | `ReminderRuleCalendarLastDay` | `Name` =「最后一天」（与复选框可见文案一致） |
| *(新增)* 表单实时预览 | 规则预览 | `ReminderRulePreview` / `ReminderRulePreviewSurface` | `LabeledBy` 指向「规则预览」标签，自动化名称随预览文案实时更新 |

可访问名称必须包含动作、状态和对象；分段控件与状态标题的可见文本不随动作改变，辅助技术名称可以准确说出“未完成/已完成”和数量。

### 倒计时紧凑输入

倒计时页以列表为先（#221）：新增默认只显示名称、日期、添加按钮与展开入口；展开后显示截止时刻（可键入单框 `HH:mm:ss`，#328）、标签及提醒规则，编辑现有记录自动展开并显示「编辑倒计时」，取消返回折叠新增。收起、切页和隐藏管理窗口保留未保存草稿，保存与取消沿用各自既有重置语义。列表占据编辑区以下的剩余高度，首选尺寸至少完整显示三行；窗口增高时列表可视高度随之增长。最小内容高度由身份区、命令栏、状态栏、实际编辑卡高度和列表最小可读视口共同决定，低于该高度保留外层滚动，控件和字体不缩放。

命令栏齿轮与悬浮便签页的「设置」打开同一显示设置弹层（可视面宽 `444 DIP`），不占列表高度。先聚焦显示精度，Tab 在层内循环。右下角并排放次级「取消」与主行动「保存设置」。显式取消才还原已保存的显示精度、月薪和上下班时间，清除字段错误及对应底栏错误，关层并返焦齿轮；Esc 或点击层外只收起，保留草稿供下次编辑和退出检查。窗口置顶独立生效，不属于偏好草稿。校验错误贴字段显示并镜像到底栏，保存成功显示「设置已保存」。

主窗口倒计时编辑区与设置区的文本框、日期框和下拉框统一为 `41 DIP` 高（#237 由 `56` 等比收缩），字段标签消费 `TypeCaptionFontSize`（13px SemiBold），输入内容消费 `TypeBodyFontSize`（16px），内部横向留白 `12 DIP`（由 `16` 等比收缩；名称、截止日期与截止时刻的前导图标位为 `36`）。名称和日期继续按内容职责分配宽度；#328 起截止时刻收口为单一可键入 `HH:mm:ss` 文本框（宽 `200 DIP`、表格数字、禁用 IME、复用 `TimeInputBehavior` 并支持光标所在时/分/秒分段上下键步进与边界回绕，新增默认当前北京时间，编辑原样回填），替代原三联时/分/秒下拉框，不再将时、分、秒拆成三个下拉并排比较；#329 将同一可键入 `TimeInputBehavior`（`HourMinute` / `HH:mm`，同样支持直接键入、上下键分段步进、失焦/提交校验、`InputErrorState.HasError` 暖粉错误边界与 `LabeledBy`）铺到规则编辑器规则时间（首次提醒/本地时刻）、提醒中心懒创建自定义稍后时间与显示设置上下班时间（`WorkStart` / `WorkEnd`），三处既有领域值、默认值、校验规则（含自定义稍后严格晚于当前北京时间、下班时间晚于上班时间）与错误位置均保持不变，并由独立窗口验证项目产出 `RuleEditorTimeInputTypingValidationAndPreview`、`ReminderCenterCustomSnoozeTypeableTimeInput` 与 `MainWorkHoursTypeableTimeInputAndValidation` 验证事实。相邻的标签选择器、保存与取消动作与输入行同高，不制造额外视觉台阶。日期框宽度是等比收缩的例外：共享单框日期模板的 `36 DIP` 箭头列（#312 与 `ComboBox` 统一，外框圆角 `RadiusControl`、内槽留 1 DIP 边框位）不随管理窗口收缩，16px 正文下「2031 年 12 月 31 日」连同 `36/12` 留白约需 `236 DIP`，因此倒计时截止日期框与便签日期框统一 `242 DIP`、筛选弹层日期框与提醒中心自定义稍后日期框（默认 `11` 留白）均为 `216 DIP`，名称列与便签内容列让出宽度；规则编辑器日期框在默认 `640 DIP` 与最小 `560 DIP` 宽度下与相邻可键入时间框保留 `SpacingUnit`（8 DIP）间距并仍完整容纳最长日期；全部六处生产日期框均由 CSharp 套件的日期框裁切几何断言（`DatePickerTextFits`）与独立窗口验证事实守住（#190 / #237 / #312）。

输入控件只使用 §2 的分层角色：`InputSlotBrush` 纯白内槽、`InputSlotBorderBrush` 常态细边、`InkBrush` 文字与 `MutedBrush` 图标/占位文，顶缘由 `InputSlotInsetBrush` 提供 1 DIP 微内凹。悬停边界使用 `InputSlotHoverBorderBrush`；文本框、下拉框、日期框的有效键盘焦点统一使用 2 DIP `MainActionFocusBrush` 边界，不与红色错误共享 `ActiveBrush`，也不依赖默认系统蓝。其他非输入控件的焦点色不在本段扩改。生产下拉框点击文字区域即可打开，命中规则与日期选择器一致；截止时刻、规则时间、自定义稍后时间与上下班时间均复用共享输入文本框样式与 `TimeInputBehavior`，直接承接键盘输入、失焦与提交校验及上下键步进（#328 / #329）。编辑区顶部到列表底部使用连续的不透明 `BackgroundBrush` 底层，编辑区与设置 Popup 各有边界，保证真实 WPF 控件及区块间距都不依赖装饰 raster 中历史控件位置；这层底层的顶边落在顶部暮色海岸装饰带下沿（`MainCoast.cs` 常规 `174 DIP` / 紧凑 `96 DIP` 海岸画幅下沿）之下，与便签页一样不盖住装饰带里的三只玩偶，由 `DecorationBandCharactersUnobstructed` 探针钉住；不得引入默认系统蓝、独立灰阶或新的输入框专属色板。

### 倒计时编辑错误反馈与主次行动（#151）

- 字段级校验按字段拆开：名称、截止日期、截止时刻（失焦或提交时校验 `HH:mm:ss`，#328）的校验错误分别以独立错误行出现在对应字段下方，文字 `DangerBrush`、字号消费 `TypeCaptionFontSize`（13px，管理窗口降档后）、可换行、不裁切；提交失败聚焦第一个无效控件（若截止时刻出错且编辑区已收起则先自动展开再落焦）；字段值修正后对应错误立即清除。#303 给来源输入增加自己的错误边界：有效且有焦点为 2 DIP `MainActionFocusBrush`，出错无焦点为 1 DIP `DangerBrush`，出错有焦点为 2 DIP `DangerBrush`；三种边界共用既有输入槽，状态切换不改变控件或兄弟元素几何。系统对比度下暖珊瑚焦点映射 `Highlight`、错误映射 `WindowText`，并继续以边厚及可见错误行提供非颜色线索。错误行的名称与帮助文本携带完整消息，来源控件帮助文本同步，错误行以礼貌直播区播报（与悬浮窗快速新增同一套语义）。#313 将同一规则铺到全应用其余全部具备校验错误的表单表面：管理窗口便签编辑（新增与编辑态 `NoteText` / `NoteDate`）、显示设置弹层（`MonthlySalary` / `WorkStart` / `WorkEnd`）、标签管理（`NewTagInput` 与各行改名输入）、跨主窗与浮窗复用的 `TagSelector`（`CountdownTags` / `NoteTags` / `FloatingTags` 新建失败态）、悬浮窗快速新增（`FloatingNoteText` / `FloatingNoteDate`；悬浮窗搜索 `FloatingNoteSearch` 为实时筛选无校验错误态，保持暖珊瑚 2 DIP 焦点边与系统对比度 `Highlight`）、提醒规则编辑器全部可出错输入（模式、首次提醒日期/时刻、固定/自定义间隔、相对偏移、日历周期/间隔/月份/具体日期）以及提醒中心自定义稍后（日期与时间）；由独立窗口验证项目产出 `MainAndFloatingFormErrorBordersSpread` 与 `SecondaryWindowsFormErrorBordersSpread` 验证事实。
- 唯一错误行（保存失败等工作区级错误）不设固定高度、不使用省略号，长错误完整换行可见；错误出现时同步在唯一错误行镜像首个字段错误消息。
- 偏好（月薪、上下班时间，#329 上下班时间接入 `TimeInputBehavior` `HH:mm` 与上下键步进及失焦/提交校验）格式及范围错误出现在对应字段下方，同时为所有出错字段挂接 `InputErrorState.HasError`（提交失败聚焦首个出错字段并镜像首错到底部状态栏）；不再只出现在窗口底栏。错误同样在对应字段修正后立即清除。
- 每页一枚实心主行动：倒计时页是「＋ 添加倒计时」，便签页是「＋ 添加」，均使用当前 `MainActionGradientBrush` + 浅白文字；显示设置弹层内的主行动为「保存设置」。
- 底部状态栏消费状态条表面：`MainStatusBarSurface` 以 `StatusBarBrush` 为底、1px `PeachLineBrush` 边、圆角消费 `RadiusOverlay`、内边距 `10,6`（#237 由间距节奏 `14,8` 等比收缩）；#217 错误字 `DangerBrush` 在该表面实测 4.92 ≥ 4.5 信息文本门槛，不达标时改用更深文字色而不放宽门槛。
- 排版与间距：编辑卡与偏好卡区块标题落 `TypeH2FontSize`（20px，#197 收敛标题阶梯后随管理窗口降一档）；字段行组间距消费 `SpacingFieldRow`（10px），错误行上间距消费 `SpacingUnit`（8px），不再使用与节奏无关的随机边距。

### 列表空态：真实居中、滚动边界与填写引导（#248 / #304）

- 三种空态各有自己的文案与动作。首次无数据：角色、标题「还没有倒计时」/「还没有便签」、说明，加一枚填写引导。筛选无结果：只有「没有符合当前筛选条件的倒计时。」/「没有符合当前筛选条件的便签。」与「重置筛选」，重置后列表恢复结果。便签当前分段一条已保存的记录都没有（另一分段有）：说明是哪个分段空着，不提筛选、不给重置——已完成分段「还没有已完成的便签」+「完成的便签会出现在这里。」，未完成分段「没有未完成的便签」+「便签都已完成，可以在「已完成」里查看。」。分段里有记录、只是被筛选挡住时，仍按筛选无结果处理。
- 每页的添加入口只有表单里的实心主行动（「＋ 添加倒计时」/「＋ 添加」），空态里没有写着「添加」的第二个按钮。首次空态的填写引导「填写倒计时名称」/「填写便签内容」用 `MainEmptyStateGuideButton`（#304 更新常态可点性）：基于 `MainSecondaryButton`，常态采用柔和暖粉底（`PinkTintSoftBrush`）、1px `SecondaryCapsuleBorderBrush` 轻柔暖边、`InkBrush` 文字（远高于 4.5:1）与模板内不可命中的矢量上指箭头（`Path` 绑定前景），`MinHeight = 32`、`Padding = 13,0`、`RadiusControl` 圆角，常态一眼可辨认为可点，同时视觉权重明显轻于表单唯一实心主行动（`MainActionBrush`）；悬停经 `MotionBehavior` 切至 `PinkTintBrush` 底与 `ActiveHoverBrush` 边，焦点与按压沿用常驻 2px `ActiveBrush` 焦点环，系统对比度下映射 `Window` / `WindowText` / `Highlight`；点击仍只把焦点交给表单的名称/正文输入框，不重置编辑器、不清已填的草稿、不新增记录。可访问名与可见文字相同。
- 空态在列表实际视口里居中，不写死位置。便签列表内容是 `Auto/Auto/*` 三行 Grid：未完成行、已完成行各占一行，空态占最后的 `*` 行（#251 起状态分段移到视口上方的列表工具条，内容上边距 13 → 8；空态区上边距 8 → 0 与之相抵，空态上下各留 8 DIP）。ScrollViewer 以无限高度测量时 `*` 行按内容取高，排布时分到视口剩余高度，所以空态不靠最小高度补偿，也就没有虚假滚动范围，并在整个列表视口里水平、垂直居中。倒计时空态同样居中于整个列表视口；列表内容的 `MinHeight` 与 `UpdateCountdownListHeight` 的最小列表高度同源，最小尺寸下也不溢出。
- 真实溢出照常滚动：内容超过视口时保留滚动条，滚轮、拖动 thumb、键盘 PageDown 与滚到底都可用，末行和每一行的操作都能滚进视口完整可见。
- 验证：`MainEmptyStatesFitListViewport` 在首选 864×1000、工作区缩小（864×802 / 864×664）、最小 720×560 与真实 WM_DPICHANGED 五个隔离窗口里各量 6 种空态的可滚范围、滚动条、居中和滚进窗口后的完整可见；DPI 档同时覆盖文字放大（经典 WPF 按窗口 DPI 光栅化文字，见 #134）。`MainEmptyStatesGuideToSingleAddEntry` 守文案、动作、常态可辨认的轻量引导与唯一添加入口，`MainListOverflowScrollsAndReachesActions` 守真实溢出；#304 另由 `MainWindowCommandBarHeaderAndNoteRowsAligned` 与 `MainWindowEmptyStateAffordanceAndHighContrastRibbonCollapse` 守住命令栏对齐、切页标题不变、便签新增/编辑行对称留白与取消内边距、空态常态可点及悬停/焦点/对比度反馈，以及系统对比度下装饰带收起与恢复。上述验证事实全部由独立 `MinminCountdown.WindowVerification` runner 产出，产品 `--validate-only` 不再重复运行或输出。源码树模式下首选与最小尺寸的空态实拍由同一 runner 写进本次运行证据目录 `logs\ui-captures\<时间戳>-empty-states\`，只供核对、不进门禁。

### 工作台密度与列表工具条（#251）

- 回收的是空白，不是可读性：13 DIP 文字下限、2px 焦点环、24/28 DIP 紧凑命中与 36 DIP 分段 / 搜索输入都不变，不恢复整窗 `Viewbox` 或 `LayoutTransform`，`864 x 1000` 首选尺寸、`720 x 560` 最小尺寸、工作区夹回与窗口级滚动兜底照旧。
- 倒计时编辑卡：折叠新增态卡内只剩上下 13 DIP 内边距（加 1px 边框）。标题与首个字段行之间的 `SpacingFieldRow`（10）挂在 `CountdownEditorHeading` 下沿、随标题收起；唯一消息行 `CountdownMessage` 没有文本时收起（`MainEditorMessage`，写入仍只经 `UiAccessibility.Announce`，出错时出现并照常播报）。编辑卡到列表消费 `SpacingBlockGap`（18 → 12）。列表与页面下缘之间的 21 DIP 是右下手写体装饰的位置，日间态不回收；系统对比度隐藏手写装饰时其中 16 DIP 占位收起，与状态栏保持 `SpacingBlockGap`（12 DIP）（#304）。首选尺寸下倒计时列表视口由 v71 的约 490 DIP 回收到不低于 525 DIP（下限由 `MainWorkbenchDensityReclaimed` 守）。
- 便签编辑卡按内容取高，字段标签用纯文字。首行多行正文槽固定 46 DIP，日期、添加或保存、编辑态「取消」均高 41 DIP，顶边齐平。日期列宽 242 DIP，正文列吸收剩余宽度；标签与输入共用列定义，「取消」继承 `MainSecondaryButton` 的 `13,0` 内边距。次行「管理提醒规则」（宽 150 DIP，左嵌 `14 × 14 DIP` 描边铃铛）与标签选择器同高 41 DIP，规则数量摘要在第四列靠左、垂直居中，允许换行，不另占一行。
- 卡内上下各 10 DIP、左右各 18 DIP，空的 `NoteMessage` 收起；编辑态标题与字段错误出现时列表让出高度。编辑卡到列表卡、列表卡到状态栏均留 `SpacingBlockGap`。日间态 `NotesWorkspaceBody` 总高 721 DIP，除去 87 DIP 装饰带占位后有效内容高 634 DIP；系统对比度下收起占位，扩大列表区。
- 便签列表工具条 `NotesListToolbar` 固定在 `NotesListRegion` 之上，外边距 `15,9,15,0`。左侧「未完成 / 已完成」分段（`ActiveNotesSegment` / `CompletedNotesSegment`）高 42 DIP，右侧「搜索便签」标签和 36 DIP 搜索框与分段共用水平中线。长列表滚动、搜索、筛选和多选时工具条保持原位。首选尺寸下列表首屏给便签行的视口由 v71 的约 276 DIP 回收到不低于 345 DIP。
- 搜索框左右各留 36 DIP。文本非空时，右缘显示 `24 × 24 DIP` 无框「清除便签搜索」按钮，Tab 从搜索框可到达；点击或键盘激活即清空、刷新列表并返焦搜索框。空文本时按钮折叠，Tab 跳过它，直接进入下一可见操作或列表。
- 多选时在工具条与列表间显示 `PeachTintBrush` 横幅，1 DIP `PeachLineBrush` 暖边、`RadiusControl` 圆角，外边距 `15,6,15,0`、内边距 `10,4`。左侧 `6 × 6 DIP` 圆点与半粗「已选择 N 条」直播计数，右侧为带对勾的「完成所选」、带垃圾桶的「删除所选」与「取消选择」；删除常态透明、图文用危险色。横幅与状态/日期分组使用可中断高度揭示，键盘或关闭客户区动画时即时切换。
- 首条未到期倒计时使用 `MainPrimaryCountdownTopBrush → MainPrimaryCountdownBottomBrush` 极浅樱花渐变、3.5 DIP 圆头强调轨和不可命中的主角徽章（按截止时间模式显示「最近期待」，进入自定义顺序后切换显示「优先关注」，恢复按截止时间后变回「最近期待」；直接跟在首行标题文本后，完整 30 字标题不换行、不裁切，标题与徽章在 864 与 720 DIP 下均不侵入固定剩余时间列）；已到期首项不套用。双工作区空态角色为 120 × 84 DIP，衬 136 × 136 DIP 光晕。
- 底部两行按 `732 + 52 DIP` 布局，首选尺寸下状态栏距窗底约 12 DIP。右侧无已应用条件、无操作消息时留空；有筛选或有效便签搜索词时用 `BodyBrush` 显示「已筛选：」加命令栏当前记录计数，倒计时到期使结果数改变时同步刷新。操作反馈优先：成功才用 `StatusSuccessBrush`，停留 3 秒后经 200ms 淡出，悬停或聚焦暂停；错误保留到处理为止。消息清除后按当前条件恢复摘要或留空，取消写盘失败的显示设置也遵循此规则。
- 验证：`MainWorkbenchDensityReclaimed`（窗口短验证里的 `MainWorkbenchDensity`）在首选、工作区缩小（864×802 / 864×664）、720×560 与真实 WM_DPICHANGED 五个隔离窗口里装入十二条倒计时与十四张便签，量编辑卡内留白、区块间距、首选尺寸两个列表的视口下限（倒计时 ≥ 525、便签行 ≥ 345），滚动时编辑卡与分段原位不动，以及顶部、滚到底、搜索、标签筛选、多选五种状态下分段、搜索与批量操作不越出列表卡、不落进滚动视口、互不重叠、文字不低于 13 DIP、命中不低于 28 DIP，并逐个滚进窗口可视区后完整可见；同时确认布局链上没有 `Viewbox` 或非单位 `LayoutTransform`。源码树模式下首选、最小与 DPI 档的五种状态实拍写进 `logs\ui-captures\<时间戳>-density\`，只供核对、不进门禁。

### 基础控件状态契约（#133）

App.xaml 控件模板段对基础 WPF 控件提供统一状态语言，全部引用 §13 token：

| 状态 | 统一口径 | 说明 |
| --- | --- | --- |
| 常态 | 表面按控件既有角色；次级按钮使用 `SecondaryCapsuleBrush`，输入槽使用 `InputSlotBrush`，行内动作透明 | 分别消费容器柔边、次级暖边、输入玫瑰陶土边或零外框，不再统一深泥棕硬边 |
| 悬停 | 主行动用 `MainActionHoverGradientBrush`，次级软胶囊用 `SecondaryCapsuleHoverBrush`，输入用 `InputSlotHoverBorderBrush` | 次级 hover 从 `#F9EAE1` 升至 `#FCEEE7`（相对亮度 +3.7815%），`MotionHoverDuration` 120ms ease-out |
| 按压 | 主行动 `#A62642`，次级 `SecondaryCapsulePressedBrush`；常驻 `FocusBorderThickness`（2px）透明环换 `ActiveBrush`，内容以 `RenderTransform` 缩至 0.97 | `MotionPressDuration` 100ms ease-out；可见 Surface Margin=0，外边界与兄弟位置不变 |
| 键盘焦点 | 仅键盘导航设置自定义 `FocusVisualState.IsKeyboardFocusVisible` 后显示焦点边；文本框、下拉框、日期框用 `MainActionFocusBrush`，其余常规控件用 `ActiveBrush`；主操作按钮、浮窗选中胶囊与已勾选置顶沿用 `MainActionFocusBrush` | 单层 2 DIP 环以 -3 DIP 外扩，鼠标点击取得焦点不残留环 |
| 禁用 | 整体 `Opacity` 0.45 | 全控件统一取值 |

- 覆盖范围：`Button`（含 Primary/Secondary/FloatingAccent/Danger/IconButton/CalendarNavigationButton）、`ToggleButton`（SegmentButton 族、FloatingHeaderSegmentButton、FilterOptionButton、TagToggleButton）、`CheckBox`、`RadioButton`（隐式样式见 §4 提醒规则单选组）、`ComboBox`、`DatePicker`、`TextBox` 和 `ToolTip`。三类输入槽共用 `InputSlotHoverBorderBrush` 悬停边、`MainActionFocusBrush` 有效键盘焦点边和 `DangerBrush` 错误边；下拉与日期框展开时也点亮焦点边。`ToolTip` 非交互，只承担主题化常态。
- 反馈节奏：hover 颜色使用 `MotionHoverDuration`（120ms）ease-out，按压缩放使用 `MotionPressDuration`（100ms）ease-out；焦点反馈仍即时生效。除 §9 独立画布层滑动胶囊的 `Width` 例外，过渡只作用于颜色、透明度或 `RenderTransform`，不改布局属性；该例外也不参与兄弟排版。颜色对比与状态几何由 `MainHoverStateContrastIsPerceivable`、`MainPressedStateGeometryStable`、`MainMouseClickDoesNotLeaveFocusRing`、`MainKeyboardFocusRingShowsOnTab` 和 `MainSelectedTabWeightDominates` 五项验证字段钉住。
- 分段控件选中或取消选中时，前景与底色在同一帧切换到目标色，避免白字先出现于尚未变深的底色、深字先出现于尚未退去的深粉底。此规则不改变悬停与按压过渡；管理窗口的底层滑动胶囊按 §9 同时过渡位置与宽度，按钮自身选中表面保持透明。
- MainWindow 本地样式（`MainSegmentButton`、`MainNotesSegmentButton`、`MainReminderModeRadio`、`MainTopmostCheck`、`MainNoteCompletionCheck`、`MainReminderHelpButton`、`MainNoteDateDisclosureButton`）沿用窗口内模板：#133 仅对其中两处激活页签文字执行 §13.4 换绑。#152 已补齐遗留缺口：`MainSegmentButton`/`MainNotesSegmentButton`/`MainReminderHelpButton`/`MainReminderModeRadio`/`MainNoteDateDisclosureButton` 具备按压（环换 `ActiveBrush`，与键盘焦点同语言）与禁用（整体 `Opacity` 0.45）外观；`MainPrimaryButton`/`MainSecondarySolidButton`/`MainTopmostCheck`/`MainNoteCompletionCheck` 的焦点/按压改为常驻环变色（见下方「主窗可操作性」）。
- 图标按钮必须具备 `AutomationProperties.Name`；动态列表行、标签芯片与分段按钮通过既有 `UiAccessibility`/`NameControl` 命名并经 `ToggleButton`/`CheckBox` 的 Toggle 语义暴露选中状态（MainWindow.xaml.cs / FloatingWindow*.cs 既有接线，#133 复核无缺口）。
- #217 选中态：筛选芯片常态用 `CardAltBrush` + `ControlBorderBrush`；选中后用 `PeachTintBrush` + `PeachRailBrush`，左侧出现同色矢量勾号。勾号槽位常驻，不因切换挤动文字；非文本差异以选中后新增勾号对浅底 ≥3:1 验收，不把两种浅底本身的微小色差当作唯一信号。主窗与浮窗完成勾选用 `SuccessBrush` 底及白色勾号，悬停、按压和键盘焦点仍用 `ActiveBrush` 边；普通标签复选不使用成功色。
- #217/#306 滚动条：共享滚动条（`App.xaml` 隐式 `ScrollBar` 样式，覆盖管理窗口的两个列表与窗口级滚动、提醒中心、规则编辑器及弹层内滚动）通过 `SharedScrollBarHitRail` 保持 `10 DIP` 命中轨（纵向右缘对齐、横向底缘对齐，与浮窗 #157 同样以模板轨隔离系统滚动条列宽）。静止时 `ThumbSurface` 通过 `ScaleTransform` 呈 `4 DIP` 可见宽度，指针进入命中轨或拖动滑块时展开至 `10 DIP`（拖动中指针离轨仍保持 `10 DIP`）；颜色角色与对比度不变——静止与悬停均为不透明 `ControlBorderBrush`（对 Background/Canvas/Card/Panel/CardAlt/Note/NoteWhite/ReminderPage 对比度 `3.38–3.76 ≥ 3:1`），拖动为不透明 `ActiveBrush`（`3.27–3.63 ≥ 3:1`），系统高对比度下自动随语义画刷映射。展开与收起由 `ScrollBarMotionBehavior` 仅驱动 `ScaleTransform`、消费 `MotionHoverDuration`（120ms）与 `MotionEaseOut` 并以 `SnapshotAndReplace` 支持中途反向，系统关闭客户区动画时直接到位；滚轮、拖动滑块、键盘翻页和点击轨道翻页（含横向左右翻页）照常可用。由独立窗口验证项目 `SharedScrollBarRestingThinAndExpandBehavior` 与 `SharedScrollBarMotionAndInteractionsWork` 两项验证事实守住。悬浮窗既有局部 4px thumb 滚动条不变：继续使用不透明的 1px `ControlBorderBrush` 边、内部填充 normal/hover/drag 的 0.52/0.78/0.96 透明度与 10px 命中轨及内容安全区，运行态按实际 `TaskCard` 外侧邻色测量 alpha 合成后边界 ≥3:1。

### 日期与下拉接入（#206 / #312）

下拉列表和日历外框沿用「业务弹层与筛选」的 1 DIP 暖瓷边与弥散投影。未选中的下拉项与日历日、月、年格悬停用 `OverlayHoverBrush` 暖蜜桃浅底。选中态优先：下拉项保留 `SegmentSelectedBrush` 蜜桃底和 `SegmentSelectedForegroundBrush` 深字，日历格保留 `MainActionBrush` 珊瑚底和 `MainActionTextBrush` 浅字，今日描边不被悬停覆盖。系统对比度下浮层用窗口底与窗口文字边，悬停和选中均用高亮底与高亮文字。`ThemeLayeredControlSurfacesAndContrast` 在实际打开的列表和日历各级视图中核对。

日期框与下拉继承 WPF-UI 4.3.0 对原生 WPF 控件提供的样式，暖粉模板继续使用本节的现役色彩、状态和箭头几何。#312 将共享 `DatePicker` 模板收口为与 `ComboBox` 同构的单一外框（`Surface` 外框 + 固定 1 DIP 边框位的 `ContentSlot` + `RadiusControl` 圆角 + `MinHeight 40` + 右侧 `36 DIP` 箭头列与 `0,9,9,0` `ArrowSurface`），全应用六处日期框（管理窗口倒计时截止日期、便签日期、筛选日期，悬浮窗快速新增便签日期，规则编辑器首次提醒/开始日期，提醒中心自定义稍后日期）同步采用：文本区在左、日历下拉箭头位于同一外框边界之内、无缝隙、无内层双边，`PART_TextBox` 与 `PART_Button` 不再各自绘制独立边框与底色；规则编辑器日期框与相邻可键入时间框保留 `SpacingUnit`（8 DIP）间距。整框键盘焦点仅由外层 `Surface` 绘制单层边界（有效态 2 DIP 暖金 `MainActionFocusBrush`，出错无焦点 1 DIP / 出错有焦点 2 DIP `DangerBrush`，系统对比度映射 `Highlight` / `WindowText`，禁用态由 `DisabledStateBehavior` 统一驱动 `Surface,ContentSlot`，均无布局位移），箭头按钮 `PART_Button` 保持 `FocusVisualStyle={x:Null}` 与 `HostDrawsFocus=True` 且仍为键盘 Tab 停靠点。点击文字区（释放时打开）与点击箭头均可打开主题化日历，只读中文日期格式（`yyyy 年 M 月 d 日`）、Esc 取消并还原旧日期、日历方向键与 `7 + 6×7` 月视图网格及焦点归还均保持不变，最长日期「2031 年 12 月 31 日」在全部六处（含规则编辑器与提醒中心最小宽）完整显示不裁切。既有 `DatePickerTextFits` 与 `DatePickerCalendarMonthGridLaidOut` 保留原名并覆盖全部六处及 `32 × 30 DIP` 格尺寸，新行为由独立窗口验证项目产出 `DatePickerSingleBoxGeometryAndFocus` 与 `DatePickerSingleBoxInteractionAndLongestDateFit` 两项验证事实。历史基线条目描述当时实现，当前源码与重新捕获的视觉基线分别验收。

### 主窗可操作性与紧凑命中（#152）

- **常驻焦点环**：主窗口本地控件（`MainPrimaryButton`、`MainSecondarySolidButton`、`MainSegmentButton`、`MainNotesSegmentButton`、`MainReminderHelpButton`、`MainReminderModeRadio`、`MainNoteDateDisclosureButton`）的键盘焦点一律使用常驻 `FocusBorderThickness`（2px）透明环变色实现，悬停/按压/焦点均不得改写 `BorderThickness` 挤压布局。#217 主按钮（`＋ 添加倒计时`/`＋ 添加`）与已勾选的 `窗口置顶` 使用调深的 `MainActionFocusBrush` 暖珊瑚；未勾选置顶使用常规 `ActiveBrush`。模板自己画键盘焦点的控件不得再套 `FocusVisualStyle` 第二套描边，包括：模板自带常驻 `FocusRing` 的控件（含上列样式，以及共享隐式 Button 模板的 `MainSecondaryButton`、`MainIconButton` 与标签选择触发按钮）；获焦时由模板把输入面边界换成 2px `MainActionFocusBrush`（出错时为 `DangerBrush`）的文本框、下拉框与日期框。WPF 会在 Alt、Tab、方向键时绕过 `FocusVisualState` 单独点亮装饰层，鼠标点过的控件按 Alt 也会亮。装饰层画在实际获焦的元素上：日期框的 Tab 焦点落在模板里的打开日历按钮（`PART_Button`），整框边界由日期框模板的 `IsKeyboardFocusWithin` 触发器画，所以这枚按钮同样不带 `FocusVisualStyle`。只有模板不画焦点的键盘停靠点消费 2px 暖边 `MainKeyboardFocusVisual`：主窗的列表区与状态行，悬浮窗列表 `FloatingBodyScroller`，标签选择器弹层、提醒中心与提醒规则编辑器里的滚动列表。这层装饰定义在 `App.xaml`，各窗口共用。`MainPrimaryAndPinSingleFocusStroke` 遍历键盘路径守住这一条。规则落在样式上：`App.xaml` 与 `MainWindow.xaml` 中模板自己画焦点的样式都把 `FocusVisualStyle` 设为 `{x:Null}`；点亮焦点环的 `FocusVisualState.IsKeyboardFocusVisible` 只保留为模板状态，由 `KeyboardFocusPolicy` 在 `App` 静态构造注册的类处理器统一维护，指针在控件上按下随后获焦不点亮，Tab、方向键与程序移交的获焦一律点亮。任何窗口与弹层里 XAML 声明或代码新建的控件因此都不需要逐个接线。打开日历按钮（`PART_Button`）不自绘边框或焦点环，日期框模板给它标 `FocusVisualState.HostDrawsFocus` 并清掉 `FocusVisualStyle`，类处理器不点亮它，整框只剩日期框外层 `Surface` 画的一道边界（#312）。#255 将输入来源、模板/宿主绘制归属、装饰层资格与单层描边判定统一收进 `KeyboardFocusPolicy`；金额文字沿用同步指针获焦与键盘激活语义，也由该策略维护焦点状态。窗口只应用策略，验证器与焦点实拍查询同一接口；`KeyboardFocusPolicyBehavior` 的直接 WPF 夹具补充规则反例，不替代真实 Tab 遍历与裁图。焦点可见判定统一为 `KeyboardFocusPolicy.KeyboardFocusDrawnOnce`，读实际获焦的元素：装饰层只认 `MainKeyboardFocusVisual`，而且只给模板不画焦点的停靠点；其余停靠点要模板焦点已点亮，日期框的打开日历按钮自己的环不得点亮。主窗 Tab 路径用这条判定；悬浮窗两个工作区（含便签「…」菜单与标签选择器弹层）以及提醒中心、提醒规则编辑器、设置恢复与激活失败窗，由 `FloatingKeyboardFocusDrawnOnce` 与 `SecondaryWindowKeyboardFocusDrawnOnce` 沿 Tab 顺序走一圈用它核对。
- **选中粉底/实心粉邻色**：选中页签（`PinkTintBrush`）的焦点环与粉底之间常驻 1px 间隙（Surface 外缩 3），环的实际邻色是容器 `CardAltBrush`（实测 3.50 ≥ 3:1）。#217 悬浮窗选中实心粉工作区胶囊仍用暖珊瑚外环，但按外侧 `FloatingHeaderSurface` 的实际背景量度（3.75 ≥3:1），不能以内侧深粉填充冒充外侧邻色。键盘焦点环按上下文钉唯一期望 token，不存在仅匹配 token 就放过对比度的分支。
- **悬停区分**：未选中页签悬停使用 `CardAltBrush` + `ActiveHoverBrush`，不得复用选中实心底；选中页签统一使用 `PinkTintBrush` 底和 `SemiBold` 字重，悬停不得反转层级。
- **帮助聚焦**：提醒规则 `?` 帮助在键盘聚焦时即时打开与悬停相同的 ToolTip 说明，并以 `AutomationProperties.HelpText` 提供同一份帮助文本。
- **紧凑命中下限（24 DIP）**：主窗口真实 DIP 布局中，便签完成勾选与提醒规则帮助的命中区不得低于桌面紧凑下限 24 DIP——两者命中槽位随管理窗口等比收缩为 28 DIP，勾选可见框 18 DIP 居中（勾号 10 x 7、圆角 `RadiusChip` 5，#250 由 4 归并）。悬浮窗既有 36 下限与头部 3px、滚动条 10px 例外不变、不借此放宽。筛选芯片（`FilterOptionButton`/`TagToggleButton`）高度与日历翻月按钮（`CalendarNavigationButton`）统一为 36，筛选芯片相邻间距 8（含筛选标签芯片 0,0,8,8）。
- **倒计时行主阅读轴与辅助带（#247）**：倒计时行为两行两列。首行是主阅读轴：名称（`TypeBodyFontSize` SemiBold，单行、不省略）在左列，剩余分格在右侧 `228 DIP` 列，两者中线一致，数字不再落到名称下方。次行是辅助带：`M 月 d 日 HH:mm 截止` 与标签芯片在左列共用一条中线，芯片在截止右侧 `SpacingUnit` 处起排、先折行再省略；`编辑`、`删除` 在右列右对齐，与辅助带同一中线。两行之间隔 `SpacingUnit`（8）。动作不与名称争同一行，30 字名称在列表出现纵向滚动条时仍单行完整显示；动作按固有尺寸呈现，不随跨行内容纵向拉伸，文字垂直居中、两者基线一致。
- **双幽灵动作用（#247/#364）**：倒计时行与便签行共用 `InlineActionButton` 的 `编辑` / `删除`：最小 `53 x 33`、`TypeCaptionFontSize`、左间距 4；两者常态透明且零外框，`编辑` 为 `InlineActionEditBrush` 铅笔加文字，`删除` 为 `InlineActionDangerBrush` 垃圾桶加文字与「删除倒计时（Delete）」/「删除便签（Delete）」提示，hover/focus 才浮现各自胶囊。可见文字、可访问名称、Tab 顺序、Enter / 空格、Delete 确认与按记录恢复焦点不变。`CountdownRowDeadlineAndSecondaryDeleteBehavior`（`GeometryPreflight` 的 `CountdownRowActionGeometry`）在普通、主项、已到期、30 字名称、五枚标签、999 天与百万天、出现滚动条的排布下钉住上述两条：不裁切、不重叠、不挤压命中区，倒计时行动作与便签行逐项相同。
- **倒计时排序、整卡拖拽与条件复位（#411–#415）**：倒计时排序包含持久化的「按截止时间」（默认）与「自定义顺序」两种模式，仅作用于未到期倒计时；已到期倒计时固定保留在未到期之后按截止时刻排列且不进入悬浮窗，便签排序与提醒中心同计划时刻平局顺序不受影响。处于自定义顺序时，新建倒计时或将已到期项改回未来时刻重新激活追加至未到期末尾，编辑未到期倒计时保持原位。
  - **整卡无常驻手柄拖拽**：管理窗口未到期倒计时卡片表面不增加常驻六点拖拽图标以维持暮蓝金霞横向节奏；整卡任意非按钮区域（含标题、月日印记、剩余时间、标签芯片、留白及顶部主角卡本身，仅排除点击「编辑」/「删除」按钮）按下并纵向拖动超过系统阈值（`SystemParameters.MinimumVerticalDragDistance`）即可起拖，显示半透明浮起预览与目标插入指示线；拖近 `CountdownListRegion` 上下边缘按步进自动平滑滚动，拖过已到期区时插入位夹紧在未到期最后一条之后，已到期卡片不可起拖。按 `Esc`、点击右键、丢失鼠标捕获、窗口失焦或拖回原位松手立即撤下预览且零写盘、不切入自定义顺序；拖拽进行中每秒时钟刷新不打断或重建拖动卡片，被拖项松手前自然到期则中止重排并立即刷新落入底部已到期区；落盘失败报错并原子保留原序与模式。存在筛选条件、提醒来源临时揭示、内联编辑（保护未保存草稿）、弹层打开或未到期少于两条时禁用拖拽。系统对比度下预览边框与插入指示线去除阴影并映射系统 `Highlight`，系统减弱动画开启时预览与落位直达终态。
  - **条件命令栏「恢复时间排序」按钮**：次级轻胶囊按钮 `ResetCountdownOrderButton`（`MainSecondaryButton`，高 `36 DIP`）位于倒计时页命令栏「筛选」左侧并保留 `SpacingUnit`（`8 DIP`）间距；仅在倒计时页激活且持久化排序模式为自定义顺序时显示，按截止时间模式或切往便签页时折叠隐藏（常态零新增视觉元素），在 `720 DIP` 窄窗下不裁切且键盘 Tab 可达；点击或键盘激活立即切回按截止时间排序、将主角卡徽章变回「最近期待」并复用底栏 10 秒撤销槽。
  - 由独立窗口验证事实 `CountdownPointerDragReorder`、`CountdownKeyboardBadgeAndReset` 与 `CountdownCrossWindowSyncAndRestart` 分别验收指针拖拽、键盘调序/主角徽章/复位撤销与双窗实时同步/跨重启/提醒平局不变性。
- **动效入口**：`ApplicationTheme.ClientAreaAnimationEnabled` 读取系统「客户区动画」开关；开启动效时消费 §9 的 token，关闭时所有有效时长为 0，直接到达目标值。

### 视觉铬与窗铬合同（#154）

- **管理窗口原生 DWM 圆角与系统阴影**：管理窗口继续使用不透明的无边框 OS 窗（`WindowStyle=None`），`WindowChrome` 保持 `CornerRadius=0`、`GlassFrameThickness=0`，根元素不开 `AllowsTransparency`、不为此打开整窗透明。首个 HWND 创建后，主窗口通过 `DwmSetWindowAttribute(DWMWA_NCRENDERING_POLICY, DWMNCRP_ENABLED)` 与 `DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND)` 请求 Windows 11 DWM 绘制系统圆角与投影，并在支持时经 `DWMWA_BORDER_COLOR` 请求 1 DIP 暖粉边框色；DWM 不可用、系统低于 Windows 11 或隔离桌面不支持时保持现有窗铬，写入 `MainWindowDwmShadowFallback` / `MainWindowDwmRoundedCornersFallback` 诊断事件且不抛异常。装饰 raster（`MainReferenceDecorationLayer`）只承载内容、仍 `IsHitTestVisible=False`，不模拟窗体外壳圆角。兼容字段 `MainWindowSquareChromeNoTransparency` 现用于钉住上述无透明窗铬、DWM 请求或安全降级状态。
- **提醒中心与规则编辑器原生 DWM 圆角、投影与 1 DIP 暖边（#324）**：提醒中心（`ReminderCenterWindow`）与提醒规则编辑器（`ReminderRulesEditorWindow`）改为不透明无边框 OS 窗（`AllowsTransparency=false`、`WindowStyle=None`，窗口底分别绑定 `ReminderPageBrush` / `CanvasBrush`），挂载与管理窗口一致的 `WindowChrome`（`CaptionHeight=0`、`ResizeBorderThickness=6`、`CornerRadius=0`、`GlassFrameThickness=0`、`UseAeroCaptionButtons=false`），不再使用分层透明窗口（无 `WS_EX_LAYERED`）。首个 HWND 创建后经共享 `DwmWindowChrome` 请求 `DWMWA_NCRENDERING_POLICY=DWMNCRP_ENABLED`、`DWMWA_WINDOW_CORNER_PREFERENCE=DWMWCP_ROUND`，并在 Windows 11（>= Build 22000）上进一步通过 `DWMWA_BORDER_COLOR`（属性 34，Win32 `COLORREF`，只写）将系统 1 DIP 边框设为当前 `PeachLineColor`（日间 `#FFF6DFD3`，系统对比度下随 `ApplicationTheme.PaletteChanged` 实时更新，窗口关闭注销监听）；系统成功接管 1 DIP 边框时内容根 `Border` 保持直角 `CornerRadius=0`、`BorderThickness=0`、`Padding=1` 以避免叠出双边与位移。系统不支持（较旧 Windows、非合成/隔离桌面、DWM 返回非 0 或抛异常）时窗口照常显示并可操作，回退为直角，由内容根 `Border`（`CornerRadius=0`、`BorderThickness=1`、`Padding=0`、`BorderBrush=PeachLineBrush`）承担 1 DIP 暖边，并写出与管理窗口同类的回退诊断事件（`ReminderCenterWindowDwm*Fallback` / `ReminderRulesEditorWindowDwm*Fallback`）；仅 `DWMWA_BORDER_COLOR` 失败时保留系统圆角/投影并切回内容 1 DIP 暖边。提醒中心不抢焦点/不持续置顶/头部拖动/首次贴齐悬浮窗所在屏右上并保留手动位置，规则编辑器居中/夹取/`SizeToContent.Height`/高度上限与 `ResizeGrip` 可达性均不变；设置恢复与激活失败窗的海岸线边框和系统配色切换见上文 #406。由独立窗口验证项目分别产出支持环境与不支持环境两条验证事实：`SecondaryWindowsUseDwmRoundedChromeAndBorderColor` 与 `SecondaryWindowsFallbackSquareChromeWhenDwmUnsupported`。
- **页签在装饰带之上（#135 工作台骨架裁决）**：倒计时方向稿中「装饰带在页签之上」的构图不作为实现目标；实现保持 §5 工作台骨架——命令栏（倒计时/便签页签、筛选、标签、数量）位于内容投影层（`MainContentProjection`，ZIndex 2），装饰 raster 层（`MainReferenceDecorationLayer`，ZIndex 1）在其下且不可命中。运行态由 `TabsRenderAboveDecorationBand` 探针钉住。
- **矢量窗铬**：管理窗口最小化/关闭按钮与悬浮窗头部命令使用同一套矢量路径语言（12x12 坐标系、2px 圆头描边、描边绑定按钮前景——关闭为 `DangerBrush`）：最小化 `M 2,10 L 12,10`，关闭 `M 2,2 L 12,12 M 12,2 L 2,12`；不再是 `−`/`×` 文本字形。运行态由 `MainWindowChromeButtonsUseVectorPaths` 探针钉住。
- **矢量命令图标**：命令栏设置齿轮（`PreferencesButton`）与折叠新增行展开入口（`CountdownEditorExpandButton`）同样使用矢量路径，填充或描边绑定按钮前景。齿轮与悬浮窗「设置」同为 6 齿，18x18 坐标系实心齿轮加同心孔——纯图标按钮需要比悬浮窗 1.1px 描边更重的分量，也与相邻的实心筛选漏斗一致；展开入口沿用便签日期分组箭头的 V 形（`M 3,5.5 L 8,10.5 L 13,5.5`，2px 圆头描边），收起态朝下、展开态转 180°。两个按钮内边距归零：共享按钮左右 13 的内边距会把 41/36 宽按钮的内容区挤到 9/4 DIP，比图标还窄，图标会被布局裁切。不再用 `⚙`/`⌄`/`⌃` 文本字形——v52–v57 参考帧里它们正是这样被裁得只剩一截或一个点。运行态由 `MainCommandIconsUseVectorPaths` 探针钉住（比较按钮留给内容的布局槽与图标尺寸）。
- **图标几何唯一真源与文本字形矢量化（#307）**：时钟、便签、铃铛、铅笔、垃圾桶、收尾卡四芒星等图标几何集中在 `App.xaml` 的共享冻结 `StreamGeometry` 资源（`po:Freeze="True"`）。XAML 以 `{StaticResource}`、C# 经 `IconGeometries.Resolve` 复用同一冻结实例，不保留手写内联 `Data="M ..."` 或 `Geometry.Parse(...)` 副本。管理窗 18×18 实心齿轮（`IconMainGearGeometry`）与悬浮窗 15×15 描边齿轮加同心孔（`IconFloatingGearOutlineGeometry`）保留独立共享几何。以下四处使用共享矢量 `Path`（`IsHitTestVisible="False"`、描边绑定按钮 `Foreground` 以跟随日间/悬停/禁用/系统高对比度，命中区、可访问名、Tab 顺序与提示不变）：
  1. **日历翻月**（`App.xaml` `CalendarItem` 的 `PART_PreviousButton` / `PART_NextButton`）：复用 `IconChevronDownGeometry`（`16 × 16`、`StrokeThickness=2`、圆头圆角，`RotateTransform` 分别旋转 `+90°` 向左 / `-90°` 向右），取代 `‹`/`›` 文本字形，保持 `36 × 36` 命中区、`上一个月`/`下一个月` 可访问名与提示。
  2. **悬浮窗搜索清除**（`FloatingWindow.xaml` `FloatingNoteSearchHintClear`）：复用 `IconCloseGeometry`（`11 × 11` Uniform、`StrokeThickness=1.8`、圆头），取代 `✕` 文本字形，保持 `36 × 36` 命中区、`清除搜索` 可访问名及词钮之后的 Tab 顺序。
  3. **主窗口添加按钮加号**（`MainWindow.xaml` / `MainWindow.xaml.cs` `SaveCountdownButton` 与 `SaveNoteButton`）：通过 `MainPrimaryButton` 触发器挂载 `MainAddButtonContentTemplate` 复用 `IconPlusGeometry`（`11 × 11` Uniform、`StrokeThickness=1.8`、圆头、右距 `6 DIP`），取代 `＋` 文本字形；按钮 `Content` 保持纯字符串（新增态 `添加倒计时`/`添加`，编辑态切回 `保存修改`/`保存` 并自动隐藏加号），保持 `133 × 41` / `98 × 41` 命中区、`保存倒计时`/`保存便签` 可访问名、快捷键提示与 Tab 顺序。
  4. **悬浮窗便签溢出按钮**（`FloatingWindow.Notes.cs` `BuildNoteOverflowMenu`）：使用共享三圆点 `IconOverflowDotsGeometry`（`16 × 16`、`M 3.5,8 L 3.52,8 M 8,8 L 8.02,8 M 12.5,8 L 12.52,8`、`StrokeThickness=2`、圆头圆角），取代 `…` 文本字形，保持 `36 × 36` 命中区、`更多操作：编辑或删除便签 {正文}` 可访问名、Tab 顺序与 #319 懒创建原生 `ContextMenu` 行为。
  由独立窗口验证项目产出 `SharedIconGeometriesFrozenAndDeduplicated` 与 `VectorizedTextGlyphIconsPreserveAccessibilityAndGeometry` 两项验证事实。
- **悬浮外壳深度**：悬浮窗外壳不用字面色大面积投影（原 `TaskCard` 上的 `DropShadowEffect #6F4A3C/Blur24/ShadowDepth4/Opacity0.16` 已移除）；深度继续由 1px 暖边、背景角色、留白与 raster 表达（§5 结构基因 4）。现役主行动按钮无投影，不引入「主按钮级极轻投影」的第二种深度语言；未来若引入，投影颜色必须走 token 且达到主按钮焦点色那一级的极轻存在感。运行态由 `FloatingShellLargeShadowRemoved` 探针钉住。

## 5. 布局原则

- 先状态、后日期、再便签；未完成与已完成是两个平行章节，不使用一个全局布尔值联动。分段切换控件只改变哪一个章节可见。
- 状态章节之间用 10px 纵向节奏；日期章节之间用 12px；轨道内容左侧保留 22px 稳定槽位（管理窗口等比收缩前为 30px）。
- 主窗口页面自上而下的空间关系分别对齐各自 AI 参考图；标题区、标签栏、装饰带和内容区块的顺序以对应页面目标图为准，不强行把两个页面压成同一套排布。底部状态条仍保持在页面下缘。
- 状态标题带与日期轨道不做外层卡片嵌套，避免“卡片套卡片”；真正需要层级的只有便签卡。
- 内容区块之间使用 `12px` 纵向节奏，区块内字段行之间使用 `10px`。
- 排序、筛选、持久化和刷新恢复保持原契约；倒计时新增默认折叠，见 #221。

### 主窗口海岸工作台（#135、#389）

主窗口业务内容由四段自上而下的工作台结构承载，视觉优先级固定为：当前任务/剩余时间 → 主要动作 → 次要管理 → 装饰：

| 区段 | 载体 | 内容 |
| --- | --- | --- |
| 顶部身份区 | `MainIdentityZone`（Grid） | 标题、北京日期、两页页签、窗口置顶、最小化和关闭 |
| 命令栏 | `MainCommandBarZone`（Grid） | 当前页名和数量、条件显示的「恢复时间排序」（仅倒计时页自定义顺序时位于筛选左侧）、筛选、标签、设置齿轮 |
| 当前工作区 | `MainWorkspaceZone` 内 `CountdownWorkspace` / `NotesWorkspace` | 列表占满剩余高度，快速录入固定在列表下方。偏好在设置 Popup 中 |
| 底部动作区 | `MainStatusBarZone`（Grid） | 北京时间与状态行 |

- 业务内容一律由 Grid、StackPanel、UniformGrid 和 ScrollViewer 承载并按行/列排布；字段行使用「标签 + 输入」的堆叠结构，文本容器不设固定高度，窗口放大、DPI 变化和文字放大时随行高增长，不得裁切主要标题、输入和动作。
- Canvas 只保留两类：装饰层（`MainReferenceDecorationLayer`、`CharacterBackgroundLayer`、`CharacterPanelLayer` 及全部手写体装饰落点）和不参与业务布局测量的锚点帧（`MainLayoutSurface` 设计坐标锚点、`MainContentSurface` 投影锚点、`CountdownWorkspace` / `NotesWorkspace` 工作区锚点）。锚点 Canvas 不再用 `Canvas.Left`/`Canvas.Top` 摆放任何业务控件，其内部一律是单一铺满的 Grid 骨架；两个工作区锚点的 Canvas 类型被 `MinminCountdown.WindowVerification` 工作区切换与空态对比合同引用，不得改型。
- 层次固定（#154 重申）：装饰 raster 层（`MainReferenceDecorationLayer`，ZIndex 1）在最下，业务内容投影层（`MainContentProjection`，ZIndex 2）在其上——命令栏页签、区块与列表都在装饰带之上；倒计时方向稿「装饰带在页签上」的相反次序不作为实现目标。
- 两页共享同一幅静态海岸，标题、日期、页签和列表共用 x=30。页头高 174 DIP，宽度不足 864 或高度不足 740 时改用 96 DIP 紧凑构图。末 24 DIP 渐隐，另留 8 DIP，再进入 44 DIP 命令区。海岸不接受命中、焦点或自动化导航。系统高对比收为 72 DIP 身份区，隐藏装饰。分层加载失败时记录诊断并保留同色不透明底和全部命令。
- 倒计时保持未到期在前、已到期在后的硬分区；未到期分区遵循当前倒计时排序（默认按截止时间由近到远，在管理窗口通过整卡拖拽或键盘调序后切入自定义顺序，可由命令栏条件显示的「恢复时间排序」一键还原）。仅第一条未到期个人目标用横向三色釉和不可命中徽章（按截止时间显示「最近期待」，自定义顺序显示「优先关注」）。普通项月日独立，名称保留全文并按需换行。余量右列宽 228 DIP，单位保持 13 DIP，普通主项数字 30 DIP，长数字按实际宽度适配。两行命令各占 64×34 DIP，间隙 8 DIP。首选窗口折叠录入时列表至少 525 DIP。滚动列表时工具和录入区都保持原位。
- 管理窗口局部使用暮蓝字、淡紫底、珍珠白卡片与靛色主行动。添加倒计时、添加便签和保存按钮分别宽 152、126 和 116 DIP，均高 40 DIP。键盘焦点环外扩 4 DIP，线宽及净距各 2 DIP。按压时底托从 2 降到 1 DIP，图文缩至 0.97。禁用时收起高光和承托。常态和悬停的浅字对整面最亮处均须达到 5.1∶1。以下暖粉历史尺寸和颜色如与本段冲突，管理窗口按本段执行。

暖粉日间的结构基因：

1. 使用 1px 的 whisper 边界，映射为 `PeachLineBrush` / `NoteLineBrush`，让分隔线只承担结构职责。
2. 管理窗口列表卡使用 `RadiusCard`（8 DIP），常规按钮、输入与分段容器使用 `RadiusControl`（9 DIP）。激活胶囊按短边一半取圆角，数字色块按短边约四分之一取圆角。共享标签芯片、悬浮矢量卡、提醒中心卡和弹层按 §13.3 对应角色执行。
3. 使用 `8px` 基准间距与暖中性色层级；状态章节 10px、日期章节 12px、卡间 8px 都从该节奏派生。
4. 采用低存在感的多层暖色深度：静态卡片优先用容器柔边、背景角色和留白，四大业务弹层、下拉、日历与共享菜单才使用统一参数的纯暖瓷弥散阴影；主行动按钮不另加投影。

### 管理窗口稳定刷新（#230）

- 管理窗口不可见时，时间 tick 跳过倒计时分格、时间文字和便签列表渲染；恢复可见立即按当前北京时间刷新。
- 便签分钟 tick 按可见记录 ID、日期标签、提醒摘要与临时来源揭示状态比较签名。内容不变时保留列表；日期或下一次提醒改变时只就地更新文字与对应可访问名，保留便签行控件、具体操作按钮焦点和滚动位置。
- 数据、筛选或临时来源揭示状态变化继续走原重绘入口；倒计时既有签名、到期切换和分格几何合同不变。

## 6. 深度层级

页面画布为 Level 0；内容区块为 Level 1（静态卡片 + 容器柔边）；便签卡与提醒条目卡为 Level 2；四大业务弹层、下拉、日历与共享菜单为 Level 3，使用纯暖瓷表面、透明安全槽和统一弥散阴影，系统对比度下收敛为硬边。文本框、下拉框、日期框的键盘焦点使用 `MainActionFocusBrush` 暖珊瑚边界，其余常规非输入控件继续使用 `ActiveBrush`，主操作按钮、浮窗选中胶囊与已勾选置顶也沿用 `MainActionFocusBrush`。所有焦点环按外侧可见邻色 ≥3:1 验收，不叠第二套描边；输入有效焦点、错误无焦点与错误有焦点按 2/1/2 DIP 规则切换，控件及兄弟元素几何不变。按压使用既有 `ActiveBrush`，输入悬停边使用 `InputSlotHoverBorderBrush`。

## 7. Do's / Don'ts

### Do

- 固定写“未完成 / 已完成”，用分段控件表达当前视图、用箭头表达收放状态。
- 每个日期独立收放，并在刷新后保持其状态。
- 用数字色块分格和数量徽章帮助扫描，而不是装饰。
- 让手写体文案只出现在固定装饰层，永不可点击、永不遮挡控件。
- 只在单一日间暮蓝金霞色板内选色（并完整保留用户已有四色标签创建色板与历史 `Tags[].Color`）；玫红、霞金与 pastel 只做强调、分格与小型芯片，不做大面积背景。

### Don't

- 不把“收起未完成”或“展开 2026-07-31”写进可见标题。
- 不把状态和日期合成一个折叠开关。
- 不恢复默认 WPF 控件外观，不扩大悬浮窗 520 x 390 外壳、不移动三只角色锚点；视觉基线只由收口票（如 #369 / #376）经官方隔离流程统一换版（见 §10、§11）。
- 不引入夜间色板、自动/夜间模式或主题切换入口。
- 不使用大面积阴影、冷蓝荧光或霓虹描边；pastel 粉/蓝/绿/紫只用于小型分格与芯片。

## 8. 响应式行为

多显示器合同（#219）：窗口按物理屏幕矩形定位显示器，再用该显示器 DPI 换算工作区。悬浮窗固定 `520 x 390 DIP`，保留所在屏手动位置，越界与复位只夹取当前屏；提醒中心首次在悬浮窗所在屏右上留 `18 DIP` 边距，此后保留手动位置。规则编辑器初始高度随内容取高且不超过 `min(790, 工作区高度 - 36)` DIP（规则列表超上限后在列表内滚动，表单紧随其后；#322），在所有者窗口居中并夹取，支持工作区高度 `688 / 826 / 1032 DIP` 的底部按钮与缩放手柄可达性；确认框遵守相同所有者屏和 `18 DIP` 安全边距。应用产物清单声明 `PerMonitorV2`；主窗、悬浮窗、提醒中心、规则编辑器与确认框对显示器、工作区和实际 WPF DPI 变化重算可见位置，字号继续按 DIP 渲染。运行态测试注入两屏及不同缩放，并观察真实 `WM_DPICHANGED` / `Window.DpiChanged` 与重新布局；注入不代表已在实体双屏完成手动验收。

主窗口去掉整窗 `Viewbox`；`864 x 1000` DIP 是首选尺寸而非最小尺寸（#211；#237 由 `1165 x 1350` 等比收缩，办公室 `1920 x 1080`@100% 工作区内一屏放下、不出现纵向滚动）：窗口显示时取首选尺寸与「所在显示器工作区减去安全边距」两者中较小的值，最小可支持尺寸约为 `720 x 560` DIP。倒计时页先将列表视口适配窗口高度，低于实际编辑卡与列表最小视口所需高度时进入窗口级纵向滚动；便签页保留首选内容高度，宽度不足时两页都以横向滚动兜底。业务控件和字号不缩放、不按宽度重排，装饰层和锚点 Canvas 仍不参与业务布局。每次显示以及显示器工作区发生变化时，窗口被夹回所在显示器的工作区；本次运行内保留用户调整过的位置和尺寸，不跨重启持久化。标题拖动区覆盖整个身份区的空白处，身份区内的置顶、最小化、关闭控件仍可点击。业务控件在现有 Grid 骨架中直接排布，关键文字不低于 `13 DIP`，数字分格不因缩放发虚。分段控件采用三列稳定结构（强调轨、文字、数量徽章）；文字列可压缩，徽章不被挤压。日期轨道保持 1px 线和 22px 槽位（#237 由 30 等比收缩），便签正文换行，操作区不换行。必须检查标题、数量、辅助文字、数字色块和长便签没有裁切或重叠。

## 9. Motion 哲学

高频切换与收放保持短促反馈：按钮 hover 颜色以 120ms ease-out 过渡，按下的 `RenderTransform` 缩放到 `0.97` 以 100ms ease-out 完成。日历、下拉框、标签选择器、提示框、业务弹层与动效原生菜单由 `PopupMotionBehavior` 统一消费进入 140ms、退出 90ms token：进入从透明、触发点一侧 4 DIP 处移入，并按定位后的右上或顶中锚点同步从 0.96 缩放到 1.0；退出朝触发点一侧收回并淡出，打开中的关闭可以从当前值反向。所有动效时长和缓动集中在资源 token，并由 `ApplicationTheme.ClientAreaAnimationEnabled` 控制；系统关闭动画时有效时长为 0，状态立即到达目标值。允许属性为颜色、透明度、`RenderTransform`、受控高度/裁剪，以及独立画布层滑动胶囊的 `Width`，单段上限 200ms。动画从当前实时值续接，快速 hover、按下、分段切换、揭示或弹层反向均可中断，不回跳起点；键盘焦点反馈不增加额外动画。

展开箭头反馈（#253）：倒计时新增/编辑选项与便签日期分组只在指针操作时消费既有 `MotionPressDuration`（100ms）与 `MotionEaseOut`，只旋转原箭头的 `RenderTransform`；箭头旋转与面板显隐分属两个控制器：箭头遵循本段即时规则，面板则由 `HeightRevealMotion` 执行下述可中断高度/不透明度揭示。快速反向先读当前呈现角度，再用 `SnapshotAndReplace` 续接；初始构造、刷新、程序移交、键盘 Space/Enter 与系统关闭客户区动画均直接写入终态并移除旧时钟。`DisclosureMotion` 统一处理这两个入口的局部路由输入与角度变化，不读取最近输入设备；`DisclosureArrowMotionBehavior` 必须观察实际 Rendering 中间帧、反向首帧、键盘与减弱动画等价，不能仅查看源代码或动画时钟。活动旋转只在其生命周期内订阅既有配色/系统偏好通知，旋转中关闭客户区动画会立刻撤销时钟并落到基础终值；启用动画时的普通配色刷新不重启动画。自然完成、即时调用、快速反向与窗口卸载统一解绑。键盘先操作的 Space/Enter、稳定分钟刷新和运行中关闭动画均有真实窗口回归；断开偏好通知的负例必须单独报红。箭头新增的键盘即时规则独立于下文 #242 对原生弹层的既有边界。

弹层方向随触发点（#244）：弹层或提示打开并完成定位后，`PopupMotionBehavior` 比较弹层表面与放置目标（没有显式目标时用模板父级）的纵向中心，判定弹层在触发点哪一侧；两者分属不同窗口，只比较屏幕坐标，无法判定时按「下方」处理。方向只在定位完成后判定。在下方时从 −4 DIP 移入到 0；在上方（含 WPF 因下方放不下而翻转）时从 +4 DIP 移入到 0。退出与进入镜像，朝触发点一侧收回并淡出，关闭后的静止位停在同一侧。时长、缓动和 token 不变，退出期间保留打开、从当前值反向续接的语义不变。

ToolTip 连开（#244）：上一个 ToolTip 关闭（退出结束）后，不到上一个 ToolTip 所有者的 `BetweenShowDelay` 就打开的 ToolTip，或者另一个 ToolTip 仍在退出时打开的 ToolTip，即时出现：首帧即完全不透明、位移为 0，上一个的退出立即结束，任何一帧都不会同时看到两个。与 WPF 自己的快速显示一样，计时看关闭方所有者，不看新 ToolTip 的所有者。第一个 ToolTip 保持原有显示延迟和 140ms 进入。应用级只记录三件事：最近一次 ToolTip 关闭的时刻、关闭方所有者的 `BetweenShowDelay`，以及正在退出的那个 ToolTip；这些状态与连开判定放在一个专用类型里，各弹层的动效控制器只调用它。ToolTip 的进入与退出只由 `PopupMotionBehavior` 负责：应用资源把 `SystemParameters.ToolTipPopupAnimationKey` 设为 `None`，不再叠加 WPF 自带的 ToolTip 弹层淡入，因此连开能即时出现，系统关闭客户区动画时 ToolTip 也直达终态。

键盘触发即时（#242）：应用自己处理的键盘路径显式请求即时，不播过渡。Ctrl+1 / Ctrl+2 切换工作区时，页签滑动胶囊在按键后的首帧就已对齐新页签的位置与宽度；倒计时页 Ctrl+F 打开筛选、Ctrl+T 打开标签管理时，弹层首帧即完全不透明、位移为 0；弹层焦点生命周期处理的 Esc 立即关闭弹层，不保留退出阶段，焦点回到触发器。入口是 `SegmentIndicator.MoveTo(target, immediate: true)` 与 `PopupMotionBehavior.Open / Close(popup, immediate: true)`：即时请求结束进行中的过渡并直接写入终态，即时关闭在调用返回时弹层已关闭。鼠标点击页签与弹层触发器仍播上述过渡；系统关闭客户区动画时两条路径都直达终态。原生日期 / 下拉控件的 F4、Alt+Down 与其自带 Esc，Tab 聚焦按钮后用空格 / 回车激活，以及多选方向键不在此列；不按输入设备嗅探。

可中断高度揭示（#361）：`HeightRevealMotion.SetExpanded` 统一服务管理窗口倒计时更多选项、便签批量横幅与状态/日期分组、悬浮搜索及快速新增。展开为 180ms 高度 0→目标测量高度且不透明度 0→1，收起为 130ms 缓出并在完成后才折叠；中途反向从当前实时高度和不透明度续接，不回跳起点，也不留下裁剪截断。键盘、程序初始化及关闭客户区动画时直达终态。

双工作区与对勾（#361）：指针点击管理窗口或悬浮窗页签时，新进入工作区执行 110ms 不透明度 0.35→1 与 4 DIP 同向微滑；Ctrl+1/2、初始化与关闭动画时首帧终态。共享复选框、悬浮完成、窗口置顶与管理便签完成的对勾路径只在指针勾选为真时执行 100ms 中心缩放 0.65→1；取消勾选、数据绑定、键盘空格和关闭动画均即时。

两窗指针勾选完成后，提交会同步重建列表。离场位图不重复绘制勾选框，由离场层在原位置用同一模板接续对勾反馈，随快照一起淡出、清理；这枚临时勾选框不参与命中、焦点或自动化。`WorkspaceAndDedicatedCheckboxMotionWired` 必须在真实提交后看见原位 `0.65 < 缩放值 < 1` 的中间帧，不能只量已离开可视树的旧控件。即时路径首帧即为终态，不留活动缩放时钟。

便签完成离场为淡出加补位（#233/#243），`NoteCompletionExit` 是完成过渡的唯一负责者，管理窗口便签列表与悬浮窗便签工作区共用。领域事务提交前，它截取完成卡片本身的只读快照（位图像素为卡片尺寸乘 DPI）与原位，并按稳定身份记录列表可见条目（不含折叠分组与隐藏分段）相对视口的纵向位置：便签用便签 ID，日期分组用便签日期键，未设置日期用固定键。列表在提交中同步重建后，先完成布局，再在首帧渲染前让前后都存在、且旧位置或新位置与视口相交的条目带上「旧位置减新位置」的纵向 `RenderTransform` 位移；从视口下方补位进入的条目同样从旧位置移入。快照 1→0 淡出与位移归零是同一 Storyboard 的子时间线，共用 `MotionNoteCompletionExitDuration` 和同一缓动，同时开始、同时结束。没有旧位置的新条目、旧新位置都在视口外的条目和零位移条目不动，横向差值忽略；日期分组整体补位时组内卡片随分组移动，不叠加位移。补位期间命中区域随位移移动。快照不参与布局、命中或焦点；完成事务、写盘时机、唯一最近操作槽和 10 秒撤销时限不变。撤销、切换工作区、隐藏、最小化、整表重建（签名变化）、卸载或系统关闭客户区动画都立即撤下快照并清零位移；tick 就地更新不算打断。系统关闭客户区动画时不截取快照、不产生位移。批量完成（#235）不加离场动画。

现行动效分为九类（hover、press、popup、indicator、reveal、workspace、check tick、完成离场、成功淡出），共 11 个时长 token：

| 资源 token | 开启动效时长 | 缓动 | 使用落点 |
| --- | ---: | --- | --- |
| `MotionHoverDuration` | 120ms | `MotionEaseOut`（quartic） | 按钮与分段 hover；共享滚动条展开/收起 |
| `MotionPressDuration` | 100ms | `MotionEaseOut`（quartic） | 按下缩放与箭头旋转 |
| `MotionPopupEnterDuration` | 140ms | `MotionEaseOut`（quartic） | Popup / ToolTip / MotionContextMenu 透明度、位移与锚定缩放 |
| `MotionPopupExitDuration` | 90ms | `MotionEaseOut`（quartic） | 弹层与菜单退出 |
| `MotionIndicatorDuration` | 160ms | `MotionEaseOut`（quartic） | 页签/分段滑动胶囊位置与宽度 |
| `MotionRevealExpandDuration` | 180ms | `MotionEaseOut`（quartic） | 可中断高度+不透明度展开 |
| `MotionRevealCollapseDuration` | 130ms | `MotionEaseOut`（quartic） | 可中断收起，完成后才折叠 |
| `MotionWorkspaceEnterDuration` | 110ms | `MotionEaseOut`（quartic） | 指针切页淡入与 4 DIP 微滑 |
| `MotionCheckTickDuration` | 100ms | `MotionEaseOut`（quartic） | 指针勾选对勾中心缩放点亮 |
| `MotionNoteCompletionExitDuration` | 160ms | `MotionEaseOut`（quartic） | 完成便签卡片离场 |
| `MotionStatusSuccessFadeDuration` | 200ms | `MotionEaseOut`（quartic） | 管理窗成功消息停留 3 秒后的淡出 |

#239：秒位直接切换，不消费动效 token；删除秒位 token 后，最短现役 token 仍为 `MotionPopupExitDuration` 的 90ms，ValidationHarness 的卡顿阈值保持不变。

`MotionCubicEaseOut` 同时作为可复用的 cubic ease-out 资源；新增落点只能引用上述 token，不得在控件模板中写字面时长或第二套缓动。

管理窗口工作区页签与便签“未完成 / 已完成”分段各由一枚底层滑动胶囊承载选中态。胶囊直接对齐当前激活分段按钮模板 `Surface` 相对宿主的完整布局矩形（含左、上偏移与实际宽、高），不再取平直底边，也不在按钮或焦点环外另占纵向空间。它位于不参与兄弟排版的独立画布层，只作为不可命中、退出自动化树的视觉背景；按钮的按压 `RenderTransform` 不进入胶囊布局几何。

指针切换时，胶囊以 `TranslateTransform` 过渡水平与垂直位置，并对自身 `Width` 做同周期、同 `MotionEaseOut` 的数值插值，消费 `MotionIndicatorDuration`（160ms）；不使用 `ScaleTransform`，所以两端始终保持短边一半的半圆角。中断反转读取当前呈现位置与实际渲染宽度，以 `SnapshotAndReplace` 无缝续接，快速连续切换以最后一次选中状态为准。初始显示、隐藏工作区首次展开、Ctrl+1 / Ctrl+2 以及系统关闭客户区动画时清除动画时钟并即时写入目标位置与宽度。激活段或兄弟段因数量徽章位数变化而重排时，胶囊即时同步最新位置与宽度，徽章不得越出胶囊右缘。

## 10. 悬浮窗双工作区附录

### 工作日读数与系统对比度（#382）

时间、筛选、日历和收入沿用领域规则。投影首行是“距离下班”时，以下约定替换 §4 与本节旧版的相应锚点、徽章、数字分格、次项导轨和滚动安全区。其他界面保留原样。

- 固定 520 × 390 DIP。稿 01 的夏季验收点是北京时间 7 月 17 日有效工作日，09:00–18:00，无筛选，16:31:24 显示「距离下班 · 18:00」、01 时 28 分 36 秒、下一目标和底栏。遮罩来自本次运行的金额操作。标题、页签、命令和信息均为 WPF 元素。
- 海湾、车身、三只玩偶和前景花瓣分层。玉桂狗在云座中央，美乐蒂在左下花丛，酷洛米在右下站房。宽度依次 116、113、102 DIP。实际像素避开文字、滚动和命令。图层不命中、不朗读，按显示宽度和 DPI 缓存。缺任一层时以不透明珍珠白承托全部内容，保留诊断，美术验收失败。来源见[素材说明](assets/floating-plush/SOURCES.md)。
- 暮蓝 `313456`、站台靛 `484371`、玫红 `AD304B`、霞金 `FFE2A4`、薄雾紫 `EEEAF9`、珍珠白 `FFFEFD`、危险深红 `992E3D` 作为独立色值，经语义与组件资源进入本页。中文与数字延续本地字体链。首行使用居中 380 DIP 区域，原生表格数字从 62 DIP 起，秒位玫红，其余暮蓝。每秒就地切换。保留精度，次项右对齐 194 DIP，极长天数单行适配。多条记录或恢复状态需要空间时先撤去海湾和两侧玩偶，工作日滚动条不超过 x=485，三态与次项保持至少 8 DIP 净距。
- 工作日页签使用 `TypeBodyFontSize`（16 DIP），选中 SemiBold，`585383 → 403969` 靛蓝面。Shift+Tab 回到选中页签时，单层 2 DIP 深靛焦点环和选中面之间保留 1 DIP 轨道底，焦点与实际外邻至少 3:1。指针指示 160 ms、内容 110 ms，支持中断。键盘和减弱动画首帧立即到位。稿 34 折叠装饰与占位，系统 Window / WindowText 承载读数、列表与命令，Highlight / HighlightText 标记选中项，Highlight 焦点环与选中面之间保留 Window 色间隙。更换系统配色和关闭对比度时保留焦点与位置。
- 初次延迟装图和 DPI 变化时一并更新解码、可见层与承托。仅海湾损坏也要撤下整套风景，下一次按新 DPI 成功装图后恢复。美术验收在整窗合成中逐层核对玩偶和花瓣，并检查前景避开命令。多条时只保留云座的规则不变。
- #410 已于 2026-12-16 经 144 DPI 隔离桌面官方 `BaselineGenerate` 统一换版（首版 `v102` 见提交 `24299e4b`，双轴代码审查修复以零像素差顺延至 `v103` 见提交 `ca9420aa`，2026-12-17 随 CI `GeometryPreflight` 兼容修复与 `/retro` 全量无头 `GetLabeledBy()` label peer 显式构建以零像素差顺延至 `v104` / 现役 `2026-12-17-v105`），将悬浮窗工作日海岸、下班收尾、便签长列与展开搜索及管理窗口全部 14 帧整体切换至暮蓝金霞现役基线，并保留此前 v101 历史目录于 Git 提交历史（`0351b9e`）供追溯比对。本票的独立 16:31:24 实拍不替代基线。

### 悬浮窗布局、普通倒计时与收尾（暮蓝金霞，#383–#387 / #407）

本节约束现役 `520 × 390 DIP` 暮蓝金霞悬浮窗。全应用已全面迁移至分层海湾背景、沿海电车、三只独立玩偶（玉桂狗顶中云座、美乐蒂左下花丛、酷洛米右下站房，宽 `116 / 113 / 102 DIP`）与前景花瓣，旧暖粉外框与烘焙白槽已彻底退役。便签工作区纸面居中固定（`272 DIP` 珍珠白纸面，居中于 `x=124..396`）并保留左右 `36 × 36 DIP` 操作列与 `10 DIP` 命中滚动条（`x<=396`），快速新增卡片（`319 DIP`）水平严格居中于 `x=260`（`x=100.5..419.5`）。所有玩偶层和装饰层必须 `IsHitTestVisible=False` 且不进入读屏树；拖拽、工作区切换、托盘、管理窗口、退出、滚动、完成勾选、日期、提醒、标签和添加动作保持原命令与顺序。

标题栏中间命令固定为房子（打开管理窗口）；右侧保留最小化与关闭。

首次显示必须让倒计时导航处于选中态并与实际工作区一致；之后每次切换始终恰有一个工作区选中。分段切换器外包不可命中的珍珠白胶囊槽（`FloatingHeaderSegmentTrack`，`PearlBrush` 底 + 1 DIP `MainCoastEdgeBrush` 边），选中页签为站台靛釉面（`585383 → 403969`）；左侧拖拽手柄标题（`FloatingTitle`）统一显示当前北京时间月日（`DateDisplay.MonthDay`，`M 月 d 日`，`TypeBodyFontSize` 16 DIP SemiBold 表格数字），不复读「倒计时」或「便签」页签名；工作区、日期标题、输入区和正文通过同一切换入口同步，不保留第二套初始化状态。

默认贴齐工作区右下并留 `12 DIP` 边距；用户拖动后保留手动位置，重锚定时只夹入工作区。搜索击键、筛选和内容 `Refresh` 不得改 `Left`/`Top`。只在 `SizeChanged`、`Loaded`、窗口变为可见、以及拖拽结束后重锚定。#156 起另有两个非拖动复位入口：托盘菜单「复位窗口位置」与悬浮窗内 `Ctrl+R`，共用「隐藏先恢复、正常态、夹回工作区」实现；复位不是托盘切换，不受其守卫约束。

### 普通倒计时与下班收尾

- #226/#395：由标签、无标签或倒计时状态筛选导致空列表时，显示「没有匹配的倒计时。」及海岸珍珠白「清除筛选」按钮；筛选有结果时在底栏右侧显示「{摘要} · 清除筛选」。点击只清除倒计时约束，保留便签专属搜索、状态、日期条件和标签匹配模式。没有倒计时筛选时不显示此动作。
- 列表第一项始终是唯一主项，采用原生表格数字大读数（时分秒 `62 DIP` 起、含天四单位 `46 DIP` 起，秒位珐琅玫红 `#AD304B`，其余暮蓝墨 `#313456`，单位分离、秒直接更新）。悬浮窗倒计时页直接消费共享工作区的当前倒计时排序并保持只读扫读，不增加悬浮窗内卡片拖拽重排手势，整窗拖动与工作区夹取契约保持不变；在管理窗口执行指针拖拽、键盘调序、自定义序删除/撤销或「恢复时间排序」/撤销时，悬浮窗实时同步刷新。「距离下班」在有效工作日且无任何筛选约束时排在首行并与电车工时行程绑定（用户自定义顺序紧随其后）；筛选激活、休假日/法定节假日或日历未就绪时系统卡退出，由当前倒计时排序的第一条可见未到期个人倒计时担任唯一主项（列车静置为风景，不表达工作进度）。主项标题与截止行显示 `M 月 d 日 HH:mm`（数字与「月」「日」留空格、表格数字），不追加「北京时间」；主项与次项余量均不可截断。
- #382/#386：普通目标不显示工作日徽章，四档显示精度（天 / 时分 / 分秒 / 秒）在不足一天且精度为天时显示「少于 1 天」，长名称省略并提供完整 `ToolTip`，多条时自动切入紧凑主项与可滚次项并保留海岸与固定底栏。
- #384/#407：真实工作日跨过下班时刻且倒计时页可见时，主项原位切换为暮蓝金霞「下班啦」收尾态（`18:00 · 小屋站到了` / `下班啦` 41 DIP / 居中金额与眼睛遮罩），并仅此一次播放 180 ms 车灯与站房暖光升亮回稳（重新打开、切页、恢复、清除筛选、休假日或减弱动画均不重播）。收尾卡持续至北京时间次日零点，不计用户数量、不产生提醒；后续用户倒计时按当前倒计时排序（含自定义顺序实时同步）作次项，底栏改为静态鼓励文案「辛苦啦，今晚好好休息。」（退出自动化树），不再重复显示金额。月薪为零时收尾卡折叠金额行与遮罩按钮，不伪造金额、不重复鼓励。旧暖粉 `WorkdayCompletionGlow*` 与「辛苦啦 ♡」暖金微光已于 #407 彻底退役。
- 后续次项采用珍珠白半透明矢量衬底（`FloatingVectorCardBrush`，12 DIP 圆角 + 1 DIP 冷紫/海岸细边），左缘装饰图标不参与命中，标题单行省略，194 DIP 右对齐剩余时间列不变。
- 底部区域：月薪大于 0 且日历可用时显示今日已赚金额（收尾期间移入收尾区，底栏显示鼓励语）；月薪等于 0 时显示鼓励文案；日历未就绪时统一显示「节假日安排未就绪：距离下班和今日已赚暂不可用，联网后自动恢复」；日历加载中显示「节假日日历正在加载」。
- #229/#317/#384：点击或用键盘 Enter/空格/自动化 Invoke 切换「今日已赚」明文与「今日已赚 ¥••••」遮罩，按下后移出取消；键盘聚焦显示单层 `2 DIP` 焦点环、鼠标操作不残留。遮罩仅在当前浮窗实例有效、不写设置，切页/到站/恢复日历均保持稳定宽度且零明文泄密（可见文本、Name、HelpText、ToolTip 与 UIA 子树均不含明文金额）。
- #229：悬浮窗所有信息文本显式消费 `*FontSize` 资源令牌；紧凑信息不少于 `13 DIP`（有界倒计时数字下限 `12 DIP`）。`520 × 390` 倒计时表面不增加提醒规则控件，「距离下班」无编辑或提醒动作。
- 全表面统一消费 §2 暮蓝金霞三层语义令牌，系统对比度开启时整套海岸与玩偶层同占位一起折叠，恢复后原样复现。

### 便签：pastel 分格索引

- #226：无筛选空态为“还没有待办便签。”，顶栏左侧显示北京时间月日锚点而不复读页签名，不暗示只展示今日记录。浮窗与管理窗共享领域排序：未完成先于已完成，每个状态内日期从新到旧、同日按添加顺序从新到旧、无日期最后；浮窗只展示其中未完成的便签，不为历史日期引入逾期语义。
- 每条便签是固定宽度 `319px` 的规则线纸面（#335 方案 B：`319 = 2px 左右边框 + 36px 复选框槽位 + 245px 正文列 + 36px「…」列`，正文列右侧留 `8px` 间距，可用文字宽 `237 DIP`，较原右侧 `48px` 印记列方案拓宽 `48 DIP`）。卡片必须完整收在滚动内容视口内；卡片、日期条和滚动热区最右都不得超过 `x=396`。
- 正文列上缘放置 `18px` 高、宽 `237 DIP`（右留 `8px`）的单行圆角日期条（`RadiusChip` 5 DIP、与下方正文静止间距 `4 DIP`、左右内边距 `7px` + `1px` 边框形成 `8px` 左文字缩进），按条目 pastel 轮换：粉（`StampPinkBrush` 底、`StampPinkTextBrush` 文字）→ 蓝（`StampBlueBrush` / `StampBlueTextBrush`）→ 绿（`StampGreenBrush` / `StampGreenTextBrush`），按列表顺序循环；日间边框同色融于 pastel 圆角条，系统对比度主题开启时映射到 `ControlBorderBrush`（`WindowText`）。日期条以 `TypeCaptionFontSize`（13 DIP）、Regular、表格数字、左对齐单行省略显示 `M 月 d 日 · 周X`（如 `7 月 15 日 · 周一`），无日期历史便签完整显示 `无日期`。长卡顶部滚出视口时，单行日期条按卡片布局位置（不含完成补位的过渡位移，#243）在卡片可见条带内粘性置顶并夹紧在卡片底内边距之前，始终不覆盖搜索槽、底部命令区、复选框、`…` 菜单或相邻卡片；未滚出顶部的卡片位移归零并保持 `4 DIP` 静止间距；日期条继续不可点击、不可聚焦（#149/#335）。
- 粘性防漏与渐隐分开处理：`FloatingNoteDateStampGuard` 用卡面与底色合成的不透明同卡色，系统对比度下随窗口底色更新。护板铺满正文列及右留白，顶沿固定在卡片内容顶边，底沿跟随日期条，盖过条底 2 DIP 并另留 1 DIP 光栅化余量。条顶与圆角外侧不得漏出残字；护板不可命中、不可聚焦，不盖住两侧的完成勾选与「…」。渐隐从日期条下沿开始，日期条始终完全不透明。
- 便签列表滚动内容以 `12 DIP` 尾随内边距收尾（#149）：滚到底时末卡与底部状态行、命令区之间保留稳定空隙，不视觉顶住。
- 便签卡使用 `FloatingVectorCardBrush` 半透明暖白矢量衬底、12 DIP 圆角与 1 DIP 容器柔边，不再依赖外壳烘焙白槽；pastel 只保留在日期条和小芯片。正文/提醒下方的标签使用与管理窗口一致的 `SharedTagChip`：`# ` 前缀、水平 8 / 垂直 2 DIP 内边距、1 DIP 暖边和深暖墨字，空标签集合不加入布局、零占高。
- 日期印记只帮助扫读，不是侧栏、筛选器或新导航；它不可点击、不可聚焦，也不能覆盖复选框、正文、提醒或 `…` 菜单。
- 每条便签右侧的 `36 × 36 DIP`「…」按钮首次打开时才创建原生 `MotionContextMenu`，跨卡复用「编辑」和「删除」两项。铅笔与垃圾桶随菜单文字换色：「删除」常态为 `DangerBrush` 图文，日间悬停或键盘高亮为 `DangerBrush` 实底配 `MainActionTextBrush` 浅白图文；系统对比度下两项都用系统高亮底和高亮文字（§13.3）。自动化角色为原生 `Menu` 与 `MenuItem`，名称随目标便签更新，包含动作与对象（「更多操作：编辑或删除便签 {正文}」/「编辑便签 {正文}」/「删除便签 {正文}」）。
- 方向键上下移动，Enter 或空格激活。「编辑」复用管理窗口编辑流程；「删除」仍须确认，取消为安全默认，成功后可在 10 秒内撤销。菜单打开时 `Delete` 不穿透；Esc 立即关闭并返焦触发按钮，点击外部关闭。指针打开消费 `PopupMotionBehavior` 进入（140ms）与退出（90ms）动效，关闭原生 `MenuPopupAnimationKey` 避免叠加。键盘打开（Enter / 空格 / Down）、Esc 关闭及系统关闭客户区动画时直接到位；切换工作区或重建列表时自动关闭并清空 `PlacementTarget`。由 `FloatingNoteOverflowMenuNativeAndLazy` 与 `FloatingNoteOverflowMenuInteractionsAndMotion` 验收。
- 正文和提醒允许自然换行；列表与便签正文继续只使用既有 `FloatingBodyScroller`，不新增内部滚动容器。快速新增输入框允许内部滚动；快速新增展开态字段区的滚动容器（`FloatingNotesCommandScroller`）同为该条例外。
- 悬浮便签正文和提醒摘要均消费 `TypeCaptionFontSize`（当前 `13 DIP`）；正文行高为 `18 DIP`、提醒摘要行高为 `17 DIP`，均使用显式 `BlockLineHeight`，不得继承主窗口的正文排版尺寸。
- 快速新增区使用 §4 的 319 DIP 固定闭环暖白外壳、6 DIP 圆角与 18 × 3 DIP 固定珊瑚短标；字段区与固定底部分隔，零规则摘要折叠，展开/收起使用共享高度揭示。
- 搜索按钮位于底部命令区，可访问名称“搜索便签”，仅便签工作区可见；可见内容是闭合圆环加右下手柄的放大镜，不得渲染成残缺 C 或左括号，也不得被按钮内边距裁切。列表上方槽位三态互斥：无词且未展开时无任何行；收起且有词时显示搜索词钮与右侧 `36 × 36` 清除按钮（点词展开、点清除清空；#307 起清除钮使用共享冻结矢量叉号 `IconCloseGeometry`、1.8px 圆头描边绑定按钮前景，取代 `✕` 文本字形，可访问名保持「清除搜索」）；展开时显示输入行（MaxLength=140，占位“搜索便签”），左嵌 14 × 14 DIP 放大镜，文字与占位左起点统一 32 DIP；非空时右嵌 28 × 28 DIP「清空当前搜索词」按钮，点击清空并保留焦点。搜索展开或搜索词非空时，底部放大镜触发按钮显示暖蜜桃激活圆底；输入行使用可中断高度揭示，列表视口变矮而底部命令区位置不动。Esc 清空并收起；Ctrl+F 在任意工作区切到便签、展开并聚焦。无匹配时列表区显示“没有匹配的便签。”与“清除搜索”，底部命令区保持可用。筛选约束（标签 / 无标签 / 状态 / 日期）导致的空态提供“清除筛选”，点击还原到无约束便签列表（#149）；搜索空态只出现“清除搜索”、约束空态只出现“清除筛选”，两者互斥。
- 快速新增正文输入框带与管理窗口一致的占位文「写下要记住的事情吧…」（#149）：空白时可见、输入后隐藏，避免空白框不像输入区。
- Tab 顺序：搜索按钮在 `＋ 添加便签` 之后；输入框展开时位于列表首卡复选框之前，收起时移出链。视觉顺序与该 Tab 合同一致。
- 底部命令区的 `DatePicker`、`ComboBox`、标签选择器、复选框、Popup、`ScrollViewer` 和 `ScrollBar` 必须从悬浮窗局部资源解析日间主题，不得回退应用级旧主题或默认 WPF 样式。
- 快速新增区的输入背景、输入文字、提醒标签和错误文字必须分别绑定局部 `NoteInputBrushKey`、`NoteInputTextBrushKey` 和 `ErrorBrushKey`；窗口级资源可覆盖同名应用资源，但不得改变这些输入/错误语义 token 的局部归属。
- 完成复选框继续通过 `Tag=note.Id` 提交；失败时取消勾选并显示既有错误信息。
- #233：完成成功后，发起窗口底部显示「已完成「X」· 撤销」，使用 #214 的唯一最近操作槽、10秒时限和焦点/悬停暂停规则。完成与删除相互替换，不形成撤销栈；撤销完成走现行重新打开事务，以撤销提交时刻推进提醒 cursor，不恢复旧提醒状态快照。失败不显示新的完成成功提示，重新打开本身不产生完成撤销。

### 交互时钟相位（#241）

两个窗口共用应用级交互时钟：同一个 250ms、Background 优先级的 `DispatcherTimer`，频率不变。每拍的下游工作（悬浮窗渲染、管理窗口时间、撤销到期、提醒送达、节假日刷新、验收状态推进）语义不变；做完后按工作区快照所用的时钟重算下一次间隔，让下一拍落在下一个四分之一秒边界之后 20ms，秒位变化因此贴住整秒，不再自由漂移后回绕。

- 落点余量 20ms 必须大于计时器的量化误差（#241）：`DispatcherTimer` 的到期时刻是 `Environment.TickCount` 加上截成整毫秒的间隔，TickCount 随系统时钟中断量化（约 15.6ms），读数最多落后一格，所以计时器最多比请求早一格再加 1ms 触发。余量不大于这一格时，提前触发的拍点落在边界之前，这一拍显示的仍是旧秒，下一拍又瞄准下一个边界，这一秒的秒位晚约 250ms；中断网格相对整秒的相位每次开机固定，某些机器上会稳定复现。
- 间隔由纯函数只按当前时刻算出，限制在 10–270ms，上限是一个周期加余量：正好在边界上时，下一拍瞄准下一个边界之后 20ms。系统时间向前或向后跳变、睡眠恢复、手动改时间之后，下一拍直接重新对齐，不忙等，也不会长时间不刷新。validate-only 验证事实覆盖正好在边界、边界前 1ms、边界后 249ms、向前跳变、向后跳变和睡眠恢复，并逐相位验证计时器提前一格（按 16ms 算，另加 1ms 截断）触发时拍点仍在边界之后。
- 实际节奏只作诊断度量，不作门禁：不可见桌面加 BelowNormal 运行本身会抖动。

### 渲染签名稳定刷新（#212）

悬浮窗 250ms tick 刷新按渲染签名分流，不逐拍整表重建：

- 渲染签名输入：当前工作区、显示精度、便签筛选与搜索词、按当前倒计时排序或便签排序产出的记录 ID 序列、每条记录的标题/目标时刻/标签/完成状态/卡片错误文本/提醒摘要（含「下次提醒」）、主项身份（首条记录与「距离下班」/「下班啦」存在性）。倒计时顺序变化或恢复时间排序会改变签名并立即重建行树；剩余时间的数值变化（同一结构、同一精度下的下一秒）不改变签名，继续走原位更新路径。
- 签名不变时不重建行容器，只更新随时间变化的内容与底部状态（今日已赚）：行与便签卡实例保留。便签卡上 tick 只触达会随时间变化的文本；复选框、`…` 菜单触发器等交互元素实例必须保持，键盘焦点不得因 tick 迁移或丢失。
- #240：剩余时间分格按「跳过 / 就地 / 重建」三档更新。每个已渲染的倒计时行记住上次渲染的剩余文本、分格形状键（数字统一替换后的分格数、单位与每格位数）和 DPI 缩放：剩余文本与 DPI 都不变时整拍跳过；形状键与 DPI 不变时保留分格与数值实例，只改数值文字并同步分格与行根的可访问名称，秒位变化按 #239 直接切换、不淡入；其余情况（天数位数变化、#229 省略「天」分格、DPI 变化等）按现有排版与适配算法重建该行分格并同步行根名称，字号下限与单行不裁切照旧。行根名称「主要倒计时 {名称}，{剩余}」/「倒计时 {名称}，{剩余}」（含「距离下班」；「下班啦」收尾行不含剩余时间）由建行与逐拍更新共用同一个构造，读屏不得读到上次整表重建时的旧时间（#240）。
- #240：便签「下次提醒」按可见便签缓存，渲染签名与便签卡共用同一份结果；缓存在以下最先发生者作废：整分钟翻转、到达该便签缓存的提醒时刻、任一工作区状态变化、节假日日历状态变化。签名输入不变。
- 签名变化时才整表重建；重建后滚动偏移与焦点按「记录 ID + 控件角色」恢复：同一便签的完成复选框与 `…` 菜单触发器是不同角色，焦点必须回到原角色控件，不得落到同卡首个可聚焦控件。
- 悬浮窗隐藏（托盘/隐藏）或窗口最小化时 tick 跳过渲染；恢复可见或还原到正常态时立即渲染一次。首次显示前的初始渲染不受此门控。
- 主窗口倒计时行已有同名语义（就地更新 + 重建恢复），剩余时间分格同样按 #240 的「跳过 / 就地 / 重建」口径更新，上次渲染的剩余文本即比较键；两个窗口共用合同口径，各自实现。

### 局部滚动条

- 悬浮正文滚动条使用局部样式，不改变主窗口滚动条；垂直滚动条保留 `10px` 命中热区，常态、悬停和拖动状态的可见 thumb 均为 `4px`，只通过不透明度渐进增强视觉反馈。
- 命中轨与滚动条列的区分（#157 写入合同）：模板 `FloatingScrollBarHitRail`（`Width=10`）是设计的命中热区几何；WPF 滚动条列的实际宽度可被系统滚动条度量撑得更宽（100% 缩放 17 DIP、125% 缩放 17.6 DIP），超出的部分透明、不可见、不参与可视构图。视口右缘的探针比较以「滚动内容槽右缘 − 设计命中轨宽」为确定性基准，不以随系统度量漂移的列宽为基准；可见 thumb 仍右缘对齐、不得覆盖正文。
- 滚动条、卡片和日期印记最右不得超过 `x=396`，thumb 在任一状态都不能覆盖正文。
- 鼠标滚轮与真实 thumb 拖动必须改变同一个 `FloatingBodyScroller` 的偏移；便签列表与便签卡正文不得新增内部滚动容器，快速新增输入框内部滚动与快速新增展开态字段区滚动（`FloatingNotesCommandScroller`）除外。
- 共享滚动上下文提示（#365）：`ScrollContextHint` 接入悬浮主列表与快速新增字段区、管理窗口倒计时和便签列表、提醒中心及规则编辑器列表。加载、视口尺寸或偏移变化时按实际业务内容判断各方向是否溢出。首尾留白、伸出末卡的日期轨道和补位动画的位移都不算内容；末组折叠时量到组头为止。仅剩底部留白时，即使滚动条尚未到底也撤下下缘提示。
- 新方向的提示约 1.2 秒后出现。普通视口上、下各用 18 DIP 线性渐隐，从上缘 18%、下缘 10% 不透明度向内过渡至完全不透明；有粘性日期条时，上缘改从条底以 40% 起渐变 18 DIP，条面与护板不参与渐隐。到边或无溢出立即撤下对应遮罩，系统对比度下全部撤下，关闭后按当前位置恢复。遮罩不改变布局、命中、滚动或焦点。`FloatingStickyDateStripAndSharedScrollContextHint` 与 `FloatingScrollContextHintFollowsOverflow` 覆盖六处真实视口、首尾留白、粘性区像素、虚拟化 `0→30→0` 与系统对比度往返。

### 小尺寸命中区合同（#143）

`520 x 390` 外壳内常规快速操作的命中区下限为 `36 DIP`，相邻命令按钮横向间距 `8 DIP`。紧凑例外见下：

- 头部：托盘/管理/退出图标按钮 `36 x 36`；倒计时/便签页签命中高度 `36`。头部三枚图标按钮之间保持既有紧凑 `3px` 间距例外：目标已达 `36 x 36` 尺寸口径（WCAG 2.5.8 尺寸口径达标），加宽间距会挤压标题列实测可用宽度（现仅约 `3px` 余量）造成标题裁切。
- 便签卡：完成复选框命中槽位 `36px`（不覆盖日期条或正文）；右侧 `…` 菜单触发器 `36 x 36`，中间正文列为 `245px`（含上缘 `18px` 单行日期条与 `8px` 右留白，正文可用宽 `237px`；固定 `319px` 卡宽不变，#335）。滚动条 `10px` 命中热区维持 §10「局部滚动条」的例外口径。
- 底部命令保持 38 DIP 命中高度。快速新增展开时，§4 所列五个操作共用固定末行，逐一检查完整可见、互不重叠、可以点击且右缘不超过 `x=396`；字段区的可见范围按实际滚动视口量，不能把顶槽、分隔线或操作行算进去。
- 搜索输入行与收起后的提示行均高 36 DIP。提示行的清除钮为 `36 × 36 DIP`，与词钮相隔 8 DIP；展开时的框内清除钮为 `28 × 28 DIP`，输入框右侧留 44 DIP，不遮挡正文。撤销按钮最小命中高度为 28 DIP。
- `Countdown.CSharp.Tests.ps1` 的 #143 源码契约与真实窗口的可见范围、命中和焦点检查共同验收。

### 验收边界

必须检查空态、极长标题、长剩余时间、长便签、提醒规则入口与摘要、次级编辑器、Popup、滚动到底部，以及 `＋ 添加便签` 展开态与 `…` 菜单。任何视觉变化都不得移动角色锚点、扩大窗口、遮挡现有热区或引入默认 WPF、冷蓝荧光、霓虹样式。

多文件发布下 `executable.sha256` 只绑定实际生成基线的 apphost `window-verification/MinminCountdown.WindowVerification.exe`，钉不住 runner 内嵌的 `MinminCountdown.dll`；GeometryPreflight 另行显式绑定并证明候选 `$AppPath` 产品 DLL。像素语义以本版 PNG 为准，不改该弱绑定算法，也不把 runner 哈希混入产品 payload aggregate。主窗口与本节共用这一条口径，不再各写一套。

现役五帧与场景对应（v111 基线 `assets/ui-references/floating-window/520x390/2026-12-26-v111/manifest.json`，实际路径与哈希以该 manifest 为唯一依据；#236 新增 `floating-workday-complete-day` 收尾状态）：

| 帧 | 证明的场景 |
| --- | --- |
| `floating-countdowns-day` | 倒计时工作区（暮蓝金霞）：距离下班 62 DIP 表格大读数（玫红秒位）+ 沿海电车与三玩偶分层 + 次级珍珠白卡 + 底部已赚与遮罩眼 |
| `floating-workday-complete-day` | 下班收尾（暮蓝金霞）：晚霞停靠小屋站、`18:00 · 小屋站到了` / `下班啦` + 居中金额与眼睛遮罩 + 次级倒计时与底部鼓励语 |
| `long-notes-day-top` | 长便签列表顶部（暮蓝金霞）：居中 `272 DIP` 珍珠白纸面（避开左右玩偶）、pastel 上缘单行日期条、左右 `36 DIP` 操作列、`10 DIP` 滚动条、`…` 菜单与固定底栏 |
| `long-notes-day-bottom` | 长便签列表底部（暮蓝金霞）：粘性日期条不透明护板无残字漏出、末尾正文/提醒/标签完整可见、滚动条触底、底部命令区常驻 |
| `notes-search-expanded-day` | 便签搜索展开态（暮蓝金霞）：居中 `272 DIP` 珍珠白搜索输入槽（14 × 14 图标、32 DIP 文字起点）、底部搜索钮高亮、与便签卡零重叠 |

## 11. 元素与状态清单

本节是主窗口与提醒中心的可见元素清单，供实现与验收逐项核对。

管理窗口共用（暮蓝金霞）：薄雾紫画布（`#EEEAF9`）顶部呈现约 174 DIP 的海岸、电车与三玩偶页头（底缘 24 DIP 自然渐隐融于画布、无贯穿横线），左侧主标题 `敏敏子的时光小屋` 与当前月日星期、并排分段页签左缘固定在 `x=30`。右上保留 `窗口置顶`、最小化与关闭。命令栏含页面标题与无框记录数（`N 个倒计时` / `N 个待办`），右侧为 `筛选`、`标签` 与设置齿轮（右缘对齐内容区）。显示设置弹层（`PreferencesPopup`）为 `444 DIP` 珍珠白业务弹层，紧贴管理窗口海岸页头下方展开（海岸只保留在管理窗口标题区及独立次级窗口 `ReminderWindow` / `ReminderRulesEditorWindow` 的裁切标题区，不重复铺入设置弹层正文），内含显示精度、月薪、上下班时间、`取消` 和 `保存设置`。底部保留北京时间，右侧按 §4 的静默、筛选摘要、操作反馈与撤销规则显示。系统对比度开启时海岸装饰与占位一并收起不留空白。

倒计时页：命令栏显示 `N 个倒计时`，处于自定义顺序时在 `筛选` 左侧条件显示次级按钮 `恢复时间排序`（按截止时间排序与便签页保持折叠）；折叠新增行含名称、截止日期、`＋ 添加倒计时` 和展开入口，展开后含标题、可键入的截止时刻 `HH:mm:ss`、标签与提醒规则。首条未到期倒计时为雾紫至杏粉横向釉面卡，标题旁按截止时间排序时显示「最近期待」微章、自定义顺序时切换为「优先关注」微章，常规行为不透明珍珠白卡，已到期排末去釉面；行内右侧保留对齐余量与完整无裁切的「编辑 / 删除」双幽灵动作。

便签页：命令栏显示 `N 个待办`。新增/编辑卡位于底部固定区域或行内目标卡下方，首行是正文、便签日期、`＋ 添加` 或 `保存`（编辑时显示 `编辑便签` 与 `取消`）；次行是带铃铛的提醒规则入口、标签选择器与规则摘要。列表顶部固定工具条左侧为 `未完成 N` / `已完成 N` 分段，右侧为搜索便签及非空时的清除按钮。选择便签后在工具条下显示批量操作横幅。日期分组内的珍珠白便签卡保留完成勾选、正文、提醒、彩色标签芯片与完整无裁切的「编辑 / 删除」双幽灵动作。

提醒中心（暮蓝金霞）：窗口标题 `提醒中心（N 条）`（显示在任务栏，#215），薄雾紫窗底顶部保留裁切海岸页头、`提醒中心` 标题、`N 条` 冷紫圆角计数胶囊（`ReminderCenterCountBadge`）、轻瓷次级按钮 `全部知道了` 与 `收起`；外置窄轨纵向滚动列表内的 `12 DIP` 珍珠白条目卡（`8 DIP` 来源图标块、来源标签 `便签` 或 `倒计时`、H2 来源正文或名称及超两行展开入口、`计划：YYYY 年 M 月 d 日 HH:mm（北京时间）`、四档向下取整相对时间胶囊徽章、`1 DIP` 冷紫分隔线、站台靛「知道了」与轻瓷「稍后提醒」主处置行及「打开来源」/便签专属「完成便签」双幽灵延伸行）。

### 方向参考图身份与稿 01–38 实拍映射（#407）

- **静态方向参考稿与真实 WPF 渲染的区分口径**：PRD #377 的 38 张静态方向稿（稿 01–38，含原 `assets/ui-references/` 根级 5 张历史 AI 稿）只表达目标构图、视觉层级与色温方向，**不进入任何 manifest、不作为逐像素门禁、不替代真实 WPF 渲染验收**；所有窗口外形、字体回退、DPI 排版、对比度、键盘焦点、高对比度与业务事务均以隔离桌面真实 WPF 渲染实拍及独立窗口验证事实（当前 84 条）为准。
- **旧暖粉与旧图退役范围（#407）**：
  - 共享语义令牌（`ApplicationTheme.cs` / `App.xaml`）、`ConfirmationDialog`、`TrayIconHost` 托盘菜单、`MainWindow` 筛选弹层未选芯片、`FloatingWindow` 筛选空态「清除筛选」按钮与居中 319 DIP `FloatingNoteEntry`（`x=100.5..419.5`）全部切换为暮蓝金霞体系；`RadiusControl` 与下拉/日期框箭头圆角统一为 `8 DIP`（`0,8,8,0`）。
  - 退役零消费者死键（`WorkdayCompletionGlowTop/Bottom`、`WorkdayCompletionTitle/TimeFontSize`、`CanvasDeep*`、`CoralAction*`、`PinkBadge*`、`MainEnamelDisabled*`、`MainPrimaryCountdownAccent*`、`IconAccent*`、`MainEnamelGlint*`、`Character*Dock*`、`FloatingDay*DockBrush`）与旧暖粉壳层分支；6 张零运行时消费旧暖粉 PNG（`component-day-{outer-shell,header,mascots,card-frame}.png`、`main-{countdown,notes}-scene-day.png`）已于 #407/#410 移出 `MinminCountdown.csproj`、`Countdown.ReleaseContract.psm1` 发布载荷与现役基线 `sourceBinding`，并于 #417 连同原历史装饰校验脚本 `ornament:day-scene` / `ornament:issue-359-scene-assets` 一并从仓库移除；悬浮窗内 3 个已折叠的旧暖粉 `<Image>` 占位元素亦已于 #426 彻底清除。
  - **用户标签色完整保留**：新建标签四色色板（`#FFF7E8` / `#FBAE90` / `#FEF5DC` / `#F9DFDB`）与磁盘已有 `Tags[].Color` 原样保留，不迁移、不改写。
- **稿 01–38 对应实测证据与验证场景映射**：

| 稿件范围 | 覆盖表面与核心交互（对齐 PRD #377 稿 01–38 分组） | 对应验证场景 / 独立检查器 |
| --- | --- | --- |
| 稿 01–08 | 悬浮窗工作日暮蓝海岸、下班收尾、普通主项与筛选摘要、便签纸面/粘性日期条、搜索、居中快速新增（`x=260`）、未匹配空态与多条目标 | `FloatingDuskScenario`、`FloatingPersonalScenario`、`FloatingReadingScenario`、`FloatingNoteSearchScenario`、`FloatingQuickAddJourneyScenario`、`MotionInterruptionReducedMotionAndIdleGateScenario`、`check_journey.py` / `check_arrival.py` / `check_native.py` / `check_personal.py` |
| 稿 09–16 | 管理窗口倒计时与便签双页、编辑倒计时、便签多选批量、空列表、紧凑 `720×560`、已完成分段与行内编辑便签 | `MainCoastScenario`、`MainCountdownCreateAndEditScenario`、`MainNotesTimelineAndEditScenario`、`MainNotesInlineEditAndDraftScenario`、`MainNotesBatchMultiSelectAndUndoScenario`、`CrossDpiScreenReaderAndHighContrastScenario`、`check_coast.py` / `check_handoff.py` |
| 稿 17–21 | 提醒中心双来源首屏、稍后预设与自定义、稍后表单错误、送达与处置写盘失败重试、提醒规则编辑器（0–8 条） | `ReminderCenterCreamPolishAndRightAxisScenario`、`ReminderCenterSnoozePresetsAndCustomScenario`、`ReminderDeliveryAndBatchRetryScenario`、`ReminderSourceAndCompleteScenario`、`ReminderRulesDraftAndValidationScenario` |
| 稿 22–26 | 显示设置弹层、日期与多标签筛选弹层、标签管理与 4 色轮换、共享 7×6 日历与 3×4 月年视图、共享标签多选器 | `MainPreferencesAndWorkHoursRecalcScenario`、`MainAndFloatingFilterSyncScenario`、`MainTagLifecycleAndPickerScenario`、`MainCalendarAndTimeInputScenario` |
| 稿 27–31 | 确认与恢复框：删除这条便签、退出未保存确认、启动设置恢复、单实例激活失败提示、完成这条便签确认 | `CrossWindowDeleteCompleteAndUndoScenario`、`DesktopIconTrayResetAndSafeExitScenario`、`StartupSafetyScenario`、`ReminderSourceAndCompleteScenario`、`CrossWindowVisualParityScenario`、`check_dialogs.py` |
| 稿 32–36 | 托盘菜单、悬浮窗便签「…」菜单、系统高对比度往返、应用大图标（48–256px）与托盘小图标（16–32px） | `DesktopIconTrayResetAndSafeExitScenario`、`Test-CountdownTrayMenu.ps1`、`FloatingNoteOverflowMenuScenario`、`CrossDpiScreenReaderAndHighContrastScenario`、`CrossWindowVisualParityScenario` |
| 稿 37–38 | 节假日日历未就绪/加载中与恢复、月薪为零无虚构金额与唯一鼓励语 | `FloatingDuskScenario`、`MainPreferencesAndWorkHoursRecalcScenario`、`check_arrival.py` |

- **#410 统一换版与审查/CI/retro 收口状态（2026-12-17，v105）**：#410 已在 150% / 144 DPI 隔离桌面完成 `2026-12-16-v102` → `2026-12-16-v103`（审查修复）→ `2026-12-17-v104`（CI `GeometryPreflight` 修复）→ `2026-12-17-v105`（`/retro` 补齐其余两处潜在无头 `GetLabeledBy()` 标签 peer 物化，14/14 帧零像素差）十四帧官方基线重拍、清理双窗 `CanonicalSourcePaths` 与 `CrossWindowVisualParityScenario` 退役路径校验、修复管理窗编辑器锚定导致的 Tab 顺序奇偶翻转缺陷（`MoveChildBefore`）、补齐 `SharedWindowIcon.TryLoad` 容错与 `MainWindow.Closed` 焦点引用清理，并同步更新 `DESIGN.md` 与 `docs/evidence/*.json` 现役绑定。此前暂留的两处旧 v101 延后项（`CSharp` 退出码 `75` 与 `Tooling` 的旧 v101 绑定）全部清零，洁净提交上全七阶段门禁全部退出 `0`。

### 视觉基线演进口径

“视觉基线”指 manifest 钉死的真实 WPF 渲染截图集合，是视觉变化的唯一验收依据。

- 捕获口径固定为 Aliased + Ideal 文本渲染（灰阶抗锯齿与 Display 格式化会随显示拓扑漂移），文本渲染因此不随显示拓扑和时段漂移；但像素门禁仍绑定生成基线时的显示缩放。现役基线在 150%（144 DPI）下生成并通过；2026-10-19 在 125%（120 DPI）下，两棵不同的树都以 `CrossInterfacePageSpecificComposition` 失败（当时该事实还要求源码树模式下两组像素基线全部通过，这一项现单列为 `CrossInterfaceReferenceBaselinesCurrent`），切回 150% 后 CSharp 通过。原因推断为布局取整仍按窗口实际 DPI 进行，验证注入的 96 DPI 工作区只解耦窗口几何与夹取。CSharp 报参考基线失配（阶段以 75 退出，启动器列出“参考基线待重拍”）而视觉源码未改时，先比对 `-CSharp.err.log` 里 `MONITOR_DPI_PROBE before=` 与最近一次通过的值；缩放不同就恢复缩放后重跑，不为过门禁重拍基线或放宽阈值。视觉复验遇到“捕获整幅透明”时，在显示器唤醒的会话时段重试。
- v21、v22 时期的历次重拍记录（#146–#157 的构成变化、聚合 SHA-256 与旧帧归档位置）见 [视觉基线与 token 收口演进史](docs/视觉基线演进史.md)，仅供追溯，不是现役规则。

当前状态（2026-10-10，#211 重拍）：#211 管理窗口工作区适配把 1165×1350 由钉死尺寸改为首选尺寸——最小 720×560、窗口级滚动宿主 `MainWindowScrollHost`（纵向为主、横向兜底）、身份区 `CaptionHeight` 58→176 使空白整区可拖动、每次显示与工作区变化时按所在显示器工作区夹回（新增 `MonitorWorkAreaResolver` 深模块，生产走 `MonitorFromRect`+`GetMonitorInfoW`，验证经 `OverrideForValidation` 注入）、用户调整在本次运行内保留不持久化。主窗 8 帧中无日期内容的 5 帧（countdowns-empty、notes-empty、notes-representative、notes-edit、notes-filter-open）与 v32 逐字节一致；其余主窗 3 帧（countdowns-representative/-stress、notes-stress）与悬浮 4 帧的全部像素差异来自参考夹具按 `referenceUtc` 相对日期排布的内容随捕获日顺延（2026-10-09→2026-10-10），非构图变化；捕获全程在注入 2560×1600@1.0 工作区下进行，窗口保持 1165×1350 首选构图、滚动条不现身。`MainWindow.xaml(.cs)` 随本次改动入主窗 `sourceBinding`（`MonitorWorkAreaResolver.cs` 为行为源不入 sourceBinding，由发布契约 IntegrityHashes 钉住），按现役 Aliased+Ideal 口径生成 v33 双 manifest：主窗聚合 SHA-256 `A5C57A9EB6D6F43C20F4BBECFDC20F0A55B93EDABD1D84F0332FE249CEE3A328`，悬浮窗聚合 `4FB37BBCB23C7DBDADEF2E49EB18C71261FCDBEFA2CA56B2B2A88C17AE3C47D3`。2026-10-10 套件 run（BaselineGenerate 20261010T191200641-556dd48c；CSharp 20261010T192514217-b627f9d3 全绿，含新探针 `MainWindowFitsInjectedWorkAreas`/`MainWindowIdentityZoneDragRegion`；Ui 20261010T191524754-3a8a87f7 绿）中双基线门禁全部通过，v33 自此担任现役验收基线，v32 解除现役引用并归档保留。

当前状态（2026-10-12，集成尖端重拍）：#212 悬浮窗稳定刷新、#214 就地撤销、#216 讲述人播报和 #231 按显示尺寸解码叠在同一棵树上，v33 的 sourceBinding 已对不上。现役验收基线改为 `2026-10-10-v43`。BaselineGenerate `20261012T024658620-d4e1fc33` 在物理屏 2560×1440 上生成双 manifest：主窗 8 帧聚合 SHA-256 `567E564D6494DB59E1BAFEBC902B7F59494313904E1B29EEC045430FCC7C9FED`，悬浮窗 4 帧聚合 `64D79233EDC4AEB2B6D41A0B8B88853B09E02B51C3492106E977DA6DA59772DD`，`executable.sha256` 均为 `785ECBDA5FA48535A786DCB4F559A1720D1CF07B0B4CEEE3154D299BE8924D37`。v33 保留为 #211 的历史捕获，不再作为现役门禁。

当前集成候选（2026-10-13，#235 / #236 随 PRD-210 集成分支合入 main）：主窗便签多选与原子批量操作、下班收尾已合入。候选基线为 `2026-10-13-v52`，双 manifest 重拍与独立 CSharp / Ui 回归通过前不视为验收完成。v50 合入 main 后，main 的内存修复（`PopupFocusLifecycle` 将动态菜单状态从静态集合移到 Popup 自身）改变了 `UiControls.cs` 的源码绑定，v50 随之失效；按正式隔离入口重拍为 v52（v51 已被并行分支占用），生成与独立像素复验分别记录，不修改历史 manifest 来替代重拍。v44 为 main 侧内存修复的上一版基线，v49 为上一批已通过完整相关本机检查的集成快照。v48 曾因站立帧键盘焦点残留未接受；v49 已修复捕获前清焦点并增加失败闭锁断言，v50 起继续保留。

当前状态（2026-10-13，#237 管理窗等比收缩重拍）：管理窗口两页（倒计时、便签）连同设置弹层（#221）、筛选弹层、标签管理弹层与便签批量操作栏（#235）等比收缩，首选尺寸 1165×1350→864×1000，以办公室 1920×1080@100% 一屏放下为上限；最小 720×560、窗口级滚动宿主与工作区夹回不变，不引入 Viewbox。#221 列表优先布局按同一规则缩放：设置弹层宽 600→444、倒计时列表最小可读视口 252→187、便签搜索框 220×48→163×36（DIP），首选尺寸下倒计时列表仍至少完整显示三行。管理窗口字号整体降一档（H1→H2、H2→Body、Body→Caption，`TypeDisplayFontSize` 44→32，仅管理窗口引用），文字下限 13、命中区下限 24，1px 线与 2px 焦点环不缩放，日期框按完整中文日期放宽而不按比例取整；悬浮窗、提醒中心、规则编辑器、对话框与共享组件不变；取舍理由见 [ADR 0001](docs/adr/0001-management-window-proportional-shrink.md)。现役基线改为 `2026-10-13-v54`，主窗基线移到 `main-window/864x1000/`；基线版本号跨分支全局分配，v45–v53 均已用过（v45–v50 为 PRD #210 的集成分支与子分支，v51 为本票首轮未合入的重拍，v52 为 main 补回集成合并改动后的重拍，v53 为本票变基重做时发现倒计时日期框裁切而作废、未提交的重拍），本版取下一个未用编号。BaselineGenerate `20261013T114818166-27ba04f4`（Build `20261013T113617665-f1d0ab88`）生成双 manifest：主窗 9 帧聚合 SHA-256 `5AC0401E4046FE1947C8202962EA397578D1A6107592CA5A5E40F82FC4C4F172`，悬浮窗 5 帧聚合 `C72A8DE6F924101522791D7000844F3D359A7DB5801F2B8A459D39440590DAD6`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`；悬浮窗 5 帧的 PNG 与状态指纹和 v52 逐字节一致，悬浮窗渲染未受本票影响。日间单边框门禁的装饰带仍按素材像素声明（`MainDecorationSceneBands.psd1` 不变），由门禁按帧高换算；x=200 扫描区间、预期边线（含占位文字字形行）与标签带按 v54 实拍重推导，阈值 delta≥30 不变。v52 保留为 #235 / #236 集成候选在 1165×1350 下的历史捕获，不再作为现役门禁。

当前状态（2026-10-14，日间纯装饰图顶角残桩清除重拍）：`tools/Test-MainDayOrnamentScene.ps1` 自 0208b1eb 引入起纯净度门一直失败，且没有任何套件阶段或 CI 执行它。失败像素只在 0–19 行的 x=0–2 与 x=1162–1164：生成器把这 6 列当外框保留，但仓库 PNG 是更早整行铺色版本的原地输出，铺平区的外框早已不存在，保留逻辑实际只把旧顶边留成两个上角的 3×20 px 残桩。生成器改为装饰带外整行铺色（窗框由 DWM 绘制，装饰 raster 不自带外框），两张日间装饰图原地重建：countdown 96 px、notes 120 px 变为所在行背景色，装饰带与其余各行逐字节不变；`MainDecorationSceneBands.psd1` 不变。测试改读当前检出的 PNG，新增重建不动点门（重新生成不得改变仓库 PNG），并接入 Tooling 阶段。生成器、测试与 PNG 均在主窗 `sourceBinding` 内，现役基线改为 `2026-10-14-v55`（跨分支未占用的下一个编号）。BaselineGenerate `20261014T152529217-f6b420cf` 生成双 manifest：主窗 9 帧聚合 SHA-256 `17149D9C56BE5BB44B4B13925064A304892A05531A98C392FB86FBBDF0CE3818`，悬浮窗 5 帧聚合 `C72A8DE6F924101522791D7000844F3D359A7DB5801F2B8A459D39440590DAD6`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。主窗 9 帧与 v54 的像素差异只在顶部 0–14 行的左右两端（倒计时页每帧 54 px、便签页每帧 70 px），悬浮窗 5 帧与 v54 逐字节一致。v54 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-20，主题画刷冻结替换重拍）：validate-only 偶发的 0xC0000409 崩溃指向 WPF 渲染线程处理共享 `SolidColorBrush` 的更新命令时，遍历到悬空监听者并触发 CFG 快速失败。`ApplicationTheme` 原把语义与组件画刷做成绑定驱动、不可冻结的共享画刷，配色变化时就地改色；现改为冻结画刷整枚替换（§13.1），悬浮窗行与便签卡、底部状态、确认框别名和托盘菜单改为按资源键或在主题入口重取。`ApplicationTheme.cs`、`UiControls.cs` 与悬浮窗源码在 `sourceBinding` 内，现役基线改为 `2026-10-20-v56`（跨分支未占用的下一个编号）。BaselineGenerate `20261020T182132555-f3e9f6bd` 生成双 manifest：主窗 9 帧聚合 SHA-256 `3CBDAD8382A023E1E8108313DA06C16BB1FBDB6961A0F507F4448D67E0D01A5A`，悬浮窗 5 帧聚合 `38251D8842C7CE90372FD4A861E5F24A5AF4FEC686C4FF5127829CDB1B63460C`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v55 逐字节一致，日间渲染没有变化。v55 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-21，倒计时装饰带遮挡与日历月视图修复重拍）：自 #221 列表优先改版起，倒计时页紧凑编辑卡的顶边落在画布约 `235 DIP`，比顶部装饰带下沿（`TopBandEnd` 395 按 1000/1350 换算约 `292.6 DIP`）高出约 58 DIP，不透明卡面盖住了装饰带里美乐蒂、玉桂狗和酷洛米的下半部分；v52 起的倒计时帧都带着这处遮挡，v56 也照单收下。现把 `CountdownWorkspaceBody` 上边距由 19 改为 84（编辑卡顶边约 `300 DIP`，与便签页一样在装饰带下沿之下留约 7 DIP），列表视口相应缩短 65 DIP，首选尺寸下仍完整显示三行；顶部手写装饰由 `(475,3)` 移到 `(395,55)`，落在装饰带波浪线下、酷洛米左侧。日期选择器的 `CalendarItem` 模板此前没有定义月视图 7 × 7 与年视图 3 × 4 的行列，也没有星期标题模板，42 个日期格叠进同一格；现补齐行列、星期标题模板与统一格子尺寸。新增运行态字段 `DecorationBandCharactersUnobstructed` 与 `DatePickerCalendarMonthGridLaidOut` 并纳入 validate-only 必需真值；日间单边框门禁的倒计时 x=200 扫描区间、预期边线与标签带随编辑卡整体下移 65 行，阈值 delta≥30 不变。`App.xaml` 与 `MainWindow.xaml` 在主窗 `sourceBinding` 内，现役基线改为 `2026-10-21-v57`（跨分支未占用的下一个编号）。BaselineGenerate `20261021T145800858-d9c72cfb`（Build `20261021T145437356-304a1577`）生成双 manifest：主窗 9 帧聚合 SHA-256 `9D0CA39B19D4A0F50E2DFEFC49517B2254EFE346D1E6FB3A7F5CDE01244FD771`，悬浮窗 5 帧聚合 `3A20BBD1CEFA1EF8C4C9EF3A38FCEDFA408344C691AF8D3F939CCEA529BB3597`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v56 相比，主窗 `main-day-countdowns-empty`、`main-day-countdowns-representative`、`main-day-countdowns-stress` 的 PNG 有变化，主窗其余 6 帧与悬浮窗 5 帧的 PNG 逐字节一致。v56 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-21，命令栏图标矢量化重拍）：命令栏设置齿轮与折叠新增行展开入口此前用 `⚙`、`⌄`/`⌃` 文本字形，又沿用共享按钮左右 13 的内边距，41/36 宽按钮的内容区只剩 9/4 DIP，比字形还窄；v52–v57 参考帧里齿轮被裁得只剩一截、展开箭头只剩一个小点。现改为矢量路径并把内边距归零（见「视觉铬与窗铬合同」的矢量命令图标），展开入口改为旋转同一 V 形表达收起与展开；新增运行态字段 `MainCommandIconsUseVectorPaths` 并纳入 validate-only 必需真值。`MainWindow.xaml` 与 `MainWindow.xaml.cs` 在主窗 `sourceBinding` 内，现役基线改为 `2026-10-21-v58`（跨分支未占用的下一个编号）。BaselineGenerate `20261021T213458721-3096d689`（Build `20261021T213140162-c12bbc2c`）生成双 manifest：主窗 9 帧聚合 SHA-256 `C427F1EF1B0E522FB08221402A95504FD8208E5DC8301FCEDC51FBFCC984ED87`，悬浮窗 5 帧聚合 `3A20BBD1CEFA1EF8C4C9EF3A38FCEDFA408344C691AF8D3F939CCEA529BB3597`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v57 相比，主窗 `main-day-countdowns-empty`、`main-day-countdowns-representative`、`main-day-countdowns-stress`、`main-day-notes-empty`、`main-day-notes-representative`、`main-day-notes-stress`、`main-day-notes-edit`、`main-day-notes-filter-open`、`main-day-notes-selected` 的 PNG 有变化，悬浮窗 5 帧的 PNG 逐字节一致。v57 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-21，悬浮窗设置齿轮同心重拍）：悬浮便签页「设置」按钮的齿轮外轮廓以 15x15 框的 (7.5, 6) 为中心，居中放置的孔在 (7.5, 7.5)，孔偏下 1.5 DIP，齿轮整体也比「设置」文字偏高。现把外轮廓几何整体下移 1.5 DIP，与孔同心于框中心；新增运行态字段 `FloatingSettingsGearConcentric`（外轮廓、孔与框三个中心两两相距不超过 0.5 DIP）并纳入 validate-only 必需真值。`FloatingWindow.xaml` 在悬浮窗 `sourceBinding` 内，现役基线改为 `2026-10-21-v59`（跨分支未占用的下一个编号）。BaselineGenerate `20261021T221246332-b03702bf`（Build `20261021T221045002-00cffe63`）生成双 manifest：主窗 9 帧聚合 SHA-256 `C427F1EF1B0E522FB08221402A95504FD8208E5DC8301FCEDC51FBFCC984ED87`，悬浮窗 5 帧聚合 `EB3D7140A6B29883A3FF38CF2091D98C4C5A1F7E3F19A489318AD3376C0F2BEE`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v58 相比，悬浮窗 `long-notes-day-top`、`long-notes-day-bottom`、`notes-search-expanded-day` 的 PNG 有变化，主窗 9 帧与悬浮窗其余 2 帧的 PNG 逐字节一致。v58 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-24，架构加深重拍）：本轮架构加深只搬动实现、不改界面构成。桌面工作区连同原 `ApplicationSession` 的提交事务移入不依赖 WPF 的 `MinminCountdown.Core`（`DesktopWorkspace.cs`、`DesktopWorkspace.Transactions.cs`、`DomainLogic.cs`）；删除与完成的短时撤销槽改由 `DesktopWorkspace` 持有，`DeleteUndoOffer.cs` 只留确认文案；悬浮窗倒计时页的行、唯一视觉主项、空态与渲染签名改由新的 `FloatingCountdownProjection` 一次算出，`HolidayCalendar` 只给今天的下班时刻；色值与系统对比度角色只在 `ApplicationTheme.Tokens` 声明，`App.xaml` 不再写色值。`FloatingCountdownProjection.cs` 接替的是原本已绑定的悬浮窗代码，随本次加入悬浮窗 `sourceBinding`（悬浮窗绑定 25→26 个文件，主窗仍为 22 个）。上述文件都在 `sourceBinding` 内，现役基线改为 `2026-10-24-v60`（跨分支未占用的下一个编号）。BaselineGenerate `20261024T124657089-5b046468`（Build `20261024T124504287-818be52c`）生成双 manifest：主窗 9 帧聚合 SHA-256 `58411B9D319BDB8B3EAE9466D4ED4963C7EBD005720A0EC5A91C6309B17E503D`，悬浮窗 5 帧聚合 `F814FBCF7C1C5229DDF8FC727B6019F7FF16B20BD53E7052080A49EB2F433419`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v59 逐字节一致，日间渲染没有变化。v59 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-28，PRD #238 集成分支重拍：#245 与 #239）：集成分支 `integration/spec-238-motion-clock` 先合入两票。#245 把两个选中指示条（工作区页签、便签“未完成 / 已完成”分段）的圆角由 2 改为 0，静止时不再两端渐细；#239 删除秒位淡入及其 token、逐行簿记与 Harness 场景，秒位直接切换。两票改到的 `MainWindow.xaml`、`MainWindow.xaml.cs`、`MotionBehavior.cs`、`App.xaml`、`ApplicationTheme.cs` 与悬浮窗倒计时代码都在 `sourceBinding` 内，现役基线改为 `2026-10-28-v61`（跨分支未占用的下一个编号）。BaselineGenerate `20261028T005426416-51d401fb`（Build `20261028T005230728-9c538da1`）生成双 manifest：主窗 9 帧聚合 SHA-256 `FB433B00D6A1CB2250C95D9D65E7F7046C0072C24597295515ECA1340E15DCF8`，悬浮窗 5 帧聚合 `743369FB64160F506D9882906E5742DDA04DB07F91C49BA02D2C598D8E8937F1`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v60 相比，主窗 9 帧的 PNG 都有变化，差异只在指示条两端：倒计时页 3 帧只有工作区页签指示条（y 175–177）共 149 px；便签页 6 帧另有便签分段指示条（y 653–656，多选态在 y 687–690），共 341 px。14 帧的状态指纹与 v60 一致，悬浮窗 5 帧的 PNG 逐字节一致，秒位直接切换不改变静止帧。v60 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-28，PRD #238 集成分支第二批重拍：#243、#241 与 #242）：集成分支接着合入三票。#243 把便签完成离场改为淡出加补位；#242 让应用处理的键盘路径（Ctrl+1 / Ctrl+2 切换工作区、倒计时页 Ctrl+F / Ctrl+T 打开弹层、弹层内 Esc 关闭）即时到达终态；#241 让交互时钟每拍后按快照时钟重设间隔，秒位贴住整秒。#243 与 #242 改到的 `MainWindow.xaml.cs`、`MotionBehavior.cs`、`NoteCompletionExit.cs`、`SegmentIndicator.cs`、`UiControls.cs` 与 `FloatingWindow.Notes.cs` 都在 `sourceBinding` 内（#241 只改未绑定的 `App.xaml.cs` 与验证代码），现役基线改为 `2026-10-28-v62`（跨分支未占用的下一个编号）。BaselineGenerate `20261028T015635551-a1141fc6`（Build `20261028T015450331-cacb688c`）生成双 manifest：主窗 9 帧聚合 SHA-256 `B7A9D8F505E425AB7B74A5EDD9EEA135DF540E24022E3C4457750CFE04785BCB`，悬浮窗 5 帧聚合 `4ED84B8967AA973E95C70658E8B257975F107D9B5E25EB6C9A44C4FA1E43D36C`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v61 逐字节一致：三票只改过渡与时钟节奏，不改静止帧。v61 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-28，PRD #238 集成分支第三批重拍：#240 与 #244）：集成分支最后合入两票。#240 让剩余时间分格按需更新：文本、形状与 DPI 都不变时跳过，形状相同时原地改值，否则重建；悬浮窗便签的下次提醒按分钟缓存。#244 让弹层进入与退出的方向随触发点（在下方时从 −4 DIP 移入，在上方时从 +4 DIP 移入），ToolTip 连开即时出现，并在应用资源里关掉 WPF 自带的 ToolTip 弹层淡入。两票改到的 `App.xaml`、`MotionBehavior.cs`、`MainWindow.xaml.cs` 与 `FloatingWindow.Countdowns.cs`、`FloatingWindow.Notes.cs`、`FloatingWindow.xaml.cs` 都在 `sourceBinding` 内，现役基线改为 `2026-10-28-v63`（跨分支未占用的下一个编号）。BaselineGenerate `20261028T034010960-a11e4c46`（Build `20261028T033827304-6e37446d`）生成双 manifest：主窗 9 帧聚合 SHA-256 `AF38DEA55C439D3DC58080DEC322D9E9EA86C82EA86913E886641A622B5E67D0`，悬浮窗 5 帧聚合 `DDF984DBD8166060B811C95BCD5F34BC0417A13AD0D2215F2D40F2E21F6754D9`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v62 逐字节一致：两票只改更新路径与过渡方向，不改静止帧。v62 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-28，PRD #238 集成分支评审修复重拍）：集成分支合入 code-review 的修复后再拍一次。#240 让悬浮窗倒计时行根的可访问名称在就地更新与分格重建时都随剩余时间同步；#244 的 ToolTip 连开改按上一个 ToolTip 所有者的 `BetweenShowDelay` 判定，连开状态移入专用类型；#241 的落点余量、#243 的补位探针与验证代码清理不涉及绑定文件。改到的 `MotionBehavior.cs` 与 `FloatingWindow.Countdowns.cs`、`FloatingWindow.xaml.cs` 都在 `sourceBinding` 内，现役基线改为 `2026-10-28-v64`（跨分支未占用的下一个编号）。BaselineGenerate `20261028T061058920-6f1ce2df`（Build `20261028T060905730-a7a75a01`）生成双 manifest：主窗 9 帧聚合 SHA-256 `76CE6B8EC0DCE1AE20DB10BA5E1D0BE88EFD5F46974045F9222C721AF4B803EE`，悬浮窗 5 帧聚合 `3EFF9657819D19C1C7FBFB7414ADF21CEDA36B14DCE5FDDA2D3E961430F9BC3E`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v63 逐字节一致：修复只改可访问名称、ToolTip 连开判定与验证代码，参考帧截取前删掉的恒真等待也不改像素。v63 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-29，工作区页签焦点与指示条评审修复重拍）：2026-10-28 对主窗工作区页签的设计评审发现三处叠在一起的问题。一是 `ConfigureControls` 给模板自带常驻 `FocusRing` 的键盘路径控件（页签、次级 / 图标按钮、提醒帮助与单选、标签触发按钮）又套了 `MainKeyboardFocusVisual`，WPF 在 Alt、Tab、方向键时会绕过 `FocusVisualState` 单独点亮这层装饰描边；现在这类控件不再套 `FocusVisualStyle`（见 §4「主窗可操作性与紧凑命中」）。二是页签宿主 183×44 比容器可用区宽、高各多 1 DIP，被布局裁剪；容器取消透明边，内边距改为 `4,3,3,4`。三是两个选中指示条按命中框全宽对齐，伸到胶囊圆头下面，又与焦点环挤在同一条 3 DIP 环槽里；现在只取胶囊平直底边，落在焦点环外 1 DIP（见 §9），便签分段容器底内边距加 2、表头下边距减 2，便签行不移位。验证字段 `MainPrimaryAndPinSingleFocusStroke` 改为遍历键盘路径，`MainSegmentIndicatorGeometryMatches` 改为按模板部件独立推导几何。`MainWindow.xaml`、`MainWindow.xaml.cs` 与 `SegmentIndicator.cs` 在主窗 `sourceBinding` 内，现役基线改为 `2026-10-29-v65`（跨分支未占用的下一个编号）。BaselineGenerate `20261029T110051300-e0d50b1a`（Build `20261029T103655296-8fb33f23`）生成双 manifest：主窗 9 帧聚合 SHA-256 `62D536A3C52167E8EE714AF25610445B2999F3FBA623399FC16D3AAAEBD765DF`，悬浮窗 5 帧聚合 `3EFF9657819D19C1C7FBFB7414ADF21CEDA36B14DCE5FDDA2D3E961430F9BC3E`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v64 相比，主窗 9 帧的 PNG 都有变化：倒计时页 3 帧只有页签条（x 30–219、y 130–180），各 1891 px；便签页 6 帧另有分段指示条（y 653–660，多选态在 y 687–694），各 2633 px。14 帧的状态指纹与 v64 一致，悬浮窗 5 帧的 PNG 逐字节一致。v64 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-29，输入框焦点单层描边重拍）：v65 评审修复的跟进。文本框、下拉框与日期框获焦时，模板本来就把输入面边界换成 2px `ActiveBrush`，`ConfigureControls` 却又给它们套了 `MainKeyboardFocusVisual`，键盘进入时两道描边叠在一起；日期框的键盘焦点落在模板里的打开日历按钮（`PART_Button`）上，这枚按钮的 `FocusVisualStyle` 也没有置空。现在三类输入框不再套 `FocusVisualStyle`，日期框模板里的 `PART_Button` 同样置空（见 §4「主窗可操作性与紧凑命中」）。验证字段 `MainPrimaryAndPinSingleFocusStroke` 把输入框和这枚按钮纳入检查，Tab 路径的焦点可见判定对日期框改读 `PART_TextBox` 的边框。`App.xaml` 在主窗与悬浮窗的 `sourceBinding` 内，`MainWindow.xaml.cs` 在主窗 `sourceBinding` 内，现役基线改为 `2026-10-29-v66`（跨分支未占用的下一个编号）。BaselineGenerate `20261029T144739814-d75bc5f1`（Build `20261029T144341222-0ac9a4aa`）生成双 manifest：主窗 9 帧聚合 SHA-256 `EB6D46B876D9BDA50944B70D4C0E38CFBB0FD2AC99420E5794746EE335821444`，悬浮窗 5 帧聚合 `CA184CAF76E459D48432401E8D2925DE5F74F08BB5F7CE3575E595C9A6DEE551`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。14 帧的 PNG 与状态指纹都和 v65 逐字节一致：v65 参考帧里本来就没有画出输入框的装饰层。v65 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-31，行内按钮焦点接线重拍）：v66 之后用焦点态实拍证据核对单层描边，发现倒计时行、便签行与标签管理行的编辑 / 删除按钮由 `ActionButton`、`NoteActionButton` 在代码里创建，既没接 `FocusVisualState`，也没清掉 `FocusVisualStyle`：键盘进入时 WPF 画系统默认虚线框，模板的 `FocusRing` 不亮。Tab 路径的焦点可见判定只看 `FocusVisualStyle` 非空，因此放过了它。现在这两个函数和 `ConfigureControls` 共用 `ApplyKeyboardFocusVisual`（见 §4「主窗可操作性与紧凑命中」）；焦点可见判定只认 `MainKeyboardFocusVisual` 这一种装饰层，模板自己画焦点的控件再挂装饰层也判为不可见，`MainKeyboardPathNegativeFixtures` 补了这两种反例。`MainWindow.xaml.cs` 在主窗 `sourceBinding` 内，现役基线改为 `2026-10-31-v67`（跨分支未占用的下一个编号）。BaselineGenerate `20261031T195835389-12976f2c`（Build `20261031T195607760-f719f0c7`）生成双 manifest：主窗源码绑定聚合 SHA-256 `EB5ED9BBC5B425198C1CA457104AC9E4DE00510B333B17E9E850D1F965CD2C14`，悬浮窗 `CA184CAF76E459D48432401E8D2925DE5F74F08BB5F7CE3575E595C9A6DEE551`（绑定文件没变，与 v66 相同），`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。用 `tools/Compare-CountdownVisualBaseline.ps1` 比对，14 帧的 PNG 与状态指纹都和 v66 逐字节一致：参考帧捕获前会清掉键盘焦点，行内按钮的常态没有变。v66 保留为历史捕获，不再作为现役门禁。

当前状态（2026-10-31，其他窗口键盘焦点重拍）：v67 只修了主窗的行内按钮。基础按钮、分段、勾选与单选这些 `App.xaml` 样式原先没清 `FocusVisualStyle`，焦点环也只在逐个调用 `FocusVisualState.Attach` 的控件上点亮；悬浮窗（含便签「…」菜单与标签选择器弹层）、提醒中心、提醒规则编辑器、设置恢复与激活失败窗都没接线，按钮和勾选框显示系统默认虚线框，悬浮窗有的按钮清了装饰层却点不亮焦点环，几个窗口的滚动列表停在 Tab 上也画系统虚线框。现在这些样式自己清掉 `FocusVisualStyle`，`FocusVisualState` 改由 `App` 静态构造注册的类处理器替所有控件维护，逐个 `Attach` 与 `ApplyKeyboardFocusVisual` 都已删除；`MainKeyboardFocusVisual` 移到 `App.xaml`，挂给模板不画焦点的列表滚动区；日期框的打开日历按钮标 `HostDrawsFocus`，不再和整框边界叠成两层（见 §4「主窗可操作性与紧凑命中」）。主窗 Tab 路径、`FloatingKeyboardFocusDrawnOnce`（两个工作区与两个弹层）和 `SecondaryWindowKeyboardFocusDrawnOnce` 共用 `WindowValidationInput.KeyboardFocusDrawnOnce` 这一条判定。`App.xaml` 与 `UiControls.cs` 在主窗和悬浮窗的 `sourceBinding` 内，`MainWindow.xaml(.cs)` 在主窗、`FloatingWindow.xaml(.cs)` 在悬浮窗的 `sourceBinding` 内，现役基线改为 `2026-10-31-v68`。BaselineGenerate `20261031T223528760-ff0a0214`（Build `20261031T223230411-ea9a8ff8`）生成双 manifest：主窗源码绑定聚合 SHA-256 `183E10BDA4FC2FDFB6FB70F3FA2BFDFD92B5AE5FC1003A1768E533C5340F0F00`，悬浮窗 `64BC524647BFA45C47539B18A0C69DC66C92A58CC88F612BD54AC0891DD92D60`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。用 `tools/Compare-CountdownVisualBaseline.ps1` 比对，14 帧的 PNG 与状态指纹都和 v67 逐字节一致：参考帧捕获前会清掉键盘焦点，各控件的常态没有变。v67 保留为历史捕获，不再作为现役门禁。

当前状态（2026-11-01，快速新增滚动复位重拍）：在展开的快速新增表单里滚动后收起（点「收起」或提交成功），再点「＋ 添加便签」会回到收起前的滚动位置，表单顶部卷出视口。命令区 `FloatingNotesCommandScroller` 收起时显示的偏移归零，请求偏移却还记着；v68 重拍时悬浮窗焦点探针漏复位这个偏移，后面的探针就撞上了同一个问题。现在 `SetQuickAddExpanded` 从收起展开时先把命令区滚回顶部（见 §4「悬浮窗底部命令区」）。`FloatingQuickAddToggleScenariosPass` 新增子项 `QuickAddReopensAtTop`，「收起」和提交两条收起路径各走一遍：滚到底、收起、再展开并填入长正文，表单顶部仍要贴着命令区顶部；只加探针、未加修复时这条子项报红（run `20261101T000609859-222491fd`）。`FloatingWindow.xaml.cs` 在悬浮窗 `sourceBinding` 内，现役基线改为 `2026-11-01-v69`。BaselineGenerate `20261101T001412591-ab8c2196`（Build `20261101T001149399-e8be1531`）生成双 manifest：主窗源码绑定聚合 SHA-256 `183E10BDA4FC2FDFB6FB70F3FA2BFDFD92B5AE5FC1003A1768E533C5340F0F00`（绑定文件没变，与 v68 相同），悬浮窗 `134CC168226B7B75727E1A749A4F0F6E3C2A5B2F9CA303F0E60650B420FD268A`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。用 `tools/Compare-CountdownVisualBaseline.ps1` 比对，14 帧的 PNG 与状态指纹都和 v68 逐字节一致：参考帧不含滚动后收起再展开的状态。v68 保留为历史捕获，不再作为现役门禁。

当前状态（2026-11-08，PRD #246 列表精致化重拍）：#247 让倒计时行以名称加剩余分格为主阅读轴，截止日期与标签成辅助带，编辑与删除收成和便签行共用的次级动作（`RowEditAction` / `RowDeleteAction`），不再被跨行内容拉伸；#248 让列表空态按实际视口居中，去掉便签空态的固定最小高度与虚假滚动范围，分段无内容不再误报筛选，空态只留聚焦表单的填写引导；#249 让便签卡以正文与提醒摘要为内容列，标签在内容下方就近换行，编辑与删除停在稳定的右上动作槽（见 §4 对应各节）。`MainWindow.xaml(.cs)` 在主窗 `sourceBinding` 内，现役基线改为 `2026-11-08-v70`。BaselineGenerate `20261108T221038904-c0c7cffa`（集成 worktree 的增量构建：worktree 里启动器的干净 Build 只能成功一次）生成双 manifest：主窗源码绑定聚合 SHA-256 `1DB3247B37D80AB1DDC42EEB8E989C2980EBB81235C6DEF7FA38979100150098`，悬浮窗 `134CC168226B7B75727E1A749A4F0F6E3C2A5B2F9CA303F0E60650B420FD268A`（绑定文件没变，与 v69 相同），`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。用 `tools/Compare-CountdownVisualBaseline.ps1` 比对，主窗 9 帧的 PNG 都有变化、状态指纹全部一致：`main-day-countdowns-empty`（2248 px）与 `main-day-notes-empty`（10416 px）来自空态填写引导，`main-day-countdowns-representative`（77732 px）与 `-stress`（105378 px）来自倒计时行重排，`main-day-notes-representative`、`-edit`、`-filter-open`（各 102034 px）、`-stress`（21186 px）与 `-selected`（71610 px）来自便签卡重排；悬浮窗 5 帧的 PNG 与状态指纹都和 v69 逐字节一致。v69 保留为历史捕获，不再作为现役门禁。

当前状态（2026-11-09，#250 共享表面圆角归并重拍）：#250 把区块表面、条目卡、输入与按钮、芯片的圆角归并到 §13.3 既有 token（逐项见 §13.3「#250」段），管理窗口倒计时条目卡 13 → `RadiusCard` 8、标签芯片 7 与置顶开关 6、便签完成勾选 4 → `RadiusChip` 5、主行动按钮焦点环与表面 12/10 → `RadiusControl` 9、页签容器 10 → 9、筛选浮层 9 → `RadiusOverlay` 12，悬浮窗次倒计时行底 6 → `RadiusCard` 8；提醒中心、规则编辑器与共享弹层的同版实拍见 `docs/evidence/clock-countdown-issue-250-surfaces/`。`MainWindow.xaml(.cs)` 与 `UiControls.cs` 在主窗 `sourceBinding` 内，`FloatingWindow.Countdowns.cs`、`FloatingWindow.Notes.cs` 与 `UiControls.cs` 在悬浮窗 `sourceBinding` 内，现役基线改为 `2026-11-09-v71`。BaselineGenerate `20261109T002658009-011560e7`（worktree 的增量构建：worktree 里启动器的干净 Build 只能成功一次）生成双 manifest：主窗源码绑定聚合 SHA-256 `28C0F5AB59ACBB0C100D35393AD10CDB2691EB49F20A9058FC5A95F789EC5F53`，悬浮窗 `97AE624AD7C102083B0157D6BEC8FDA65FFB36B830B3CFB0F58E7072F6DC5812`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。用 `tools/Compare-CountdownVisualBaseline.ps1` 比对，主窗 9 帧的 PNG 都有变化、状态指纹全部一致，差异只落在圆角处：各帧共有的置顶开关、页签容器与主行动按钮四角（`main-day-countdowns-empty` 275 px、`main-day-notes-empty` 282 px），倒计时条目卡四角与标签芯片（`main-day-countdowns-representative` 1321 px、`-stress` 1437 px），便签完成勾选与标签芯片（`main-day-notes-representative` 598 px、`-stress` 532 px、`-edit` 596 px、`-selected` 595 px），另加筛选浮层四角（`-filter-open` 594 px）；悬浮窗 `floating-countdowns-day`（61 px）与 `floating-workday-complete-day`（64 px）只在次倒计时行底四角变化，其余 3 帧与 v70 逐字节一致。v70 保留为历史捕获，不再作为现役门禁。

当前状态（2026-11-09，#251 工作台密度与滚动上下文重拍）：管理窗口回收编辑卡、消息行与区块空白，便签状态分段与搜索并入固定列表工具条，空态继续按视口居中；悬浮窗只在实际仍有内容的一侧对正文呈现器施加 18 DIP 渐隐，正文内部不变，滚动条、命令区、菜单和玩偶不受遮罩。现役基线改为 `2026-11-09-v72`。BaselineGenerate `20261109T153328802-e84f216d`（当前 worktree 增量构建）生成双 manifest：主窗源码绑定聚合 SHA-256 `8BD3B32B8A28DAD0621DC8078651239A0D72F0F29D238806241A503DAE409A8A`，悬浮窗 `6283EB7D0913B3248E76FDFEF81067883A66FA278DC991DEC0AEE96C6A47EB5F`，`executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。与 v71 比较，14 帧状态指纹全部一致；主窗 9 帧因表单和列表重排产生预期像素变化，悬浮窗两个倒计时帧逐字节一致，便签顶部、底部与搜索展开三帧的主要差异在对应渐隐边缘。逐行核对发现边缘带以外仅正文呈现器左界 x=59 的单列边界像素变化，内部文字像素不变；没有整卡淡化或正文可读性回归。v71 保留为历史捕获，不再作为现役门禁；新基线的独立回归与 #253 集成候选一起完成后再判定本批验收。

当前状态（2026-11-09，#253 界面精致化最终集成重拍）：倒计时选项与便签日期组的箭头共用 100ms 指针旋转，键盘、程序移交与减弱动画即时；提醒中心的完整「（北京时间）」标记换到下一行，常规按钮仍按 `RadiusControl` 9 DIP，仅既定胶囊角色使用全圆角。集成分支 `feat/246-ui-polish` 在 `fb1b1477` 加本轮本地补丁上构建；BaselineGenerate `20261109T164950804-1444e87e` 退出 0，现役基线为 `2026-11-09-v73`。主窗源码绑定聚合 SHA-256 `995B983AA95E33CB09CD8FB1BC1EDF6C23C85E7E09AC32BF070E4FFB22DA25C4`，悬浮窗 `9C7EE58067BEF08B9659C59716BDD573D5A2393310862802443625E8052DA387`，双 manifest 的 `executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，同候选 DLL SHA-256 `F4A68D157E7B551A92DE155ABEB0AD2082A2BB0A9D4268569D7F0361FC43F25D`。v72→v73 的 14 帧 PNG 与状态指纹全部逐字节一致，源码变化仅为主窗展开接线与共享动效实现，静止布局保持不变；次级窗口的时区换行另由同版实拍与 `ReminderCenterEntryVisualIdentity` 验证。首次生成因同一次底部锚定采样的两个报告字段失败而未接受；增加只读位置诊断后，SourceValidation `20261109T164139801-40a49756` 与本次 EXE 生成均通过，各采样点底部间距为 12 DIP，未修改定位行为或放宽容差；首次失败和半成品保留，根因不冒称已证实。独立完整回归与双轴评审仍须通过后才判定本批完成。

最终状态（2026-11-09，#253 评审修复后的 v74）：活动旋转在系统关闭动画通知、自然完成和卸载时统一清除时钟与订阅，补齐键盘先操作、Space/Enter 与稳定分钟刷新。GeometryPreflight `20261109T200227494-99daeb7d` 的临时断开通知负例仅此一项报红（8/9），恢复修复后最终候选 `20261109T200810855-0eb4f81e` 为 9/9。BaselineGenerate `20261109T200515625-1e237c47` 退出 0；主窗源码绑定聚合 SHA-256 `6CD667E9A9A51D200EE29A63867D023A7C6DBF0691E8F6AD162C34D571169795`，悬浮窗 `E7EA58B328F7CB11667B250CFCC212F06B3DBD7948854358C1BDB939AC63AE5F`，候选 DLL `1EF81F42A561C9BC39FC7C7DC71F019BD13B61394E4DD784E30D2FB96783A0C2`，双 manifest 的 EXE 哈希保持 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。v73→v74 的 14 帧 PNG 和状态指纹全部逐字节一致；新候选重新捕获的 41 张跨窗口实拍也与已逐张人工复核的 v73 帧逐字节一致，来源和当前源码逐项绑定见 `docs/evidence/clock-countdown-issue-253-final-surfaces/final-source-binding.json`。本版仍须按下述独立回归门验收，不以基线生成或截图代替完整行为检查。

最终校准（2026-11-09，#251/#253 的 v75）：第一次完整回归 `20261109T200944350-81e3048a` 的 Core 通过，CSharp 捕获到 #237 单边框探针仍用旧坐标。#251 已将折叠标题前的 10 DIP 空白收回；独立逐像素核对 v71/v74 的 x=200 扫描线，所有 RGB 行与全部边线整体上移 10 DIP 后完全一致。只将倒计时扫描从 `[338,391]` 校准为 `[328,381]`、标签隔离同步上移并更新 CSharp 的精确序列；便签坐标、通道差阈值 30、完整边线、装饰带与三个负例均保持。没有改产品像素或放宽检测。BaselineGenerate `20261109T203340606-a12d0d4a` 生成 v75，`MainDaySingleBorderGate` 与负例隔离门均为 true；14 参考 PNG、状态指纹、22/27 项源码聚合及 41 张跨窗实拍均与 v74 一致。候选 DLL 为 `FC68217948ACE2FA85E30FC4ED0A3A55DD964A130F4D242B2E9DDAE534A4031C`；当前来源记录在 `docs/evidence/clock-countdown-issue-253-final-surfaces/final-source-binding.json`，旧 v74 来源另存 `source-binding-v74.json`。随后同候选完整回归 `20261109T203840236-4ac76637` 的 Core、CSharp、Ui、SourceValidation、InstallValidate、ValidationHarness 与 Tooling 全部退出 0，独立 GeometryPreflight 为 9/9；正式受管全量 Clean + R2R 构建 `20261109T213159664-abb33ca5` 也退出 0，重建 EXE、DLL、核心 DLL、发布清单与验证程序五项均和已验收候选逐字节相同。本批 #246 界面精致化的本机实现与验收已完成。逐票记录、独立行为事实和正式回执见 `docs/evidence/clock-countdown-issue-253-final-surfaces/README.md`；未执行 commit、push、发布、部署或远端关票。

焦点策略深化（2026-11-10，#255，v76）：输入来源、模板/宿主绘制归属、装饰层资格与单层描边统一到 `KeyboardFocusPolicy`；双窗源码绑定新增该模块，主窗继续绑定 `MainWindow.xaml.cs`，两窗继续绑定 `UiControls.cs`，没有移除原绑定。官方 BaselineGenerate `20261110T214726441-37beebac` 退出 0；主窗源码聚合 SHA-256 `80A8897A032BA5951D83D4B6F809E8EF1A4350C9952625B90690E49F76E91880`，悬浮窗 `F0D2EF6CBAC2F7809111D0BC1DE4986D53D66003010D605B78DE63C97530754C`。与 v75 比较，全部 14 帧 PNG 与状态指纹逐字节一致，EXE 哈希仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。21 个直接策略检查、管理窗完整 Tab 路径、悬浮窗与次级窗口单层描边事实均为 true；实拍保留独立核对，不以规则夹具替代渲染验收。窗口几何、真实 DIP、字号底线与 2px 焦点环均未调整。

双窗 fixture 与完成补位补证（2026-11-11，#256/#243 R1，v77）：完整双窗 fixture 接管临时设置、workspace、日历、诊断、离屏显示和有界清理；七个同生命周期场景保留各自动作与断言。真实 RED 显示管理窗新卡自身位移为 0、日期组祖先使累计位移达到 121.32 DIP；`NoteCompletionExit` 仅给无旧身份的新条目加入同钟反向抵消，首帧、真实中间帧、自然终态和主动中断均验证累计位移为 0、既存卡或组仍补位且原 Transform 恢复。合并 #255/v76 后，官方 Build `20261111T003206301-eb5cf4b9` 与独立 BaselineGenerate `20261111T003530054-5f3b0e5b` 均退出 0。v77 主窗源码绑定聚合 SHA-256 `7E932E81ECF69C1639466C8A5BCDAFC33370DAD266228F6DB30DFC9906CF9410`，悬浮窗 `815BD8D9044BD44816A78B5200DCB13BC0A963A75749861565248787A77B3F88`，相对 v76 的绑定文件变化都仅为 `src/MinminCountdown/NoteCompletionExit.cs`；14 张参考 PNG 和状态指纹全部逐字节一致，EXE 哈希仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。候选 DLL SHA-256 为 `3C5856A22F912710D07769D1526EA6AB40F65983CC6FB2BF3D19EA936CAAEE3A`，独立 GeometryPreflight `20261111T004230547-c285feae` 退出 0；独立回归的七个必需阶段现均有退出 0 的回执；首次组合中的 Harness 首帧时钟断言错配经受控 RED 证明后，仅改为既有快照断言并补验失败/取消/跳过阶段，产品 DLL 与本基线不变。没有将首次失败轮改记为通过，也不以生成或静态帧一致替代行为验收。范围、未迁移生命周期、完整覆盖账与可复核回执见 [本票证据](docs/evidence/clock-countdown-issue-256/README.md)；父级合并后的集成门禁另行执行。

行内动作契约深化（2026-11-11，#257，v78）：倒计时、便签、标签与提醒规则的目标动作统一由现有 `UiControls.cs` 中的 `InlineActionButton` 构造，Content、Name/HelpText、表面样式、危险语义、焦点资格与 ToolTip 不再由调用方分别补齐；主行 53×33/4 DIP、标签 65×39/7 DIP、规则 MinWidth 58/6 DIP 及既有铅笔、垃圾桶、Delete 提示均保留。官方 BaselineGenerate `20261111T083857440-1c181a59` 退出 0；主窗源码绑定聚合 SHA-256 `1FA92C596B2262F3A9613A6496838E18E64E384E5352381098ED6758ECEE463C`，悬浮窗 `4D574BABAC0D501E1307B982BA8D79CB41D1EC7C69E6ED3B1A2F9F0DDDC36239`，双 manifest 的 EXE 哈希仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`。v77→v78 的 14 张参考 PNG 与状态指纹全部逐字节一致；绑定变化仅为主窗 `MainWindow.xaml.cs` 与两窗 `UiControls.cs`。生成后新增的真实标签窗口探针只改未绑定验证源码，生产 sourceBinding 不变。行为、真实交互、实拍和运行回执见 [本票证据](docs/evidence/clock-countdown-issue-257/README.md)；不以构造夹具或静态帧一致替代交互验收。

程序目录资源重拍（2026-11-14，#275，v79）：#275 让构建把随包节假日数据与应用图标复制进 `app\`（`MinminCountdown.csproj` 新增对应构建资产），`HolidayCalendar` 改从程序目录读取随包年份、缓存仍写安装根。`MinminCountdown.csproj` 在两窗源码绑定内，`HolidayCalendar.cs` 只在悬浮窗绑定内，v78 因此只剩 `SourceHashesMatch` 失配（CSharp 以 75 延后），14 帧实拍与 v78 零像素差。官方 Build `20261114T094833876-dabd4814`（Clean + R2R）与独立 BaselineGenerate `20261114T095041355-350b5f3b` 均退出 0，负载预检正常放行、未跳过；v79 主窗源码绑定聚合 SHA-256 `B7974DA410A3260DCA5B43BBA2B74C8525F6FD3B5F655FF6421B2D004C36E151`，悬浮窗 `0C4B72CBC5D8B79C904717AF66669461B1B858C6856F45BD7F50361543DE2283`；相对 v78 的绑定文件变化主窗仅 `src/MinminCountdown/MinminCountdown.csproj`，悬浮窗为该文件与 `src/MinminCountdown/HolidayCalendar.cs`。14 张参考 PNG 与状态指纹全部逐字节一致，EXE 哈希仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，候选 DLL SHA-256 为 `AD86CD9433B590251120615F28D099C52274590A919E46A79ACA16D56B609A6D`。生成器按 #268 移除了 v78 目录；独立 CSharp 复验 `20261114T095237972-0e664134` 退出 0，日志中悬浮窗 DPI 为 144。比对与回执见 [本票证据](docs/evidence/clock-countdown-issue-275/README.md)；不以生成或静态帧一致替代 #275 的行为验收。

PRD #296 统一重拍（2026-11-21，#327，v80）：合并六项可见外观改动（#304 管理窗对齐/标题装饰置于标题后/便签对称留白/空态常态可点按钮、#305 四类弹层边界加强至 `ControlBorderBrush` 与筛选匹配方式仅 ≥2 标签显示、#306 共享滚动条静止 4 DIP 变细、#307 25 份冻结共享图标几何去重与四处文本字形矢量化、#312 六处日期框单框化、#317 下班收尾期间悬浮底栏改显鼓励语）以及同集成分支 `integration/prd-296` 上其余改到源码绑定文件的功能与收口提交（#298/#302/#303/#308/#310/#311/#313/#314/#315/#316/#318/#319/#325/#326/#328/#329/#331/#333），统一分配未使用编号 `2026-11-21-v80`（跨分支已用最大号为 v79，上游 `origin/main` 仍为 `73ad5f4`）。官方 Clean + R2R Build `20261121T170542978-fb9c1ad5` 与独立 BaselineGenerate `20261121T170716659-2c125d2c` 均退出 0；v80 主窗源码绑定聚合 SHA-256 `16C8844D75F22BB5F97DA7C20276E72097D333B71302119D033A493D62B1474B`（11 份绑定文件更新），悬浮窗 `0AE50B3DD6E5AD427B9C36B2A28CE880954BB6BCD472C4302CA96AA020E07659`（15 份绑定文件更新），双 manifest `executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，候选 DLL SHA-256 `74272D226EAFAB3951D34CA862A1FEA3AE8A759B7904945C2726851FDC812A76`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-14-v79 -To 2026-11-21-v80` 逐帧核对，全部 14 帧状态指纹与 v79 一致：悬浮窗 2 帧（`floating-countdowns-day`、`long-notes-day-bottom`）与 v79 逐字节一致，变化 3 帧分别归因于 #317（`floating-workday-complete-day` 1000 px，底部金额改鼓励语）与 #307（`long-notes-day-top`、`notes-search-expanded-day` 各 34 px，便签 `…` 矢量化）；主窗 9 帧均归因于五项主窗视觉票——`main-day-countdowns-empty`（16990 px：#304 命令栏对齐与空态可点按钮 + #312 单框截止日期 + #307 添加加号矢量）、`main-day-countdowns-representative`（10025 px：#304 + #312 + #307）、`main-day-countdowns-stress`（13391 px：#304 + #306 静止 4 DIP 细滚动条 + #312 + #307）、`main-day-notes-empty`（36848 px：#304 标题固定左缘/命令栏对齐/便签对称留白/空态可点按钮 + #312 单框便签日期 + #307）、`main-day-notes-representative`（35525 px：#304 + #306 + #312 + #307）、`main-day-notes-stress`（34371 px：#304 + #306 + #312 + #307）、`main-day-notes-edit`（35887 px：#304 含编辑态取消按钮内边距 + #306 + #312 + #307）、`main-day-notes-filter-open`（89730 px：#304 + #305 筛选弹层 `ControlBorderBrush` 边界/无标签并组/匹配方式折叠 + #306 + #312 含筛选日期框 + #307）、`main-day-notes-selected`（34741 px：#304 + #306 + #312 + #307）。生成器按 #268 自动移除 v79 目录，随后经独立 CSharp 与 CleanR2R 全绿门禁复验。

悬浮窗便签方案 B 上缘单行日期重拍（2026-11-21，#335，v81）：按用户在 #334 选定的方案 B 实现悬浮窗便签正文列加宽——移除右侧 `48 DIP` 日期列，在不变的 `520 × 390` 外壳、玩偶锚点、`x ≤ 396` 安全区和 `319 DIP` 卡宽内改为 `36 / 245 / 36` 三列布局（正文可用宽由 `189 DIP` 拓宽至 `237 DIP`），日期改在正文列上缘以 `18 DIP` 高、`RadiusChip`（5 DIP）圆角、与正文静止间距 `4 DIP` 的单行 pastel 条展示（`M 月 d 日 · 周X` / `无日期`），长卡顶部滚出视口时在可见条带内粘性置顶（按实际布局偏移对齐顶缘、日间边界同 pastel 底色、系统对比度映射 `ControlBorderBrush`）。分配未使用编号 `2026-11-21-v81`（当前 worktree 增量构建 `20261121T183557875-c8d618c8` + 独立 BaselineGenerate `20261121T183724423-c2758d1f` 均退出 0）；主窗源码绑定聚合 SHA-256 保持 `16C8844D75F22BB5F97DA7C20276E72097D333B71302119D033A493D62B1474B`（无绑定文件变化），悬浮窗聚合更新为 `58BEF982369803933EE97E087E4E57BECB9A6A255F4390DF8A8EABBAB4D73AAE`（仅改动 `src/MinminCountdown/FloatingWindow.Notes.cs`），双 manifest `executable.sha256` 均为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，候选 DLL SHA-256 `A916C574C7F5A26F22111065026A371A78D79121AF5B570408ADE43B131D9CA9`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-21-v80 -To 2026-11-21-v81` 核对，主窗全部 9 帧及悬浮窗 2 帧倒计时（`floating-countdowns-day`、`floating-workday-complete-day`）与 v80 逐字节及状态指纹完全一致；仅悬浮窗 3 帧便签发生变化且全部落在 `x 61–395` 正文安全区内——`long-notes-day-top`（17125 px，y 149–273）、`long-notes-day-bottom`（9716 px，y 135–258，粘性置顶绿色日期条贴合视口上缘无文字渗漏）、`notes-search-expanded-day`（11860 px，y 184–273）。独立窗口验证新增 `FloatingNoteBodyWidthOptionBGeometryAndDateStrip` 与 `FloatingNoteBodyWidthOptionBScrollSearchTagsAndSticky` 两条事实覆盖 3 列几何、5 标签绑定、搜索展开、滚动提示、粘性置顶、高对比度与命中回归。生成器按 #268 自动移除 v80 目录，随后经独立全套验证复核。

PRD #296 Step 7 代码评审修复零像素差重拍（2026-11-21，v82）：因修复 #319 便签菜单退出中途重开保护（`FloatingWindow.Notes.cs`）、#306 滚动条动画完成注销 `ApplicationTheme.PaletteChanged`（`MotionBehavior.cs`）与编码标准焦点/注释清理（`MainWindow.xaml.cs`、`FloatingWindow.Countdowns.cs`）触及双窗源码绑定，分配未使用编号 `2026-11-21-v82`（增量构建 `20261121T201203664-f9fa07d5` + 独立 BaselineGenerate `20261121T201343175-f0d8fc69` 均退出 0）；主窗聚合 SHA-256 更新为 `E86BD4E9587FB8B9556415468F9A5CC22A29C4E6C2D2496D98110EE2B55B087E`，悬浮窗聚合更新为 `3097D5354900928D07A374AFA5A310C5A3334BC28468DB646345FD93CAC4C07A`，双 manifest `executable.sha256` 仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，候选 DLL SHA-256 `F67F60BF4131D3EF04402B31D5016C321A0A9D2E7B474D25EBAD85F21DBA6E42`；经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-21-v81 -To 2026-11-21-v82` 核对，主窗 9 帧与悬浮窗 5 帧共 14/14 帧 PNG 与状态指纹全部与 v81 逐字节一致（零像素漂移），生成器按 #268 自动移除 v81 目录。

悬浮窗便签上缘日期条 `UiFontFamily` 显式绑定零像素差重拍（2026-11-21，#335 CI 修复，v83）：GitHub Actions 英文 Windows 运行器在 CI run `44912116192` 暴露 `#335` 新建的上缘单行日期条 `TextBlock`（`FloatingWindow.Notes.cs`）未显式绑定 `UiFontFamily`，在中文系统偶然继承 `Microsoft YaHei UI` 而英文系统回落 `Segoe UI`，触发 `FloatingDateStampTypographyMatches` 失败；现为日期条显式绑定 `(FontFamily)FindResource("UiFontFamily")` 并将验证探针 `StampTypographyMatches` 收紧为逐字符串严格匹配 `UiFontFamily`，分配未使用编号 `2026-11-21-v83`（官方 Clean + R2R Build `20261121T222054960-a12ff869` + 独立 BaselineGenerate `20261121T222254411-393a12f6` 均退出 0）；主窗聚合 SHA-256 保持 `E86BD4E9587FB8B9556415468F9A5CC22A29C4E6C2D2496D98110EE2B55B087E`（无绑定文件变化），悬浮窗聚合更新为 `104D3432816BA5DA584D6386F4F6644C93A4E2AC502B5173842FF73A7D1C3898`（仅改动 `src/MinminCountdown/FloatingWindow.Notes.cs`），双 manifest `executable.sha256` 仍为 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5`，候选 DLL SHA-256 `3BD533D630594A5B1EF72F03D54CC7DA8EDA250A7891C0C738BBC16B427CEE1D`；经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-21-v82 -To 2026-11-21-v83` 核对，主窗 9 帧与悬浮窗 5 帧共 14/14 帧 PNG 与状态指纹全部与 v82 逐字节一致（零像素漂移），生成器按 #268 自动移除 v82 目录。

.NET 10.0.404 / Runtime 10.0.15 安全补丁 apphost 重签（2026-11-22，#299，v84）：SDK 钉值由 `10.0.302`（Runtime `10.0.10`）升级至微软 2026-11-10 安全更新 `10.0.404`（Runtime `10.0.15`）；未改任何视觉绑定源码。升级后先用 Clean + R2R `10.0.15` 产物直接对照现役 `v83` 运行 CSharp（`20261122T002438359-087cff9b`，实测 144 DPI / 150% 缩放）：主窗 9/9 与悬浮窗 5/5 全部像素均为 `max=0/mae=0/rmse=0/changed=0`（运行时零栅格化差异），`SourceHashesMatch` 与 `StateFingerprintsMatch` 均通过，仅自包含 apphost `app/MinminCountdown.exe` SHA-256 由 `FE8A141A1F896F9CB3ACC814BB5A13628A9691830D8F4235952E28C0E4086EF5` 更新为 `B3167E3D257CEB7CDBA57C174A2A22D5954B036C4119F2C97D86DC638F6B4DDD` 触发 `ExecutableHashMatches` 延后（退出 75）。据此分配未使用编号 `2026-11-22-v84`（增量构建 `20261122T003329074-08aa8010` + 独立 BaselineGenerate `20261122T003456508-4198beb3` 均退出 0）；主窗源码绑定聚合 SHA-256 保持 `E86BD4E9587FB8B9556415468F9A5CC22A29C4E6C2D2496D98110EE2B55B087E`，悬浮窗保持 `104D3432816BA5DA584D6386F4F6644C93A4E2AC502B5173842FF73A7D1C3898`（双窗绑定文件零变化），双 manifest `executable.sha256` 更新为 `B3167E3D257CEB7CDBA57C174A2A22D5954B036C4119F2C97D86DC638F6B4DDD`，候选 DLL SHA-256 `937F3F2A195505B094503F6CBC34F9532637DE1C2D4AC0E0924482FB27AB27BB`；经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-21-v83 -To 2026-11-22-v84` 核对，主窗 9 帧与悬浮窗 5 帧共 14/14 帧 PNG 与状态指纹全部与 v83 逐字节一致（零像素漂移），生成器按 #268 自动移除 v83 目录。

全窗口子类 `UiFontFamily` 显式绑定零像素差重拍（2026-11-22，PRD #296 复盘加固，v85）：WPF 隐式 `<Style TargetType="{x:Type Window}">` 不会应用到 `Window` 子类，现为 `MainWindow.xaml`、`FloatingWindow.xaml`、`ReminderCenterWindow` 与 `ReminderRulesEditorWindow` 补齐显式 `UiFontFamily` 绑定（6 个窗口子类全覆盖），并在 `Tooling` 新增 `xaml:window-uifont-family` 静态守卫、在 `GeometryPreflight` 新增 `WindowUiFontFamily` 运行时检查（10/10）。分配未使用编号 `2026-11-22-v85`（增量构建 `20261122T113047662-b00bebc0` + 独立 BaselineGenerate `20261122T113159534-56970679` 均退出 0）；主窗源码绑定聚合 SHA-256 更新为 `DD971ED82A72BF16F2AA2BDC8F8A617F66532D2E9D0A57A0EE248E24307EECDE`（仅改动 `src/MinminCountdown/MainWindow.xaml`），悬浮窗聚合更新为 `0A99A4A9215B6D4FF1C46A8B0F097FEF4B0EB08275D9AE1BAD9D2EFC5865C783`（仅改动 `src/MinminCountdown/FloatingWindow.xaml`），双 manifest `executable.sha256` 保持 `B3167E3D257CEB7CDBA57C174A2A22D5954B036C4119F2C97D86DC638F6B4DDD`，候选 DLL SHA-256 `CA7D00BB2B815613975B886A43B96ABEF95168CDDE5266B4E5AC76A45B700888`；经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-22-v84 -To 2026-11-22-v85` 核对，主窗 9 帧与悬浮窗 5 帧共 14/14 帧 PNG 与状态指纹全部与 v84 逐字节一致（零像素漂移），生成器按 #268 自动移除 v84 目录。

历史状态（2026-11-23，PRD #336 滑动胶囊设计合同与双窗基线收口，v86）：#337/#338 已把管理窗口两处并排分段改为对称暖边槽与底层滑动全圆角胶囊，本票只同步合同、重拍与收口。`Set-CountdownBaselineVersion -WhatIf` 核对 Git 历史及全部 worktree 后分配未使用编号 `2026-11-23-v86`；29 项 `IntegrityHashes` 全部一致、未产生契约 diff。fresh worktree 首次官方 Clean + R2R Build `20261123T155821807-c4774d9f` 退出 0，候选 DLL SHA-256 `5267DF171B621FA17374A1FA3FA72FDC70E1B3E2F56A27B94ADABBD4B2DCFE37`；独立 BaselineGenerate 首次被 GPU 3D 100% 负载预检拒绝，未停止进程，按启动器支持使用 `-SkipLoadPreflight` 后以 `20261123T155943755-e0ae9b76` 退出 0。主窗源码绑定聚合为 `B50BDC68F369FEE65E1D4604F67EBB3A3844FD4A627A6C4A97284184BCCC4967`（仅 `MainWindow.xaml`、`MainWindow.xaml.cs`、`SegmentIndicator.cs` 变化），悬浮窗聚合保持 `0A99A4A9215B6D4FF1C46A8B0F097FEF4B0EB08275D9AE1BAD9D2EFC5865C783`，双 manifest EXE 哈希保持 `B3167E3D257CEB7CDBA57C174A2A22D5954B036C4119F2C97D86DC638F6B4DDD`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-22-v85 -To 2026-11-23-v86` 逐帧核对，14/14 帧状态指纹一致：倒计时 3 帧各 1866 px、便签 6 帧分别 11215/11202/11198/10629/11202/11202 px，差异只落在工作区页签带和便签工具条带；旧 3 DIP 直角底条消失，装饰带与工具条外列表区域零像素漂移，搜索在同一 42 DIP 工具条内按 #338 与新状态槽中线重对齐。悬浮窗 5 帧 PNG 与状态指纹全部和 v85 逐字节一致。生成器按 #268 移除 v85 目录；独立 CSharp `20261123T161005265-4f2144af` 与 Tooling `20261123T162216319-9222224b` 退出 0；ValidationHarness 两轮均因真实采样饥饿退出 1，未记为通过；同版常态、Tab 焦点证据、失败诊断及逐帧来源绑定见 [本票证据](docs/evidence/clock-countdown-issue-339-sliding-pill-baseline/README.md)。

历史状态（2026-11-23，PRD #336 双轴评审修复零像素差重拍，v87）：动态计数探针改为变更前订阅 `CompositionTarget.Rendering`，覆盖新增、完成、撤销、筛选及 0/9/113 的 Width/兄弟 X 首帧；reduced pointer 改为在关闭 `ClientAreaAnimation` 时同步写入目标几何，`PopupValidationContract` 与真实管理窗口都断言点击后的首个真实 Rendering 帧无 Width/Translate 时钟。共享探针只归并层序/自动化树/真实命中、hover 与高对比往返的同形判定；`SegmentIndicator` 以单一 `IAnimatable` 动画入口保持清钟、基础终值与 `SnapshotAndReplace` 行为。`Set-CountdownBaselineVersion -WhatIf` 核对已用最大编号 v86 后分配 `2026-11-23-v87`，29 项 `IntegrityHashes` 全部一致、未产生契约 diff。首次 Build 请求 `20261123T180041649-e9399376` 在清理前因增量产物未登记 capability root 而拒绝；未改外部 policy、未删除产物，将 11 个增量目录完整移至 `D:/agents/tmp/prd-336-review-incremental-before-v87-build` 后 `-RequireClean` 预检通过，本 worktree 首次实际官方 Clean + R2R Build `20261123T180304487-c92512a5` 退出 0，候选 DLL SHA-256 `7626A4AA461DD9404C7768EBE84666F2C4000061A9926759DAB816E7F0E459C0`。BaselineGenerate 首次被 CPU 83% / GPU 3D 100% 负载预检拒绝，未停止进程，按启动器支持使用 `-SkipLoadPreflight` 后以 `20261123T180529795-8f3d1620` 退出 0。主窗源码绑定聚合为 `B7B2D6062221D57CA736831026E466AEC698F74E7CC1D02863621874F8728ADC`（仅 `SegmentIndicator.cs` 变化），悬浮窗聚合保持 `0A99A4A9215B6D4FF1C46A8B0F097FEF4B0EB08275D9AE1BAD9D2EFC5865C783`，双 manifest EXE 哈希保持 `B3167E3D257CEB7CDBA57C174A2A22D5954B036C4119F2C97D86DC638F6B4DDD`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-23-v86 -To 2026-11-23-v87` 逐帧核对，主窗 9/9 与悬浮窗 5/5 共 14/14 帧 PNG 和状态指纹全部与 v86 逐字节一致，零像素漂移。独立 CSharp `20261123T180801636-85b83577`、ValidationHarness `20261123T181555625-555989c1` 与 Tooling `20261123T182415487-7eecd535` 均退出 0，四个 `segment-pill` / `segment-pill-immediate` 场景全部通过；v86 历史证据保留，本轮红绿对照、运行回执和比对见 [评审修复证据](docs/evidence/clock-countdown-issue-339-review-fixes/README.md)。生成器按 #268 移除 v86 目录；最终五阶段 Closeout 仍由 orchestrator 在最终提交的新 fresh gate 执行。

中间状态（2026-11-25，#258 US34–US41 验证程序集抽取，v89）：首次抽取重拍的 Build `20261125T090402619-fe693f5f` 与 BaselineGenerate `20261125T090549693-681319b4` 均退出 0，v87→v89 的 14/14 PNG 与状态指纹逐字节一致。后续发布证据门发现 `MainWindow.xaml.cs` 的工作树 CRLF 与 Git blob LF 不同，manifest 源哈希不能作为可发布身份；v89 因此只是未接受的中间证据，不是最终基线。

历史状态（2026-11-25，#258 US34–US41 行为审查修复零像素差重拍，v91）：独立 runner 的最外层异常边界覆盖初始化、快照、报告和恢复 finally；logger 建立后注册 Dispatcher/AppDomain/TaskScheduler 异常处理器；错误行清理由与生产一致的 `UiAccessibility.Announce` 回调折叠并清 HelpText；产品防回流审计递归覆盖嵌套源码且排除 bin/obj。官方 IncrementalBuild `20261125T114645729-0a2c085f` 退出 0（97 秒），独立 BaselineGenerate `20261125T114835946-e96a7e74` 退出 0（116 秒）并严格自检。主窗源码绑定聚合 SHA-256 保持 `2C6E221BD35FD31B743CAD20DFE0CF930FBF012F550571746295509A98044273`，悬浮窗保持 `949E3C9B446018628E632AC2017C55EC8DBD0946A9E0144BD3A4A630AEDF28E9`；双 manifest `executable.sha256` 均为实际 runner apphost `B7350BCEDD3392381C08EBCFBE23B9EA605CDB5D8665403E3511BC29C5E01F95`。`Compare-CountdownVisualBaseline -From 2026-11-25-v90 -To 2026-11-25-v91` 从提交 `ac7d892` 读取旧证据，证明主窗 9/9、悬浮窗 5/5 共 14/14 帧 PNG 与状态指纹全部逐字节一致，双窗绑定文件均无变化。既有像素/alpha/ROI 阈值未改，生成器按 #268 移除旧工作树目录。

中间状态（2026-11-25，retro 窗口事实进度日志，v92）：第一次生成在 Windows 100% / 96 DPI 下进行，和现役 150% 口径不符；与 v91 比对出现文本抗锯齿及滚动范围差异，未接受。双目录移至 `D:/agents/run-evidence/clock-countdown-retro-20261125/unaccepted-v92-96dpi/`，不作为当前或历史已通过基线。

历史状态（2026-11-25，retro 窗口事实进度日志零像素差重拍，v93；当时为 59 条事实）：独立 runner 在 opt-in `MINMIN_WINDOW_VERIFICATION_PROGRESS` 下按事实记录 `START/END/ERROR`，官方 CSharp 自动保存并核对全部 59 条事实的进度顺序。用户恢复 150% 后，官方 IncrementalBuild `20261125T174420622-8c9e6000` 退出 0（109 秒），独立 BaselineGenerate `20261125T174620206-f347c7b0` 退出 0（121 秒）并严格自检。主窗源码绑定聚合 SHA-256 保持 `2C6E221BD35FD31B743CAD20DFE0CF930FBF012F550571746295509A98044273`，悬浮窗保持 `949E3C9B446018628E632AC2017C55EC8DBD0946A9E0144BD3A4A630AEDF28E9`；双 manifest runner EXE 为 `FDD3F6C8A6A20E4E21D44CB8AC77CA1A669AED86315FC9E8F9F946BE236F4A2A`。以固定提交 `8a13feb` 的 v91 为旧版比较，主窗 9/9、悬浮窗 5/5 共 14/14 PNG 与状态指纹逐字节一致；既有阈值未改，v92 未混入比较链。v93 代码快照 `7b7d736` 的 Tooling `20261125T225631149-efd5f8e2` 退出 0（105 秒），完整 CSharp `20261125T235155806-1b774520` 退出 0（480 秒），进度日志为 59 START / 59 END、0 ERROR。

历史状态（2026-11-29，#369 / Spec #356 收口，v94）：当时统一现役版本经官方 `Set-CountdownBaselineVersion.ps1` 只递增一次到 **2026-11-29-v94**。CleanR2R Build `20261129T131454069-8f600bb3` 退出 0；BaselineGenerate `20261129T132027244-22d4876f` 在 150% / 144 DPI 下退出 0，严格生成后自检通过，产出主窗 9 帧、悬浮窗 5 帧及双 manifest。主窗 `sourceBinding.aggregateSha256` 为 `A33AB17228C3B1E8C1366E55DAFB46AED2F62468078DCC17251ACED8386D8676`，悬浮窗为 `FCF8EA82D8828A9F3982F5AA39F96BDCDEE5CA008CFBA4122F03878FD9C7266B`；双 manifest 绑定同一实际 runner EXE `CA9E0A1BF81F625ED97551DFBE925C353ACEA831EFE0A6CE595A9A204F8759E2`，manifest 文件 SHA-256 分别为 `0514F73EF49CC76E1D704FC54AFADE768FF8F61371473036C4BAE08D007CBEF1`、`6DE2C76B1276DA024B86B3B5F2689B5D00FD9709F243793411E98339A6D7195C`。官方 `Compare-CountdownVisualBaseline.ps1 -From 2026-11-25-v93 -To 2026-11-29-v94 -FromCommit HEAD` 使用固定集成 SHA `0b66685a9b6393a50dad187b27c8dbbfaa5c05da` 的 v93 blob：主窗 9/9 状态指纹一致，悬浮窗 5 帧保留 1 个一致指纹并真实记录 4 个已批准状态变化；没有声称 14 帧逐字节相同。共同 v93 只由首轮成功生成器移除，失败候选不覆盖、不冒充正式版。人工逐张打开最终 14/14 帧并全部 processed；其中初版 Stress 长标题挤残「最近期待」的红测促成徽章移到截止辅助带，最终完整长标题、完整徽章、剩余时间和双幽灵动作均不重叠。独立 CSharp 曾只让 `notes-search-expanded-day` 以 max=237、MAE=3.403825、RMSE=23.744434、changed=24251 延后，证明点击展开的中间动画不能作为可复现基线；捕获现用同一 `HeightRevealMotion` 的 `immediate:true` 收敛完成态，用户触发的产品动画不变。#363 紧凑便签编辑卡对应的 Notes-Day 精确边更新为 `314/315/348/350/365/366/371/372/377/378`，Countdown-Day、delta≥30、标签禁区、下半装饰和负控制不变。可复核证据为 `issue-369/baseline-review/frames.json`、`compare-v93-v94.txt`、`single-border-measurements.json` 与 rejected 初始候选隔离回执。

历史状态（2026-11-29，Spec #356 双轴评审修复，v95）：官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-11-29-v95**。CleanR2R Build `20261129T173727338-088ae79f` 退出 0；BaselineGenerate `20261129T173937263-e9ebc122` 在 150% / 144 DPI 下退出 0，严格生成后自检通过。主窗 `sourceBinding.aggregateSha256` 为 `277D55190A1C5A19F7A61B81B163DC10B81BA30AA60B0463A80B626C31F86BBE`，悬浮窗为 `82205D65F2F23B02A0424C980FD445AFBF6A4E2FE64D6DBADA6B4E250B88E454`；双 manifest 绑定同一实际 runner EXE `04EC457500C9718A253F5A4920367233BD821284C507E4A62CA20FA2B3B91DD6`，manifest 文件 SHA-256 分别为 `A66EA802D3B546B276EFEC5EEAC55B17306D71D3B929221DDDC3176A733B43FE`、`9DD702CF91AD049DB4398E8EE4BC08403A04E0E85C137A9A853E8EF023E86A49`。官方比对以固定提交 `32c96bffe50a83783ea6aaf42cc85f384e4d6483` 的 v94 blob 为旧版：主窗 7/9、悬浮 3/5 PNG 逐字节一致，14/14 状态指纹一致；仅主角代表/Stress、下班收尾和搜索放大镜发生批准变化。v94 已在生成前完整保存到仓库外，生成器只移除双窗共同的上一版。最终 14/14 帧均逐张人工打开并 processed；完整 30 字标题旁的「最近期待」不压剩余时间，「辛苦啦 ♡」在标题右侧、固定时刻为 13 DIP，sticky 两帧与 v94 字节一致且护板未改。证据见 `review-fixes/baseline-review/frames.json`、`compare-v94-v95.txt` 与 `old-v94/preservation-receipt.json`。独立 CSharp `20261129T180353954-b2123818` 退出 0（551 秒），74 条事实进度为 74 START / 74 END、0 ERROR。

历史状态（2026-12-02，悬浮窗顶栏与下班收尾去重重设计，v96）：官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-12-02-v96**。CleanR2R Build `20261202T094433123-51640420`、GeometryPreflight `20261202T095739756-090dfe29` 与 BaselineGenerate `20261202T095851171-880c2984` 在 150% / 144 DPI 下均退出 0，严格生成后自检通过。主窗 `sourceBinding.aggregateSha256` 为 `CB70BC94E5EAB7425610C31E522422EED88114167EC1D392CEE76F4FBC58C7A5`（仅共享 `DateDisplay.cs`、`App.xaml`、`UiControls.cs` 新增定义），悬浮窗为 `CC6DC4DB687EC5D08C1A7436CD59E9B6221C8A309EEDB9F923BCD9BF20C87FAD`；双 manifest 绑定同一实际 runner EXE `C30182085C3F7AD0DD617C3A8DCEA8AAD26FBF5B6AA7F7128227D33CEAD235B6`，候选产品 DLL SHA-256 为 `AB64A75346D7ABA8974D80900CC6010D3935685A728C2E8D395F26ADE859C1D9`，manifest 文件 SHA-256 分别为 `3383BD0CD0B44A33BDF5B7E6A5460D652AF88893C1FCBA6E78524B39052DCE68`、`059BABE9195836DD10CDBCA94DEF6A96A2B7D49282A818B3B74559F3E045CC8D`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-11-29-v95 -To 2026-12-02-v96`（旧版提交 `08de504a49692488d767f38f1871421e5b7e8ae5`）逐帧核对：主窗 9/9 PNG 与状态指纹逐字节一致（零像素漂移）；悬浮窗 5/5 状态指纹一致，其中 `floating-countdowns-day`（5118 px）与便签 3 帧（各 5693 px）差异严格限定在顶栏 `x 79–339, y 85–124`（北京时间月日锚点 + 内凹 `Toggle Group` 胶囊槽，消除「倒计时 + 倒计时」/「待办便签 + 便签」复读），`floating-workday-complete-day`（10900 px，差异行 `85–124` 与 `148–238`）同步体现凹弧四芒星 `✦` 徽章、左对齐收工副文案与暖白柔边层次，且月薪为零时折叠卡内金额行以消除与底栏鼓励语复读。生成器按 #268 自动移除双窗共同上一版 v95 目录，悬浮 5 帧均逐张打开复核无玩偶压字或边界溢出；独立五阶段回归 `20261202T102600608-72e78304`（Core / CSharp 含全部 74 条窗口事实 / SourceValidation / InstallValidate / Tooling）全部退出 0。

历史状态（2026-12-04，PRD #370 提醒中心奶油暖瓷层级与交互降噪收口，#376 / v97）：#371–#375 完成提醒中心四档按天进位相对时间、温润暖奶油窗底（`#FFFDF6EF`）与清透暖瓷白卡片（`#FFFFFDFA`）及 `12` / `8 DIP` 同心圆角、顶栏计数胶囊与 `34 DIP` 幽灵「收起」按钮、两行操作区 `34 DIP` 主处置层与 `30 DIP` 幽灵延伸层加 `460 × 520 DIP` 首屏双卡容量、外置窄轨纵向滚动槽与无溢出及十条以上溢出全状态垂直右轴锁定（注册第 75 条独立窗口事实 `ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock`，并将新增提醒中心模板探针拆入 `ReminderCenterCreamPolishAndRightAxisScenario` 场景分部以守住 `ValidationExercises` 按名取控件 `204` 上限）。因共享 `ApplicationTheme.cs`（`ReminderPageColor` / `ReminderCardColor` 更新）与 `MotionBehavior.cs` 位于双窗 `sourceBinding` 内，经官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-12-04-v97**（首轮未合入候选在拆分场景分部前移存外部临时目录，正式版只递增一次）。CleanR2R Build `20261204T170542841-d06fb649` 与 BaselineGenerate `20261204T171123823-8f72b935`（同产品 DLL 经 GeometryPreflight `20261204T164636077-82ddd707` 验证）在 150% / 144 DPI 下均退出 0，严格生成后自检通过。管理窗口 `sourceBinding.aggregateSha256` 更新为 `7E4877DCD6746D01AD40AA0DF625D6B8C65E3AB6DA2829000CA165C05C28D830`（25 项，仅 `ApplicationTheme.cs` 与 `MotionBehavior.cs` 变化），悬浮窗更新为 `E3032C20919171A51CF2401388E6B49409C2532AE9D8CC763B364527204E00FD`（29 项，同样仅上述两文件变化）；双 manifest 绑定同一实际 runner EXE `D852A4DD78BF079438C11C1CD2169EF61CC7D0AA3DE8251ED1AC978B6B0643B1`，候选产品 DLL SHA-256 为 `D203BBAAD2179364ACC71A03029FFF704AABFC755855406E3E430F29529B84F9`（`PayloadAggregateSha256` `D20E80CFDE123709CED4367303FDCC3DA70625561E71E2DE3532F892C3F05D9E`），manifest 文件 SHA-256 分别为 `41C577A46712F02A21FCD5D184741CF89C8CABD7DFA3BF7875D4FE8A83444AF9`、`5F541044737D67368A448C670022BD45C68B607173FFFC126108DAF8E855B9D9`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-02-v96 -To 2026-12-04-v97`（旧版提交 `9eba127234defa6a33aae7af02ce81af68af317e`）逐帧核对：管理窗口 9/9 与悬浮窗 5/5 共 14/14 帧 PNG 与状态指纹全部逐字节一致（零像素漂移、零非预期退化）；生成器按 #268 自动移除双窗共同上一版 v96 目录，独立五阶段回归 `20261204T172653659-c64b13b2`（Build / Core / CSharp 含全部 75 条窗口事实 `75 START / 75 END / 0 ERROR` / SourceValidation / InstallValidate）及 ValidationHarness / Tooling `20261204T171825109-bab1e2f1` 全部退出 0。

历史状态（2026-12-07，Spec #370 双轴评审修复重拍，v98）：在 `ReminderWindow.cs` 修正系统对比度下提醒中心第二行幽灵延伸动作（`完成便签` / `打开来源`）的悬停 `Surface` 与键盘聚焦 `FocusCapsule` 背景为系统 `Window` 表面（`SecondaryCapsuleHoverBrush`，日间继续保持 `OverlayHoverBrush` `#FFFCEAE3`），并移除三枚幽灵按钮上被 `CreateGhostButtonStyle` 覆盖的冗余本地 `Cursor` 与 `KeyboardFocusPolicy.Apply` 赋值；同步将非空 `ReminderCenterWindow` 验证收尾统一改为 `ForceClose()` 并断言 `IsLoaded == false` 与 `ApplicationTheme.PaletteChanged` 零泄漏，补齐子探针 `finally` 窗口宽度/状态/滚动偏移复原、日间及系统对比度纵向滚动滑块拖拽（`10 DIP` 展开、`2 DIP` 间隙、滚动推进与 `ActiveBrush`/`Highlight` 高亮）断言、双分部容量与右轴共享辅助去重，以及 `ValidationExercises` 6 个辅助方法 `private` 可见性收口。因验证 runner 重新编译改变了双 manifest 绑定的 `executable.sha256`，经官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-12-07-v98**。CleanR2R Build `20261207T104200206-124f0af0` 与 BaselineGenerate `20261207T104321275-66c8889c` 在 150% / 144 DPI 下均退出 0，严格生成后自检通过（首轮生成 `20261207T103444661-7e3707e6` 检出探针内动画偏好作用域晚于高对比度作用域释放并由生成器自动移出 `assets`，修正作用域顺序后一次通过）。管理窗口 `sourceBinding.aggregateSha256` 保持 `7E4877DCD6746D01AD40AA0DF625D6B8C65E3AB6DA2829000CA165C05C28D830`（25 项，绑定文件零变化），悬浮窗保持 `E3032C20919171A51CF2401388E6B49409C2532AE9D8CC763B364527204E00FD`（29 项，绑定文件零变化）；双 manifest 绑定同一实际 runner EXE `A39F78065644597A298A540490B4BD9FD778046FBC86CBCD25A98395D60A7BC7`，候选产品 DLL SHA-256 为 `660A332111310F0652A376424471F73FE228CF250FB487D73DE21CF389E161F7`（`PayloadAggregateSha256` `914C252396F2906BC57AC61C000F391C2689978112B14964465460AC23CD5F91`），manifest 文件 SHA-256 分别为 `B0C599473EF3466E753294849A006C21683B29DFCB297A98B820409C380E443E`、`D929E3B074A02548D57351ACDBBAAAF2C64AA979DACDFA55E2E92848D50F92CF`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-04-v97 -To 2026-12-07-v98`（旧版提交 `f5158bf020b298347e7e0b6a7aed32ddbddd4d6a`）逐帧核对：管理窗口 9/9 与悬浮窗 5/5 共 14/14 帧 PNG 与状态指纹全部逐字节一致（零像素漂移）；生成器按 #268 自动移除双窗共同上一版 v97 目录。

历史状态（2026-12-08，56 标签筛选滚动几何探针动画隔离重拍，v99）：在 `ValidationExercises.LayoutProbes.cs` 将纯几何探针 `ProbeFilterPopupScrollsLongTagList` 对齐相邻 `ProbePopupRightAxes` 的 `OverrideAnimationPreferenceForValidation(false)` 作用域并在 `finally` 恢复 `theme.Apply()`，消除非 R2R `SourceValidation` 在 `BelowNormal` 隔离桌面下 56 枚合成 `ToggleButton` 退出动画超 300 ms 清理预算的确定性饥饿。因验证 runner 重新编译改变了双 manifest 绑定的 `executable.sha256`，经官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-12-08-v99**。CleanR2R Build `20261208T161843834-2d5afccd` 与 BaselineGenerate `20261208T162120920-9b0ead8b` 在 150% / 144 DPI 下均退出 0，严格生成后自检通过。管理窗口 `sourceBinding.aggregateSha256` 保持 `7E4877DCD6746D01AD40AA0DF625D6B8C65E3AB6DA2829000CA165C05C28D830`（25 项，绑定文件零变化），悬浮窗保持 `E3032C20919171A51CF2401388E6B49409C2532AE9D8CC763B364527204E00FD`（29 项，绑定文件零变化）；双 manifest 绑定同一实际 runner EXE `356600B93E6F76DD41A0AA65CE519AE4C9C4ED1DAB1EC2C9DA83EBF7812AF3C5`，候选产品 DLL SHA-256 保持 `660A332111310F0652A376424471F73FE228CF250FB487D73DE21CF389E161F7`（`PayloadAggregateSha256` `914C252396F2906BC57AC61C000F391C2689978112B14964465460AC23CD5F91`），manifest 文件 SHA-256 分别为 `EFCEA3480BD5E1AF2DAD9AFBBE67FE9BAC0E1FA8135ABD181D82017AB548E6B5`、`0E7F86714E0AF555F01D7DEC38AF7AD07F613AFAF7BA0281F58ABD879D0B4279`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-07-v98 -To 2026-12-08-v99`（旧版提交 `6e279ac438706d18607030be63c3323fe94486bc`）逐帧核对：管理窗口 9/9 与悬浮窗 5/5 共 14/14 帧 PNG 与状态指纹全部逐字节一致（零像素漂移）；生成器按 #268 自动移除双窗共同上一版 v98 目录。

当前状态（2026-12-08，提醒中心悬停动效探针 CI 客户区动画默认关闭宿主兼容重拍，v100）：在 `ReminderCenterCreamPolishAndRightAxisScenario.VisualIdentityProbes.cs` 为三处 `OverrideAnimationPreferenceForValidation(true/false)` 悬停探针补齐 `motionTheme.Apply()` 与 `finally` 还原，消除 Windows Server / GitHub Actions `windows-latest` 默认 `SystemParameters.ClientAreaAnimation == false` 时 `Application.Resources["MotionHoverDuration"]` 停留 `00:00:00` 导致的假阴性。因验证 runner 重新编译改变了双 manifest 绑定的 `executable.sha256`，经官方 `Set-CountdownBaselineVersion.ps1` 核对已用最大编号后分配 **2026-12-08-v100**。CleanR2R Build `20261208T165400480-e7f8dc5a`、GeometryPreflight `20261208T165639400-37b9a040` 与 BaselineGenerate `20261208T165721226-2fde2505` 在 150% / 144 DPI 下均退出 0，严格生成后自检通过。管理窗口 `sourceBinding.aggregateSha256` 保持 `7E4877DCD6746D01AD40AA0DF625D6B8C65E3AB6DA2829000CA165C05C28D830`（25 项，绑定文件零变化），悬浮窗保持 `E3032C20919171A51CF2401388E6B49409C2532AE9D8CC763B364527204E00FD`（29 项，绑定文件零变化）；双 manifest 绑定同一实际 runner EXE `88AC41CC5A522E050EEF7ACD08BE41D7F1C135D81112C9A2A7F8BE3C3F87ABC6`，候选产品 DLL SHA-256 保持 `660A332111310F0652A376424471F73FE228CF250FB487D73DE21CF389E161F7`（`PayloadAggregateSha256` `914C252396F2906BC57AC61C000F391C2689978112B14964465460AC23CD5F91`），manifest 文件 SHA-256 分别为 `C9E949939292C83A1CBD8926D7FB092B9954858FC0125E70ABB3E21E39FE3DAE`、`A20F390DC1D45326923741C0D7222CC325F716CAD17F84B500562FE5467CC9CF`。经 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-08-v99 -To 2026-12-08-v100`（旧版提交 `2546a0a2a1691706cd8e77863574166c36e275c8`）逐帧核对：管理窗口 9/9 与悬浮窗 5/5 共 14/14 帧 PNG 与状态指纹全部逐字节一致（零像素漂移）；生成器按 #268 自动移除双窗共同上一版 v99 目录。

历史状态（2026-12-12，#340 / #355，**2026-12-12-v101**）：保留 #356、#370 后续定稿的旧暖粉日间样式，补齐交互、几何与无障碍缺口。150% / 144 DPI 隔离桌面上的 CleanR2R Build `20261212T133203541-d083cd22`、GeometryPreflight `20261212T133424350-43ba062d`、BaselineGenerate `20261212T133531659-9297e999` 均通过。生成器严格自检双窗后移除共同上一版 v100。

- 管理窗口 25 项 `sourceBinding.aggregateSha256` 为 `1B17CAF75BB8F289DAAF4C24CE94E892810286E6B184B8E8AD54A8C8547FF5F5`，悬浮窗 29 项为 `07025BCFCF1E1E8CC8B27C3207ECC203F43FFEDB6A756AF75B64022C99C5BD1A`。两份清单均绑定实际验证程序 `D9D7EBFDD90484A1733EB2A5D447B52DF423712A1B3AD46D26D07AB82BD1EAB7`，几何预检核对产品 DLL `C3928243D61A17EA10C39EEEBE8CB1FF7F6C27C8A3C0C2270FBC021356AC72ED`。
- 用 `tools/Compare-CountdownVisualBaseline.ps1` 对照提交 `17b5053e69b10b7d7cd09854ecd3d545e2577665` 的 v100：14 帧状态指纹一致。管理窗口 3 张倒计时图、悬浮窗 2 张倒计时与收尾图逐字节一致。管理窗口 6 张便签图的分段短轨与文字间距改为 6 DIP；筛选打开帧还记录标签色块、重置区间距及完整的弹层边框与透明投影。悬浮窗 3 张便签图仅在 `x=333..340` 变化，对应日期护板补齐的 8 DIP 右留白。

历史状态（2026-12-16，PRD #377 收官首拍 / #410，**2026-12-16-v102**，提交 `24299e4b`）：全应用从旧暖粉 `2026-12-12-v101` 正式切换至「暮蓝金霞」单一视觉基线，CleanR2R Build `20261216T204647391-6e18eac9` 与 BaselineGenerate `20261216T204843745-c9af9f36` 均退出 0，主窗聚合 `695DA890551BA7DE50AC5F3E0AB5BAE7290D335949DD9FB87E2D2F2A8D85074F`、悬浮窗聚合 `D7CE52149E9580EC966D8EC94CFB1871736B5C225988D1D30AAF0AC7674C1FFE`、验证程序 `DBE2A826DC2062CF48FC168DE4F66FDF251B122917BE391A938A29308E4E5CFD`。

历史状态（2026-12-16，PRD #377 双轴代码审查修复重拍 / #410，**2026-12-16-v103**，提交 `ca9420aa`）：在 `v102` 基础上落地独立双轴代码审查修复（`App.xaml.cs` `SharedWindowIcon.TryLoad` 图标读取/解码异常降级与流释放、`MainWindow.xaml.cs` `Closed` 清空 `_lastNotesFocus`/`_focusBeforeHide`、`DESIGN.md` 清理旧暖粉描述并修正 01–38 稿号分组表），CleanR2R Build `20261216T213454986-bc276151` 与 BaselineGenerate `20261216T213642524-776f1486` 退出 0，主窗聚合 `C3843D3AAC31747FC3B28863264E95E4F4B54003D1B1BDFFB9AEEDD08FCB0C39`、悬浮窗聚合 `D7CE52149E9580EC966D8EC94CFB1871736B5C225988D1D30AAF0AC7674C1FFE`、验证程序 `F447AA951C9B04859C8C11ADE33293F93B87733DDBE015D3CFB8D16EF9B249E3`，与 `v102` 14/14 帧逐字节一致。

历史状态（2026-12-17，`/retro` 全量无头 UIA `GetLabeledBy()` 标签 peer 物化与静态防线零像素差重拍，**2026-12-17-v105**，提交 `69da406`）：在 `v104` 基础上补齐 `ExtendedNumericInputsScenario.cs` 与 `ReminderRulesFixedIntervalScenario.cs` 两处潜在无头 `GetLabeledBy()` 前的 `FrameworkElementAutomationPeer.CreatePeerForElement(...)` 显式物化，并在 `tools/Test-CountdownTooling.ps1` 增加 `validation:labeled-by-peer-materialized` 与 `ci:display-before-geometry` 静态守卫；CleanR2R Build `20261217T210736440-ff540c32` 与 BaselineGenerate `20261217T210923936-28697148` 退出 0，主窗聚合 `C3843D3AAC31747FC3B28863264E95E4F4B54003D1B1BDFFB9AEEDD08FCB0C39`、悬浮窗聚合 `D7CE52149E9580EC966D8EC94CFB1871736B5C225988D1D30AAF0AC7674C1FFE`、验证程序 `DC5DD7B3197AFE4AB619C9E5C36FA1184EEFF9BBD01937D745A7C0CDBC067DB2`，与 `v104` 14/14 帧逐字节一致。

历史状态（2026-12-18，全应用 DirectWrite / Direct2D 彩色 Emoji 原色渲染与零像素差重拍，**2026-12-18-v106**，提交 `cbcfb89`）：新增 `src/MinminCountdown/ColorEmojiRendering.cs` 并在全应用 `TextBox`（原生输入法/选区/高对比度）、倒计时/便签/标签/筛选/悬浮窗/提醒中心/确认框/ToolTip 与 `UiAccessibility.Announce` 接入 Windows 原生 DirectWrite / Direct2D 彩色字体管线（含 COLRv1 渐变、ZWJ、肤色、键帽、`U+FE0F` 变体与安全截断，无彩色 Emoji 时走零开销快路径且保持 `♡` / `✓` / `✕` / `→` / `U+FE0E` 单色），同时新增独立窗口验收事实 `ColorEmojiRenderingAcrossInputsAndDisplays`；CleanR2R Build `20261218T221801100-681bc67e` 与 BaselineGenerate `20261218T222012056-d6135bf8` 退出 0，主窗聚合 `28184786C66ACCBC71272B449BC104C5D09A623BDA61B30786E28DD6AA805C84`、悬浮窗聚合 `9ADFD5C4D669A11E2C159B1D738500D57DB3DF12B2D13D8119AC39EC09CD14E2`、验证程序 `06CD06C13038F1EEFD1F5CB7CC97AACB852FFBACAF43A1A5948FFF5281A234D7`，与 `v105` 14/14 帧逐字节一致。

历史状态（2026-12-22，干净五阶段验证与构建流水线提速零像素差重拍，**2026-12-22-v108**，提交 `c0d4aff`）：未改动任何产品源码（`src/MinminCountdown/`、`src/MinminCountdown.Core/` 零修改），仅升级五阶段套件调度、本地验证 runner（`MinminCountdown.WindowVerification` 四分片四波错峰与 `ValidationReport` 两路预门闸/四路后门闸并发）与打包/哈希基础设施；于 150% / 144 DPI 隔离桌面经 CleanR2R Build `20261222T133602036-00889d20` 与 BaselineGenerate `20261222T133729185-797d60a5` 生成 `2026-12-22-v108`（主窗聚合 `28184786C66ACCBC71272B449BC104C5D09A623BDA61B30786E28DD6AA805C84`、悬浮窗聚合 `9ADFD5C4D669A11E2C159B1D738500D57DB3DF12B2D13D8119AC39EC09CD14E2`、验证程序 `0BF14F649FD8F3E6453CD35D4FD5A7FBD5C89716CB7B201CB79EEF0D104F82B3`），与 `v106` 14/14 帧逐字节一致。

历史状态（2026-12-23，PRD #411 倒计时列表整卡指针拖拽、键盘调序、「优先关注」主角卡徽章、条件「恢复时间排序」按钮及设置 schema v11 零像素差重拍，**2026-12-23-v109**，提交 `53a8758`）：新增 `src/MinminCountdown.Core/CountdownOrdering.cs` 与 `src/MinminCountdown/CountdownDragReorderController.cs` 并升级设置架构至 v11，将 `CountdownOrdering.cs` 纳入双窗 `CanonicalSourcePaths`，新增 `CountdownPointerDragReorder`、`CountdownKeyboardBadgeAndReset` 与 `CountdownCrossWindowSyncAndRestart` 三条独立窗口验证事实（总计 84 条）；于 150% / 144 DPI 隔离桌面经 CleanR2R Build `20261224T000623882-a41a0feb` 与 BaselineGenerate `20261224T000757966-1d0b4636` 生成 `2026-12-23-v109` 并自动移除工作树中的上一版基线目录。

- 管理窗口 31 项 `sourceBinding.aggregateSha256` 为 `AE02CB4A95471172256EE2670F8335FC07D49FBA31480D50E8A6EF05FB8A418B`（`manifest.json` LF SHA-256 `DE1628B901DF802E7A857C8F8C22F0BDA1D350A987140330C1E605FAAB4A06CF`），悬浮窗 41 项为 `4A53A658495D83F8A929B2B13A958A059ABEE47CAA245C65D96EBA50D3F3275C`（`manifest.json` LF SHA-256 `9D9702A2A4D0EC69C8362AD3EFB54383540A7BE23429E524A3937BDE12336389`）。两份清单均绑定同一实际验证程序 `94A251FA87314280758FBD5DA4C2F9610ED9351A8E3BA9DAABDB012273BBD76F`，候选产品 DLL SHA-256 为 `F03D4DA087CEDBE30B21F471F9609A94281570887E5A7E38000E384F10B58518`，发布载荷 `app/published-payload.json` 聚合哈希为 `ECAFC686E138EF9EB57886DBF1F8F7F026DCC88D496FD786C254075364D0BBE1`。
- 用 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-22-v108 -To 2026-12-23-v109` 逐帧比对：全部 14 帧 PNG（主窗 9/9 + 悬浮窗 5/5）100% 逐字节完全一致（默认按截止时间态零像素回归）；悬浮窗 5 帧状态指纹全一致，主窗 9 帧因设置 schema v10 → v11 升级更新状态指纹。

历史状态（2026-12-25，PRD #416 架构治理两阶段合流与双轴代码审查修复后首轮 144 DPI 视觉基线换版，**2026-12-25-v110**，提交 `f10d7b6b`）：在阶段 A（#417–#419 零基线扰动清理与运维守卫）、阶段 B（#420–#428 验证单源、编译期弹层/托盘子命令、提醒协调器迁入核心、旧单规则兼容面收缩、共享控件 14 模块拆解、五窗声明式色板作用域、结构化剩余时间与真实 `PixelsPerDip` 测宽、悬浮窗退役暖粉占位清理、7 模块动效拆分与 `LayoutUpdated` 退订修复、管理窗口 4 状态独占控制器解构与 81 处产品验证钩子/断言外迁）及双轴代码审查修复全部落地后，按 [ADR-0005](docs/adr/0005-visual-baseline-scope-and-frozen-evidence.md) 精确收窄双窗 `CanonicalSourcePaths`（管理窗口 50 项、悬浮窗 54 项）并移除零生产引用立绘 `sanrio-official-kuromi.png` 的打包项（随包资产 17 → 16）；于 150% / 144 DPI 隔离桌面经 CleanR2R Build `20261225T215056977-304028f4` 与 BaselineGenerate `20261225T215459568-11769b81` 生成 `2026-12-25-v110`，14/14 帧 PNG 与 `v109` 100% 逐字节一致。

当前状态（2026-12-26，悬浮窗运行期 `WM_DPICHANGED` / `SetDisplayConfig` 透明分层窗物理尺寸防缩水修复与对抗回归补齐，**2026-12-26-v111**）：在 `FloatingWindow.xaml` 锁定 `MinWidth/MaxWidth=520` 与 `MinHeight/MaxHeight=390`，在 `FloatingWindow.xaml.cs` 移除 `Reanchor()` 对 `MaxHeight` 的放宽并接入 `EnforceFixedPhysicalSize`（经 CsWin32 `GetWindowRect`/`SetWindowPos` 在 `DpiChanged`、`Reanchor` 与 `IsVisibleChanged` 对账物理 HWND 尺寸），同时在 `CrossDpiScreenReaderAndHighContrastScenario` 新增缩水 `suggestedRect`（`542×407`、`416×312`、`520×390`）与 `WM_DISPLAYCHANGE` 自愈、玩偶完整可见与外缘防裁切像素回归，并在 Tooling 新增 `xaml:transparent-fixed-window-dpi-guard` 与 `Start-IsolatedSuiteProcess.ps1` 非交互缺参早失败守卫。经 `tools/Set-CountdownBaselineVersion.ps1 -Version 2026-12-26-v111` 仅更新 `VisualReferenceBaseline.cs` 一处后，于标准 150% / 144 DPI 隔离桌面经 CleanR2R Build `20261226T161522530-89a94f0f` 与 BaselineGenerate `20261226T161940000-bc76be90` 生成并刷新 `2026-12-26-v111`（上一版 `2026-12-25-v110` 已移出工作树）；历史 `docs/evidence/` 归档目录按 ADR-0005 保持零改动。

- 管理窗口 50 项 `sourceBinding.aggregateSha256` 为 `F90EDD1879AB1C97F56A56F2D02FAD09B75D547DC943D35BDCA671DAB45F7604`（`manifest.json` LF SHA-256 `9CD1812F958789993B65D6389A3C91817CFA57396EB2ED2DF52F9FC14AA6B9EA`），悬浮窗 54 项为 `42C94F4265BBC3BA860596650122CBC7D19492A0F65135B8B48C69B314D67502`（`manifest.json` LF SHA-256 `15D6FBB704340EA36EC92CDD1436A5EC1340B8ABFB0246100479C811DA6C55AA`）。两份清单均绑定同一实际验证程序 `DD2537D00CB1DBB28DE9F56E6CC6ECB017BE6D4156AC8CF5198EBC39B5C33F32`，候选产品 DLL SHA-256 为 `28D12B41044BFFDE31D58D4FD5C9A50B4D87E4F03BAF6D1B4D709D0F97C3B7CD`，发布载荷 `app/published-payload.json` 聚合哈希为 `5CF237924CF096A6CC1418EC51CCA4EF12A3A06F2AA741BFDE440E41AD82D200`（431 个文件）。
- 用 `tools/Compare-CountdownVisualBaseline.ps1 -From 2026-12-25-v110 -To 2026-12-26-v111` 逐帧核对全部 14 张 144 DPI 实拍图：相较 `2026-12-25-v110`（提交 `f10d7b6b`）与 `2026-12-23-v109`（提交 `53a8758`），悬浮窗 5/5 与主窗 9/9 共 **14/14 帧 PNG 100% 逐字节完全一致**、状态指纹 14/14 一致，且 BaselineGenerate 自检 14/14 帧均零差通过；旧 `v101` 留存于 `0351b9e`，`v102` 留存于 `24299e4b`，`v103` 留存于 `ca9420aa`，`v104` 留存于 `9313f81` / `eeabba4`，`v105` 留存于 `69da406`，`v106` 留存于 `cbcfb89`，`v108` 留存于 `c0d4aff`，`v109` 留存于 `53a8758`，`v110` 留存于 `f10d7b6b`。

1. #189 的 WPF 改版使用纯日间 **v111** 真实渲染系列，版本目录为 `2026-12-26-v111`；双 manifest、当前源码绑定、实际 runner EXE 与独立像素复验全部通过后，才将这组帧视为验收完成。生成经 README 的 `BaselineGenerate` 隔离阶段，已有目录拒绝覆盖。

2. v111 主窗口帧规模 9 帧（基线 `assets/ui-references/main-window/864x1000/2026-12-26-v111/manifest.json`）：`main-day-countdowns-empty / -representative / -stress` 与 `main-day-notes-empty / -representative / -stress` 共 6 帧（无主题维度），加常设便签编辑态 `main-day-notes-edit`、筛选弹层打开态 `main-day-notes-filter-open` 和 #235 多选态 `main-day-notes-selected` 3 帧。若某帧无法稳定复现，必须在 manifest 说明并在 Testing Decisions 记录，不得静默减少。
3. v111 悬浮窗帧规模 5 帧：`floating-countdowns-day`、`floating-workday-complete-day`、`long-notes-day-top`、`long-notes-day-bottom`、`notes-search-expanded-day`。
4. #268 起工作树只保留现役版本（当前 v111）：每次新版双 manifest 已生成并验证通过后，生成器移除主窗与悬浮窗共同的上一版；更早既有存量不在生成规则里顺手清理，须经用户按精确路径与体积清单确认后另行删除。门禁脚本和测试只读取 v111，历史版本留在提交历史里；上述历史验收记录仍保留原版本和哈希，需要回看旧帧时使用固定到提交的引用，不要求旧目录仍在工作树。
5. 旧设置中的 `Auto` / `Night` 偏好一律按日间解释，不报错、不丢数据、不回写强制修改。

## 12. 假设与已裁决项

以下条目由本文件明确记录，实现时不再另起讨论：

- **已裁决**：主窗口倒计时页按 #221 列表优先重排为命令栏、折叠新增区、列表，偏好移入齿轮 Popup；该功能合同优先于倒计时 AI 方向图中常驻大表单与设置卡的构图。便签页按 #227 区分编辑区和搜索列表区；两页不强行复用同一套内容结构。
- **已裁决**：悬浮窗标题栏中间按钮以便签稿的“房子”为准（AI 倒计时稿的最大化方块为误画）。
- **已裁决**：520 x 390 外壳、三只玩偶锚点、标题栏三命令（托盘/打开管理窗口/退出）不变。
- **已裁决**：月薪 > 0 显示今日已赚、= 0 显示手写体鼓励语，两个工作区统一。
- **已裁决**：悬浮窗工作区切换的激活分段胶囊统一为便签稿的实心粉底 `PinkAccentStrongBrush` + 白字；倒计时稿画出的浅粉胶囊底为稿间差异，不采用。
- **已裁决（#222）**：删除 AI 图中的 `日间` 静态标识、底部 `当前主题：日间` 与重复的 `当前工作区` 信息；主题仍固定为单一日间，不新增主题切换入口。数量去框成为纯文字并保留唯一数量直播区；置顶开关首次及切换后的勾选状态与窗口实际 Topmost 同步。
- **已裁决（#227）**：主窗口便签行移除重复 `…`，只保留 `编辑` / `删除`；移除单选项分组下拉。搜索从编辑区移到列表上方，未完成行按跨日期组可见位置交替黄白底，已完成白底；该功能合同优先于 AI 稿的重复操作和占位下拉。悬浮菜单保持既有合同。
- **已裁决（#304）**：管理窗口页头标题「敏敏子的时光小屋」采用**装饰放在标题之后**方案（不采用左侧常驻槽位），使主标题在倒计时页与便签页始终与副标题、页签栏左缘对齐（`x = 30`）、切换页签前后水平位置完全不变，同时保留倒计时页标题后的心形描边与便签页标题后的 24 × 22 DIP、2 DIP 圆头暖粉轮廓小屋（极淡蜜桃内填）。该稳定性与左对齐主轴合同优先于便签 AI 方向稿中把小屋画在标题左侧的布局。
- **假设**：倒计时页和便签页分别按各自 AI 图裁剪装饰带高度和锚点；两页可以共用同一份装饰 raster，但不得因此改变目标图中的页面顺序。
- **已裁决（#367）**：`完成便签` 与 `打开来源` 所在第二行与第一行、标题、计划时间和自定义稍后表单统一左对齐；旧 #150 居中规则废止，按钮仍保持固有宽度、不拉伸填满整行。
- **假设**：主项同行右侧的心形装饰属装饰层，不参与命中测试，可随实现取舍。
- **假设**：便签工作区快速新增表单移到底部命令区后，Tab 合同保持既有语义：搜索按钮仍在“添加”按钮之后（该按钮现为底部 `＋ 添加便签`），输入框展开时仍位于列表首卡复选框之前、收起时移出链；仅“添加”按钮的位置随布局下移，不引入新的焦点顺序。
- **假设**：§2 的 token 名为本文件新引入的语义角色；实现可沿用既有应用级 token（`MainActionBrush`、`NoteBrush`、`CardBrush`、`CanvasBrush`、`BackgroundBrush`、`PeachLineBrush`、`InkBrush`、`BodyBrush`、`MutedBrush`、`ActiveBrush`、`DangerBrush`、`SuccessBrush`、`ExpiredBrush`、`TagChipTextBrush`、`WorkspacePanelBrush`、`WorkspacePanelLineBrush`）承载同义角色，新增角色按 §2 命名并同步到主题资源与验证报告。
- **未覆盖**：hover、键盘焦点、禁用态、其他断点的具体像素值不在 AI 稿画面内，本文件只给出角色 token 与层级规则，不给具体像素。

## 13. Token 分层与可读性基线

本节是暮蓝金霞日间 token 的实现基线（issue #132 / #407）：三层资源模型、排版/间距/圆角/焦点 token、对比度门槛与装饰限制。色值与系统对比度角色只在 `src/MinminCountdown/ApplicationTheme.cs` 的 `Tokens` 配色表声明；字体、排版、间距、圆角、焦点、动效 token 与控件样式在 `src/MinminCountdown/App.xaml`。§2 定义语义角色与七大表面映射，色值以配色表为唯一真源。

### 13.1 三层 token 模型

| 层 | 资源形态 | 位置 | 规则 |
| --- | --- | --- | --- |
| Primitive 原色 | `*Color`（`Color` 资源） | `ApplicationTheme.Tokens` 配色表 | 全部色值的唯一来源；每行写原色键、画刷键、日间色值和系统对比度角色，新增颜色只加一行 |
| Semantic 语义角色 | `*Brush`（冻结的 `SolidColorBrush`） | 由配色表同一行生成 | 每支画刷对应一个原色、只承载一个语义角色；主按钮和主角倒计时另由相同 token 端点生成冻结 `LinearGradientBrush`，同样整枚替换，不就地改色 |
| Component 组件 | 悬浮窗组件画刷（`ApplicationTheme.ComponentAliases`）、控件样式、排版/间距/圆角/焦点 token | 组件画刷由别名表生成；样式与尺寸 token 在 App.xaml | 组件画刷一律指向配色表的原色；App.xaml 不写任何色值 |

- 控件不得新增同义色值：新视觉需求先找既有 Semantic 角色；确需新角色时在配色表加一行（同时得到原色与语义画刷，并写明系统对比度角色）。
- 允许存在的值级重复只有以下 alias（同一原色值挂多个语义角色），不得扩充：`#313456` → `ActiveHover` / `DuskInk` / `Ink` / `MainActionPressed` / `SegmentSelectedForeground` / `TagChipText`；`#403969` → `Active` / `EnamelBase` / `MainAction` / `PinkAccentStrong`；`#484371` → `Body` / `FloatingDayPlushGlow` / `InlineActionEdit` / `MainActionFocus` / `MainActionHover` / `PlatformIndigo` / `SecondaryCapsuleHoverBorder` / `Success`；`#585383` → `EnamelTop` / `InputSlotHoverBorder` / `MainActionHoverTop` / `MainActionTop`；`#595675` → `DecoTextSoft` / `MainCoastMuted` / `Muted` / `NoteCompletedRail`；`#635495` → `NoteActiveRail` / `PeachRail` / `Selection`；`#807B96` → `ControlBorder` / `DecoText` / `InputSlotBorder` / `MainCoastField` / `SecondaryCapsuleBorder`；`#992E3D` → `Danger` / `DuskDanger` / `InlineActionDanger`；`#AD304B` → `EnamelRose` / `FloatingDayPrimaryCountdownAccent` / `PrimaryCountdownNumber`；`#D2CCE2` → `CharacterLine` / `MainCoastEdge` / `NoteLine` / `NoteTimeline` / `OverlayBorder` / `PeachLine` / `TagChipBorder` / `WhisperBorder`；`#E0DAF1` → `InputSlotInset` / `MainCoastTint` / `OverlayHover` / `PinkBlock` / `PinkTint` / `SecondaryCapsulePressed` / `SegmentSelected` / `SourceNoteIcon`；`#EEEAF9` → `Background` / `Canvas` / `CharacterPanel` / `LavenderMist` / `PeachBadgeMuted` / `ReminderPage` / `StatusBar`；`#F6E6ED` → `MainPrimaryCountdownMiddle` / `PinkTintSoft`；`#F6F4FA` → `Expired` / `MainCoastExpired`；`#F9F8FE` → `CardAlt` / `MainCoastCeramic` / `SecondaryBlock` / `SecondaryCapsule`；`#FFFEFD` → `Card` / `EmptyStateHalo` / `MainActionText` / `Note` / `NoteWhite` / `OverlaySurface` / `Panel` / `Pearl` / `ReminderCard` / `SecondaryCapsuleHover`。Tooling 的 design-token 漂移检查双向核对本清单与配色表。
- 配色表允许 6 位与 8 位十六进制写法并存（如 `#EEEAF9` 与 `#FFEEEAF9`），漂移检查按解析后 ARGB 相等判断，不强制统一记法。
- 启动入口在任何窗口之前用配色表写入日间色板（等同原先 App.xaml 声明的默认值），随后 `ApplicationTheme.Apply` 按系统对比度开关写入原色、冻结的 `SolidColorBrush` 与组件别名。配色变化（含系统对比度开关与换色）时整枚替换资源条目，不就地改色：就地改色会让渲染线程遍历共享画刷的监听者，曾以 0xC0000409 崩溃。代码引用主题画刷一律用 `DynamicResource` / `SetResourceReference`，不缓存画刷实例；五类窗口局部色板覆写（`MainCoast`、`ReminderCoast`、`ReminderRulesCoast`、`SettingsRecoveryWindow` / `StartupDialogPresentation`、`ConfirmationDialog`）统一收敛至 `ApplicationTheme.ScopedPalette` 声明式表面作用域，在 `PaletteChanged` 与原生 DWM 边框同步之前按统一顺序刷新并内置系统对比度自动卸载，窗口关闭时注销（Tooling `csharp:no-scattered-brush-resource-writes` 禁止作用域外散落写画刷字典）；悬浮窗订阅 `PaletteChanged` 刷新自身视觉状态，原生菜单由 `SharedMenuStyles.Apply` 在打开期间登记、关闭时注销，主题 module 不枚举具体窗口。

### 13.2 排版层级 token

| token | 值（设计坐标 px） | 规格 band | 对应现状 |
| --- | --- | --- | --- |
| `TypeDisplayFontSize` | 32 | 30–34 | 管理窗口展示级标题阶梯（管理窗口现役海岸页头主标题直接消费 29 DIP） |
| `TypeH1FontSize` | 26 | 24–28 | 次级窗口（提醒中心、规则编辑器、确认框、启动窗）主标题 |
| `TypeH2FontSize` | 20 | 18–22 | 管理窗口区块标题；提醒中心条目正文标题 |
| `TypeBodyFontSize` | 16 | 15–17 | 管理窗口列表条目（16–18 DIP）、输入内容与便签日期组头；悬浮窗顶栏北京时间月日标题与工作区分段文字 |
| `TypeCaptionFontSize` | 13 | 12–14 | 管理窗口字段标签（SemiBold）、便签正文、「下次提醒」摘要、倒计时截止辅助行、便签批量操作栏、错误行与装饰；悬浮窗紧凑正文、徽章和日期辅助信息 |

- 阶梯值由 #197 固定，主窗口和悬浮窗都按 1:1 DIP 消费；三类窗口都只能从这套阶梯取常态字号，长数值只允许在既有可读下限内收缩。#208 移除了主窗口的整窗 Viewbox，字号和命中区不再乘缩放系数。
- `13px` 是关键紧凑信息底线；caption 只承担紧凑正文、徽章和辅助摘要，不单独承载唯一关键状态。
- 字族：`UiFontFamily`（`Microsoft YaHei UI` 回退链）与 `NumeralFontFamily`（`Bahnschrift` 回退链）统一由 App.xaml 资源提供；数字保持 `Typography.NumeralAlignment=Tabular`；字重只用 Regular/SemiBold（§3）。

### 13.3 间距、圆角与焦点 token

| token | 值 | 口径 |
| --- | --- | --- |
| `SpacingUnit` | 8 | 8px 基准网格（§5：卡间距、字段错误/消息行上距、相邻控件/芯片/按钮与行内分区间距） |
| `SpacingFieldRow` | 10 | 区块内字段行距（§5：管理窗倒计时编辑区与规则编辑器表单行距） |
| `SpacingBlockGap` | 12 | 区块间纵向节奏（§5：管理窗工作区顶距与编辑卡-列表槽、便签日期章节间距、悬浮便签列表底距、规则编辑器区块间距、提醒卡片内容-动作分隔距） |
| `SpacingCardPadding` | 14 | Level 2 条目卡片内边距（§4/§6：管理窗便签卡、提醒中心条目卡） |
| `RadiusPill` | 19 | 38 DIP 底部主命令胶囊与 `SharedTagChip` 全圆角标签芯片 |
| `RadiusOverlay` | 12 | 管理窗口编辑区、列表区与状态栏，提醒中心条目卡、规则编辑器引导卡与表单卡，业务弹层、下拉、日历和原生菜单外框 |
| `RadiusControl` | 8 | 按钮及其焦点环、输入框、单框日期选择器、分段控件、页签与状态分段容器、单选焦点环（#407 统一为 8 DIP） |
| `RadiusCard` | 8 | 管理窗口倒计时与便签条目卡、悬浮倒计时主行底、提醒中心 40 × 40 来源图标方块、规则行 |
| `RadiusChip` | 5 | 复选框（含置顶开关与便签完成勾选）、悬浮便签上缘日期条、日历日、小芯片、ToolTip |
| `RadiusThumb` | 4 | 滚动条 thumb |
| `FocusBorderThickness` | 2 | 键盘焦点/按压边粗细（`Thickness` 资源，可直接绑定 `BorderThickness`） |

间距 token 以 `sys:Double` 网格值在 `App.xaml` 声明，全应用共享单一真源（#311）：XAML 中经 `SpacingThickness` / `SpacingGridLength` 标记扩展直接引用，C# 经 `SpacingTokens.Resolve` / `FindResource` 读取；缺失 token 失败闭锁。四个 token 均有真实生产消费方（主窗口、悬浮窗、提醒中心、规则编辑器与共享 `TagSelector`），由独立窗口验证事实 `SpacingTokensWiredAcrossWindows` 通过临时覆写资源并检验实际控件属性变化守住。只在「数值相等且语义一致」的位置改用 token；图标尺寸、圆角、10 DIP 滚动条命中轨、控件内边距与图文间距、光学微调、悬浮窗贴图拟合边距、水平列槽与启动窗边距按各自几何定义。键盘焦点按 §4「基础控件状态契约」取色，不引入默认系统蓝。

圆角按上表语义取用，不增设近义 token。`SharedSurfaceRadiiFollowTokens`（`GeometryPreflight` 的 `SharedSurfaceRadii`）在管理窗口、悬浮窗、提醒中心与规则编辑器的真实模板上按区块、卡片、次级窗口外壳、控件与芯片核对，偏离时报告元素名与实际值。以下几何单独约定：

- 滑动胶囊、激活胶囊与圆形帮助按钮按短边一半取圆角（含悬浮工作区分段 18/16、帮助按钮焦点环 14）；数字色块取短边约 1/4。提醒中心顶栏计数与相对时间徽章 9 DIP（18 DIP 半高胶囊）、悬浮行数徽章 8 DIP、状态短轨 1.5 DIP、次级倒计时导轨 1.25 DIP、标签色块 3 DIP。
- `ComboBoxItem` 7 DIP，下拉与日期框箭头区 `0,8,8,0`（#407 随 `RadiusControl=8` 同步收正）；悬浮窗外壳 28 / 24 / 16 DIP、快速新增区 6 DIP。悬浮次级倒计时与便签矢量卡日间为 12 DIP，系统对比度下改为直角。管理窗口装饰带 `22,22,0,0`、焦点装饰层 `MainKeyboardFocusVisual` 6 DIP、悬浮收入焦点环 8 DIP。
- 原生窗铬接管边框时内容根保持直角、无边。回退为单层内容边框时，提醒中心与规则编辑器保持直角，确认框、设置恢复窗和单实例激活失败窗取 8 DIP 圆角（§4）。

原生菜单的 `ContextMenu` / `MenuItem` 样式由 `SharedMenuStyles.Apply` 统一接入，托盘、稍后提醒与悬浮便签菜单共用 `RadiusOverlay` 珍珠白外框（`#FFFEFD` + `1 DIP` `#D2CCE2` + `#1E313456` 弥散阴影）和 `RadiusControl`（8 DIP）高亮圆角。菜单项常态透明、零边框，上下外距各 1 DIP、内距 `12,8`。有图标时前导槽为 `14 × 14 DIP`，与文字相隔 8 DIP；无图标时整槽折叠。指针悬停与键盘聚焦共用原生高亮，不另叠焦点框：普通项用雾紫 `OverlayHoverBrush`（`#E0DAF1`）配暮蓝墨 `InkBrush`（`#313456`，对比度 `8.81:1`），悬浮「删除」与托盘「退出」由危险深红图文切到危险深红实底 `DangerBrush`（`#992E3D`）配珍珠白 `MainActionTextBrush`（`#FFFEFD`，对比度 `7.41:1`）。系统对比度下两类均切到系统 `Highlight` / `HighlightText`，打开期间实时响应配色变化。

「明天 09:00」与「自定义」之间、托盘「复位窗口位置」与「退出」之间各留一条 1 DIP `PeachLineBrush`（`#D2CCE2`）分隔线，系统对比度下为窗口文字色，上下各留 4 DIP。分隔线不可聚焦，方向键跳过，不计入菜单命令数；托盘四项的顺序、文案与单击恢复行为不变。

### 13.3.1 动效 token 与系统开关

动效 token 与控件状态共享应用级资源字典。`ApplicationTheme.Apply` 在系统 `SystemParameters.ClientAreaAnimation` 开启时写入 §9 的九类、11 个时长（弹层进入 140ms / 退出 90ms、悬停 120ms、按压 100ms、分段指示 160ms、工作区进入 110ms、展开 180ms / 收起 130ms、勾选 100ms、完成离场补位 160ms、成功淡出 200ms）；关闭时全部写入 `0ms` 并保持相同目标状态。hover、press、popup 透明度/位移/锚定缩放、indicator、reveal、workspace、check tick、完成离场和成功淡出都经统一控制器执行。按压缩放、滚动条与弹层位移只改 `RenderTransform`；独立画布滑动胶囊保留唯一 `Width` 例外，`HeightRevealMotion` 只驱动受控高度、裁剪和不透明度且收起完成才折叠，不改兄弟排版语义。每次状态变化都取消旧时钟、读取当前呈现值再续接；键盘、初始化、绑定刷新、取消勾选与系统关闭动画均即时到达终态且不阻塞输入。

### 13.4 对比度基线

口径：WCAG 2.x 相对亮度（sRGB 线性化，`0.2126/0.7152/0.0722` 加权），对比度 `(L1+0.05)/(L2+0.05)`，与 `ApplicationTheme.MeetsContrast` 同一公式。门槛：

- 主行动按钮浅白文字（常态与悬停最亮端，含悬停高光叠层）≥ `5.1:1`；
- 信息性文本（正文与关键读数）≥ `4.5:1`（高频正文目标 ≥ `7:1`）；
- 非文本图形（焦点边、强调轨、复选与输入边界）≥ `3:1`；
- 装饰（13.5）豁免，只记录实测值。

下表前景值由 Tooling `design-token:drift` 逐行双向对准 `ApplicationTheme.Tokens` 配色表，对比度按上述公式逐项复算（#407 暮蓝金霞现行值）：

| 前景 token | 前景值 | 背景 | 对比度 | 门槛 | 类别 | 结论 | 说明 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `InkColor` | `#313456` | 全浅色表面最差（`OverlayHoverBrush`） | 8.81 | 4.5 / 7.0 | text | PASS | 主文字与托盘/菜单高亮文字（对 `CanvasBrush` 10.12、对 `CardBrush` 11.87） |
| `BodyColor` | `#484371` | 全浅色表面最差（`OverlayHoverBrush`） | 6.68 | 4.5 | text | PASS | 正文、标签与确认框/启动窗正文 |
| `BodyColor` | `#484371` | `CanvasBrush` | 7.67 | 7.0 | text-7.0 | PASS | 正文 7:1 目标（对 `CardBrush` 9.00） |
| `MutedColor` | `#595675` | `CanvasBrush` | 5.90 | 4.5 | text | PASS | 辅助文字、时间戳与单位字（对 `CardBrush` 6.92） |
| `ControlBorderColor` | `#807B96` | `CanvasBrush` | 3.42 | 3.0 | graphic | PASS | 复选框、单选圈、筛选芯片、输入槽与滚动条边界（对 `CardAltBrush` 3.83、对 `CardBrush` 4.02） |
| `DangerColor` | `#992E3D` | `CanvasBrush` | 6.32 | 4.5 | text | PASS | 删除、错误与危险语义（对 `CardBrush`/`ReminderCardBrush` 7.41、对 `CardAltBrush` 7.07） |
| `InlineActionEditColor` | `#484371` | `OverlayHoverBrush` | 6.68 | 4.5 | text | PASS | 管理行与提醒中心第二行幽灵编辑/延伸动作（常态对 `ReminderCardBrush` 9.00） |
| `SuccessColor` | `#484371` | `CanvasBrush` | 7.67 | 4.5 | text | PASS | 成功/完成语义 |
| `StatusSuccessColor` | `#2F6B4F` | `CanvasBrush` | 5.33 | 4.5 | text | PASS | 管理窗口底栏操作成功温润森绿文字 |
| `WarningAccentColor` | `#AD4A10` | `WarningTintBrush` | 4.86 | 4.5 | text | PASS | 提醒中心相对时间徽章琥珀文字与时钟图标 |
| `MainActionTextColor` | `#FFFEFD` | `MainActionGradientBrush` 最亮端 | 7.00 | 5.1 | text | PASS | 常态 `#585383 → #403969` 为 7.00 / 10.39；悬停 `#585383 → #484371` 叠加 `#1EFFFFFF` 高光实测 ≥ 5.22；按压 `#313456` 为 11.87；危险实底 `#992E3D` 为 7.41 |
| `PrimaryCountdownNumberColor` | `#AD304B` | `PinkBlockBrush` | 4.69 | 4.5 | text | PASS | 悬浮秒位与主项分格数字（对 `ExpiredBrush` 5.83、工作日最不利底色实测 4.56） |
| `InkColor` | `#313456` | `SecondaryBlockBrush` | 11.32 | 4.5 | text | PASS | 次项分格数字 |
| `StampPinkTextColor` | `#D41F57` | `StampPinkBrush` | 4.56 | 4.5 | text | PASS | 粉印记 |
| `StampBlueTextColor` | `#1D6BB0` | `StampBlueBrush` | 5.06 | 4.5 | text | PASS | 蓝印记 |
| `StampGreenTextColor` | `#26732D` | `StampGreenBrush` | 5.30 | 4.5 | text | PASS | 绿印记 |
| `FloatingDayPrimaryCountdownAccentColor` | `#AD304B` | `PinkTintSoftBrush` | 5.29 | 3.0 | graphic | PASS | 悬浮主项强调轨与提醒中心倒计时图标边框 |
| `InkColor` | `#313456` | `PeachBadgeBrush` | 7.84 | 4.5 | text | PASS | 激活分段数量徽章文字 |
| `BodyColor` | `#484371` | `PeachBadgeMutedBrush` | 7.67 | 4.5 | text | PASS | 未激活分段数量徽章文字 |
| `BodyColor` | `#484371` | `ExpiredBrush` | 8.30 | 4.5 | text | PASS | 到期剩余与辅助文字 |
| `PrimaryCountdownNumberColor` | `#AD304B` | `ExpiredBrush` | 5.83 | 4.5 | text | PASS | 到期主项剩余文字 |
| `DangerColor` | `#992E3D` | `StatusBarBrush` | 6.32 | 4.5 | text | PASS | 底部状态栏错误文字 |
| `ActiveColor` | `#403969` | `PanelBrush` | 10.39 | 3.0 | graphic | PASS | 非输入焦点环、复选与单选选中图形（对 `BackgroundBrush` 8.85、对 `CardAltBrush` 9.91） |
| `MainActionFocusColor` | `#484371` | `CanvasBrush` | 7.67 | 3.0 | graphic | PASS | 输入框、主按钮、确认框按钮单层键盘焦点环（对 `CardBrush` 9.00；系统对比度映射 `Highlight`） |
| `PeachRailColor` | `#635495` | `PeachTintBrush` | 5.04 | 3.0 | graphic | PASS | 筛选芯片选中矢量勾号、分段短轨与日期圆点 |
| `DecoTextColor` | `#807B96` | `CanvasBrush` | 3.42 | 豁免 | decorative | 记录 | 管理窗口手写装饰 |
| `DecoTextSoftColor` | `#595675` | `BackgroundBrush` | 5.90 | 豁免 | decorative | 记录 | 悬浮手写装饰 |

#382/#407 暮蓝金霞跨窗实测说明：悬浮窗工作日首屏（16:31:24）玫红秒位 `#AD304B` 对最不利合成底色实测 4.56:1；霞金 `#FFE2A4` 对珍珠白仅 1.25:1，不承担焦点或正文。管理窗口釉面主行动按钮（#389/#407）常态叠加 `#14FFFFFF` 顶光实测 5.80:1、悬停叠加 `#1EFFFFFF` 顶光实测 ≥ 5.22:1。确认框、设置恢复窗与单实例激活窗全部满足标题/正文 ≥ 4.5:1、单层焦点环 ≥ 3:1、危险/主按钮浅白文字 ≥ 5.1:1。

历次调值与消费侧换绑（#132、#133、#148、#152）的原因记录见 [视觉基线与 token 收口演进史](docs/视觉基线演进史.md)；现行生效规则以本文与 `ApplicationTheme.Tokens` 为准。

### 13.5 装饰文字的非信息性限制

- `DecoTextBrush`、`DecoTextSoftBrush` 是装饰类 token：只能用于非信息性内容（手写体文案、情绪价值），不得承载状态、数值、操作指示或任何「不看别处就读不懂」的信息。
- 装饰层必须固定落点、`IsHitTestVisible=False`、不参与布局测量、不遮挡控件（§4）。
- 装饰类 token 不参与 13.4 对比度门禁；一旦某处装饰文字开始承载信息，必须改用满足 4.5:1 的语义 token。

### 13.6 同步与验证接线

- `ApplicationTheme.Tokens` 配色表是色值与系统对比度角色的唯一来源，新增或修改颜色只改这一行；App.xaml 不写色值，而是作为 `Spacing*`、`Radius*` 与动效 token 的唯一来源。Tooling `design-token:drift` 让 §13.4 前景值与 §13.1 alias 清单对准配色表（按解析后 ARGB 比较），双向核对 §13.3 间距 token 表与 `App.xaml` 的 `Spacing*` 资源（#311），并拒绝 App.xaml 重新出现 `<Color>` 资源或字面色值。
- 修改 `App.xaml` / `ApplicationTheme.cs` 等已绑定视觉源码会使现役视觉基线 `sourceBinding` 失配，须经官方 `BaselineGenerate` 隔离阶段重拍并换版（双窗 `CanonicalSourcePaths` 按 [ADR-0005](docs/adr/0005-visual-baseline-scope-and-frozen-evidence.md) 收窄至实际参与渲染的模块，纯次级窗确认框与窗铬不绑定双窗基线；现役基线见 §11）。

## Agent Prompt Guide

继续修改界面时，先读取本文件。全应用七大表面统一遵循单一日间「暮蓝金霞」色板与海岸结构层，完整保留用户已有四色标签创建色板与历史 `Tags[].Color`，不得回退旧暖粉、不得创建夜间替代品或第二套主题。token 分层、排版/间距/圆角（`RadiusControl=8`、`RadiusOverlay=12`）/焦点与对比度基线以 §13 为准：新增颜色先落 Primitive 再挂 Semantic 角色，控件不得自持字面色值或新增同义色值。行为与跨窗视觉改动必须落到对应的 PowerShell / C# 独立验证事实并核查 144 DPI 实拍证据。
