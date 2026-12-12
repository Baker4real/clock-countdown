---
type: reference
title: Issue tracker：GitHub
tags: [agents, issues, github]
intent: 规定本仓库问题、PRD 和 ticket 的 GitHub Issues 操作方式。
---

# Issue tracker：GitHub

本仓库的问题和 PRD 使用 GitHub Issues 管理，通过 `gh` CLI 操作。

## 约定

- 创建：`gh issue create`
- 读取：`gh issue view <number> --comments`
- JSON 读取（含评论）：`gh issue view <number> --json 'number,title,body,comments'`；PowerShell 下逗号分隔的 `--json '<fields>'` 必须加单引号（否则被拆成数组参数），且 `--comments` 与 `--json` 互斥，不叠加。
- 列出：`gh issue list`
- 评论：`gh issue comment <number>`
- 标签：`gh issue edit <number> --add-label/--remove-label`
- 关闭：`gh issue close <number>`
- PR 不作为默认 triage 请求入口
- skill 要求发布问题时，创建 GitHub Issue
- skill 要求读取 ticket 时，读取对应 GitHub Issue
- `/to-spec` 与 `/to-tickets` 直接发布为 GitHub Issue（PRD 父票与挂原生 `parent` + `blocked-by` 边的子票，默认标签 `ready-for-agent`），不在仓库 `docs/specs/` 新建重复副本；正文统一使用 `CONTEXT.md` 正名与纯散文契约描述（写「管理窗口」「悬浮窗」避开 `_Avoid_` 词，提醒卡片左上角类别写「来源类别文字」避开领域词「标签」，便签来源提醒卡写「便签来源条目卡」避开「便签提醒」；省去代码围栏、盘符路径、源码扩展名、两位 `#NN` 引用及待决/可选字面词）以一次通过术语、待决与隐私预检；本地草稿、tickets 清单与 `.created.json` 状态回执归位 `D:\agents\run-evidence\<task-slug>\<YYYYMMDD>\`，发布核验通过后经 `D:\Codex\.codex\scripts\Invoke-ManagedRecycle.ps1` 回收 `.bodies/` 临时切片目录
- `/wayfinder` 使用一个 map issue 及其子 issue；优先使用 GitHub 原生子任务和依赖关系

## 带编号设计稿的全量拆票

有设计验收、连续实施票段和最终验收的单父票批次，在发布预演前先离线核对覆盖。每张票的 `## Parent` 下写一行 `#377 · 故事 1、3 至 5 · 稿 01、04`，编号取自父票；多项用顿号，闭区间用「至」。先从父票核实故事总数和稿件总数，再按实际职责界定实施票段，不从子票最大号推算总数。

示例：第 04 张验收设计，第 05 至 29 张负责实现，末票汇总验收。`-TicketsFile` 指向交给发布器的同一份 UTF-8 清单。

```powershell
pwsh -NoProfile -File ./tools/Test-CountdownTicketCoverage.ps1 -TicketsFile $ticketsFile -Parent 377 -StoryCount 35 -ScreenCount 38 -DesignGate 4 -DeliveryTickets '05-29'
```

非零退出先修清单。只有实施票负责的编号计入覆盖；设计验收须包含此前所有设计票，后续各票须经它，末票须覆盖所有前序票，均按直接或间接阻塞计算。仓库已有的外部阻塞不代替批内依赖。检查的是分工和依赖，不能证明实现已经交付，也不替代术语、定案、隐私、发布预演和 GitHub 回读。`Tooling` 用合成清单做回归，不读取个人草稿。

术语核对时把相似流程拆成正反例。例如用户从托盘或打开的窗口退出要确认；[外部关闭](../../CONTEXT.md#外部关闭) 没有可见确认宿主，不应弹框。不要把同一个验收预期套给两者。

## 批量关闭父票

1. 开始实施前读取父票完整正文与评论，把父票自身验收标准、原生 children 和 blocked 关系列入同一份范围清单；父票独有的终态要求必须显式分配实施与验证 owner。
2. 子票关闭只更新子票对照，不用 children 全绿代替父票验收。
3. 关闭父票前独立回读父票自身每项验收标准与原生关系，逐项给出当前提交证据；仍有缺失或未验证项时保持父票开放。
