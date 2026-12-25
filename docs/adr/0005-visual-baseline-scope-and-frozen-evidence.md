---
type: decision
title: 视觉基线源码绑定粒度与历史证据归档冻结
tags: [adr, visual-baseline, evidence, governance]
intent: 记录为何撤销 cbcfb89 对已结案历史证据目录的动态基线同步要求，并界定双窗视觉基线 CanonicalSourcePaths 按实际渲染归属收窄的原则。
---

# 视觉基线源码绑定粒度与历史证据归档冻结

状态：已采纳（2026-12-25，随 PRD #416 / #418 落地历史证据冻结；`CanonicalSourcePaths` 按实际渲染归属收窄已随阶段 B #424/#427/#428/#429 全部生效并经 `2026-12-25-v110` 换版验收）。

## 背景

1. **已结案历史证据目录的仪式性换版扇出**：提交 `cbcfb89` 为在推送前拦截 `Test-CountdownPublicationEvidence`（CI Step 5）因删旧版 `assets/ui-references/*/*/<上一版>/` 触发的 `MissingEvidence`，在 `tools/Test-CountdownTooling.ps1` 中增加了 `visual-baseline:evidence-bindings` 门禁，要求已结案的历史证据目录（`docs/evidence/clock-countdown-issue-253-final-surfaces/`、`docs/evidence/clock-countdown-issue-339-sliding-pill-baseline/`、`docs/evidence/clock-countdown-issue-339-review-fixes/`）中的 `current_source_bindings` 在每次视觉基线换版时同步改写为现役版本并重算父清单 `source_binding.sha256`；同时 `tools/Test-VisualBaselineRetention.ps1` 与 Tooling 合成自测也硬编码了现役基线版本号。结果是每次视觉换版都被迫改写多个已结案历史目录与单测文件，持续制造无实质语义的高频伪变更，并混淆了「历史结案快照」与「现役基线源码绑定」的职责边界。
2. **共享控件巨石文件导致的过宽源码绑定**：`VisualReferenceBaseline.Main.CanonicalSourcePaths` 与 `Floating.CanonicalSourcePaths` 同时绑定了约 3,600 行、承载 13 个无关职责的 `src/MinminCountdown/UiControls.cs`。即使修改仅面向次级窗口的确认对话框或次级窗铬，也会触发主窗 9 帧与悬浮窗 5 帧的 `sourceBinding` 失配（`CSharp` 阶段返回退出码 `75`），把无关次级窗改动绑上双窗 144 DPI 换版流程。

## 决策

- **撤回 `cbcfb89` 的历史证据动态同步要求，冻结已结案历史证据目录**：
  - 已结案的 `docs/evidence/clock-countdown-issue-253-final-surfaces/`、`docs/evidence/clock-countdown-issue-339-sliding-pill-baseline/` 与 `docs/evidence/clock-countdown-issue-339-review-fixes/` 恢复为只读冻结归档，后续任何视觉基线换版不得改写这些目录中的 JSON 或父清单哈希。
  - 现役视觉基线版本号与源码绑定唯一由 `src/MinminCountdown.WindowVerification/VisualReferenceBaseline.cs`、双窗现役 `assets/ui-references/*/*/<Version>/manifest.json` 及 [DESIGN.md](../../DESIGN.md) 现役锚点承担，并由 Tooling 的 `visual-baseline:fixture-shape`、`visual-baseline:design-anchors` 与 `visual-baseline:core-source-coverage` 守卫。
  - Tooling 的 `visual-baseline:evidence-bindings` 不再要求已结案历史目录的 `current_source_bindings` 跟随现役基线版本；它继续校验 `docs/agents/publication-evidence.json` 登记根存在性及工作树中父清单 `source_binding.sha256` 与其兄弟 JSON 的字节一致性，防止冻结归档被静默篡改。
  - `tools/Set-CountdownBaselineVersion.ps1` 在扫描残余旧版本引用时排除 `docs/evidence/` 并移除改写历史证据目录的换版步骤；`tools/Test-VisualBaselineRetention.ps1` 与 Tooling 合成证据自测统一改用固定虚拟版本号（如 `2099-01-01-v1` / `2099-01-01-v3`），使常规视觉换版的代码钉点唯一收敛到 `VisualReferenceBaseline.cs`。
- **双窗 `CanonicalSourcePaths` 按实际渲染归属精确收窄**：
  - `VisualReferenceBaseline.Main.CanonicalSourcePaths` 与 `Floating.CanonicalSourcePaths` 仅绑定实际参与管理窗口或悬浮窗渲染的源码与现役视觉资产。
  - 阶段 B 拆解 `UiControls.cs` 后，双窗绑定仅保留拆出后实际参与管理窗口或悬浮窗渲染的 module（如标签选择器、日期与下拉适配、滚动上下文提示、无障碍播报、间距令牌与矢量图标、共享位图加载与静默装饰图像）；仅服务于次级窗口（提醒中心、规则编辑器、确认框、启动恢复窗口）的确认对话框与次级窗铬移出双窗 `CanonicalSourcePaths`，由各自对应的独立窗口验证事实与高对比度探针守卫回归。
  - `src/MinminCountdown.Core/*.cs` 继续受 Tooling `visual-baseline:core-source-coverage` 门禁约束，要求全部核心源码在「双窗绑定」与「非视觉核心豁免表」间严格二选一全覆盖；独立窗口验证单文件产物校验和（`executable.sha256`）门禁、144 DPI 生成门槛与逐帧像素阈值维持不变。

## 考虑过的方案

- **继续按 `cbcfb89` 在每次换版时改写历史证据目录**：持续制造跨目录仪式性 diff 与并行合并冲突，且使历史结案文件反复变更，削弱归档可信度。
- **直接取消历史证据目录的发布证据完整性校验**：会放过对已归档 PNG 实拍与回执 JSON 的误改或损坏，违反发布证据防篡改边界。
- **把 `CanonicalSourcePaths` 放宽为完全不绑定共享渲染文件或仅在像素变化时换版**：会掩盖共享控件或主题代码变更与现役 manifest 之间的漂移，破坏源码绑定门禁的确定性。

## 后果

- 常规视觉基线换版的代码改动面收敛到 `VisualReferenceBaseline.cs` 一处及 [DESIGN.md](../../DESIGN.md) 现役锚点，历史证据目录、保留单测与工具自检合成自测实现零伪变更。
- 冻结历史目录中既有 `current_source_bindings` 保持结案快照记录，不再追随后续基线版本号；发布证据链路在严格校验归档内本地截图与兄弟 JSON 哈希的同时，不得因旧基线目录按留存策略移出工作树而迫使修改历史归档。
- 阶段 B 拆解 `UiControls.cs` 并按本决策收窄 `CanonicalSourcePaths` 后，修改纯次级窗口确认框或次级窗铬不再误触发主窗与悬浮窗的基线失配（退出码 `75`）。
