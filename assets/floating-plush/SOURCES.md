---
type: reference
title: 悬浮窗玩偶素材来源
tags: [assets, plush, provenance]
intent: 记录悬浮窗玩偶素材的官方来源、派生过程和校验值。
---

# 悬浮窗玩偶素材来源

这些素材只用于本机、非商用的个人倒计时应用，不构成任何再发布或商用授权。

## 暮蓝金霞工作日（#382）

本地获准分层，沿用上面的个人使用范围。`minmin-coast-v2/shell.png` 的海湾、桥和外壳经分区调色，补云座、绒毛边缘反光和接触阴影。沿车身、集电器和车轮抠出电车，以相邻海面补齐轨道上方背景。`garden.png` 在角色后，`flowers.png` 在爪尖前。三只角色来自 `minmin-gold-book` 的同名透明图，保留原轮廓并微调饱和度。全部运行层为 2 倍 PNG，按显示宽度和当前 DPI 解码。没有使用静态稿或带字整图。

| 文件 | 像素 | 派生自 |
| --- | --- | --- |
| `dusk-bay.png` | 1040 × 780 | shell、garden、三只角色与花叶的 alpha 投影 |
| `dusk-tram.png` | 244 × 80 | shell，独立车身 |
| `dusk-cinnamoroll.png` | 232 × 126 | cinnamoroll |
| `dusk-mymelody.png` | 226 × 148 | mymelody |
| `dusk-kuromi.png` | 204 × 186 | kuromi |
| `dusk-petals.png` | 1024 × 68 | flowers |

六层均为发布契约和悬浮窗视觉源码绑定的显式输入。源与发布副本按字节校验，视觉重拍沿用正式生成器。

## 海湾四季（#385）

夏季海风沿用上述六层。其余季节各用一张本地绘制的透明 PNG，在海湾光照上、列车和玩偶下叠加。图层均为 960 × 224 像素，对应悬浮窗左上角偏移 (20, 188) DIP 的 480 × 112 DIP 区域。绘制时对照 `dusk-bay.png` 的山坡和屋顶走向，用两侧玩偶与 `dusk-petals.png` 的透明度遮罩为绒毛和前景花叶留出边缘。只发布点缀，原有六张图不变。

| 文件 | 本地绘制内容 |
| --- | --- |
| `dusk-spring.png` | 粉白花林、五瓣花簇和散落花瓣 |
| `dusk-autumn.png` | 两岸金橙树冠、分叉枫叶与叶脉 |
| `dusk-winter.png` | 远山雪松、站房屋脊与檐口积雪、枝叶上的薄雪 |

## 参考图派生姿态（已退役移除）

以下三张角色姿态曾是旧版暖粉日间外框、标题栏与角色无文字组件的派生输入；它们连同下述四张 `component-day-*.png` 已随 #407/#410/#417 从仓库工作树与正式 `app` 随包载荷彻底退役移除（历史原图留存于 Git 提交历史，不再参与 `sourceBinding` 或发布）。现役悬浮窗视觉以本页上方 9 张 `dusk-*.png` 暮蓝金霞分层与四季图及 [DESIGN.md](../../DESIGN.md) 绑定的现役 manifest 为准；下表仅作历史来源与 SHA-256 追溯记录。

- 参考图：`D:\Codex\.codex\run-evidence\nodesek-image-generation\20260727\floating-window-three-mascots-integration.png`
- 参考图生成方式：Nodesek `gpt-image-2` 图片编辑接口；请求元数据保存在同目录的 `floating-window-three-mascots-integration.metadata.json`。
- 参考图 SHA-256：`7B28C015B28E8FCAB3BBA6D88E61ACFECC8A9B1B0252AA56431C8C2DCF30CB95`
- 提取证据：`D:\Codex\.codex\run-evidence\clock-countdown-visual-parity\20260728-reference-extraction`
- 方法：使用 SAM 2.1 `facebook/sam2.1-hiera-small` 的框选与正负点提示取得角色区域，再用 rembg 的 `birefnet-general`（BiRefNet）精修毛绒边缘 alpha。
- 像素边界：三张 PNG 的 RGB 直接取自参考图；分割流程只生成和精修 alpha，并按角色可见边界裁切，没有生成、补绘或重绘 RGB。

| 历史文件（已退役移除） | SHA-256 | 状态 |
| --- | --- | --- |
| `floating-plush-mymelody-reference.png` | `54F7C2EB62D48783D5977CF68AA795757EC891BE96298351D88784866ED98B07` | 已从仓库与 app 载荷移除（#417） |
| `floating-plush-cinnamoroll-reference.png` | `9B4E007395F1AF3B20E2EC492C22C8A4FB1F205473A2AD16AFD71F457B44E6B9` | 已从仓库与 app 载荷移除（#417） |
| `floating-plush-kuromi-reference.png` | `52D0814F2A764EE1262F8919FE70BD535CC14BAFC399295532AAEEFA352384DC` | 已从仓库与 app 载荷移除（#417） |

## 旧版日间无文字组件（已退役移除）

以下四张旧暖粉日间单层组件已于 #407/#410/#417 从仓库工作树与正式 `app` 随包载荷彻底退役移除，仅在此保留历史构建证据与 SHA-256 归档：

- 组件构建证据：`D:\Codex\.codex\run-evidence\clock-countdown-raster-components\20260728T151344`
- 输入：上述参考图的 `520 x 390` 缩放图、旧版真实 WPF 截图及三张参考姿态 alpha。
- 外框组件保留参考图的非内容 RGB，并沿用真实 WPF 窗口 alpha；标题、卡片、金额和角色槽位均先清空。
- 标题与卡片组件保留参考图底板，使用横向邻域补齐文字、图标和角色遮挡区；角色组件只复制参考图 RGB，并使用三张参考姿态的最大连通 alpha。
- `audit.json` 证明禁止的标题、页签、图标、倒计时和金额区域没有参考文字像素进入静态组件，0/1 卡和便签反证图的变化也没有越出动态区。
- 正式运行证据：`D:\Codex\.codex\run-evidence\clock-countdown-raster-runtime\20260728T154837\24-visual-release`。真实 WPF 白底 RGB 指标为 RMSE `0.0751723102`、MAE `0.0179606893`；它通过本任务门槛，但不等同于逐像素完全相同。

| 历史文件（已退役移除） | SHA-256 | 状态 |
| --- | --- | --- |
| `component-day-outer-shell.png` | `A4F2F78163F8AA5217C4161F0EE2BFB924686E8BED5768C527F3B5C7D6CC4924` | 已从仓库与 app 载荷移除（#417） |
| `component-day-header-blank.png` | `857B570F1CD47C29F1C2744251DE1B1C7B4D9D921944BB79E974B0B60B26C1B1` | 已从仓库与 app 载荷移除（#417） |
| `component-day-card-blank.png` | `253EF68502B1F798E37DDF02BF17F9BEE08D818B8AEE76EA287A4403226FB1C8` | 已从仓库与 app 载荷移除（#417） |
| `component-day-mascots.png` | `D000285BFFC2CBCF3411C11407FF691E531A8602E9D3E8F3FD68EBFC4ADC0726` | 已从仓库与 app 载荷移除（#417） |
