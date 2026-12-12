---
type: reference
title: Issue 验收契约
tags: [agents, issues, acceptance, verification]
intent: 按 issue 类型定义必需检查、可选检查和明确的免测理由，避免把文档、运行、视觉、发布和办公室验收混成一个门。
---

# Issue 验收契约

机器可读的类型和检查定义在 [`issue-acceptance.json`](issue-acceptance.json)。每条 issue 回写记录必须包含 `number`、`taskType`、`requiredChecks`、`evidence`、`notApplicable`、`status`、`summary`、`missing` 和 `next`。

`requiredChecks` 是关闭前必须为 `processed` 的检查，包含记录自行提升为必需的可选检查；`optionalChecks` 未提升时可以因范围明确跳过或带具体理由标为不适用；`notApplicable` 必须逐项给出理由，不能用空数组或“未涉及”代替证据。任何必需检查都不能免测。`candidate`、`open` 和 `closed` 记录的是 issue 状态，不等价于实现、部署或 live verified。

任务类型的边界如下：

- `docs` 只要求文档一致性、链接和 diff 检查；只有文档触达运行合同，才把低影响套件列为必需检查。
- `behavior` 要求低影响套件和真实行为场景；没有渲染表面变化时，视觉检查可以有明确理由地标为不适用。
- `visual` 还必须有当前源码可复现的 WPF 帧和 `manifest/sourceBinding`。
- `release` 要求发布契约和依赖闭包；`ValidateOnly` 不代替办公室验收。
- `office` 要求传输账本和两次独立远端回读。
- `gate` 要求候选运行时的实际运行、离线路径和回滚证据；静态 HTML 或合成探针只能记录为 candidate/dry-run。

关闭时只依据本票的必需检查逐项对账。父 issue 的汇总只能引用子票记录，不能把父票状态或本地构建结果提升为子票证据。

## 组合验收与父票两段回写

每条记录只选一个主 `taskType`。`requiredChecks` 只能包含该类型的 `requiredChecks + optionalChecks`；`n/aChecks` 不能提升。同一票同时具有视觉、发布或文档事实时，主类型的必需检查仍须逐项 `processed`，其他事实写入 `summary` 和对应的 `notApplicable.reason`：说明“不是此记录类型的必需项”，同时如实记录实际检查与证据路径。类型不适用不等于未执行，不能写与事实相反的免测理由。

关闭父 Spec 时使用两段事务：

1. 子票文件的顶层写 `parentIssue`，`issues` 只含子票，父票不能同时作为数组元素。第一段逐票评论、回读并关闭，最后只写父票汇总，父票保持 OPEN。
2. 独立父票文件不写 `parentIssue`，`issues` 只含父票及其独立验收证据。第一段全部完成后，再对这份文件执行第二次 `-Apply -CloseSatisfied`，写入父票详细验收并关闭。

## 记录文件

`-RecordPath` 指向一份 UTF-8 JSON：顶层 `issues` 数组每票一条记录，可选的 `parentIssue` 指定父票（也可用 `-ParentIssue`）。回写脚本会先用 `tools/Test-IssueAcceptance.ps1` 校验记录。下面这份最小示例能通过校验和预演，替换票号、类型和证据即可：

```json
{
  "parentIssue": 200,
  "issues": [
    {
      "number": 201,
      "taskType": "docs",
      "requiredChecks": ["diff-check", "docs-links"],
      "evidence": [
        { "check": "diff-check", "status": "processed", "detail": "git diff --check <基点>..<提交> 退出码 0。" },
        { "check": "docs-links", "status": "processed", "detail": "12 个受跟踪 Markdown 文件、30 个本地链接全部可解析。" }
      ],
      "notApplicable": [
        { "check": "runtime-behavior", "reason": "只改 docs/ 下的说明，没有触达运行合同或渲染表面。" }
      ],
      "status": "closed",
      "summary": "一句话写清本票交付了什么。",
      "missing": [],
      "next": "无。"
    }
  ]
}
```

先不带开关预演，检查输出目录里的 `issue-<票号>.md` 与 `plan.json`，再用同一份记录加 `-Apply -CloseSatisfied` 正式回写。不传 `-OutputDirectory` 时输出写到 `logs/issue-writeback/<时间戳>-<随机后缀>/`，已有目录不复用：

```powershell
pwsh -NoLogo -NoProfile -File ./tools/Invoke-IssueWriteback.ps1 -RecordPath <records.json>
pwsh -NoLogo -NoProfile -File ./tools/Invoke-IssueWriteback.ps1 -RecordPath <records.json> -Apply -CloseSatisfied
```

批量操作可加 `-SummaryOnly`：终端只输出一行 JSON，`IssueCount` 是记录数，`VerifiedCount` 和 `ClosedCount` 只统计实际回读及其中状态为关闭的票，预演均为 0。`ParentIssue` 单列汇总目标，不计入逐票数。按 `ResultPath`、`LedgerPath` 查看完整结果与账本；失败仍返回错误与可用的账本路径，并以非零码退出。摘要不能替代预演正文审核或父票独立验收。

## 回写与恢复

`tools/Invoke-IssueWriteback.ps1` 默认生成正文和计划；只有 `-Apply` 才发请求，关闭票还须 `-CloseSatisfied`。`-Repo` 缺省时从当前仓库 `origin` 远端解析 `owner/repo`，解析失败即拒绝运行。每票在 POST 前保存意图、取得评论 ID 后立即保存，再独立回读正文和状态。父票在所有子票回读通过后处理。

GET 默认最多尝试 3 次，可用 `-GetAttempts`（1–5）和 `-GetRetryDelaySeconds`（0–30）调整；POST 和 PATCH 不自动重试。中断后使用原记录、原仓库及关闭选项，指定 `-ResumeFrom <旧输出目录>` 和新的 `-OutputDirectory <新输出目录>`。恢复会核对整批正文 SHA、票号、父票和目标状态，重新回读已有评论 ID，仅对未发送票创建评论。旧目录保持原样。

若 POST 结果未知且没有评论 ID，恢复会停止，须先独立核对 GitHub，不能直接重发。恢复不是重新生成已发评论；记录内容改变时应作为新的验收回写处理。

| 中断现场 | 独立核对后允许的动作 |
| --- | --- |
| `comment-pending`，没有评论 ID | 查询该票全部评论并比较预期正文 SHA。没有匹配评论时保存回执，再把旧结果标为 `skipped`、保留原错误，使用 `-ResumeFrom`；已存在匹配评论时只登记该真实评论 ID 后恢复。任何不确定都停止。 |
| `close-pending`，已有评论 ID | 先回读评论和 issue 状态，再用原记录 `-ResumeFrom`。恢复只补状态 PATCH，不重复 POST；若 PATCH 实际已成功，只回读确认。 |
| 任一评论或状态读回不符 | 不改写证据、不跳过该票；保留 ledger，修正记录后作为新的回写批次处理。 |

无网络回归 `tools/Test-IssueWriteback.ps1` 已接入 Tooling，覆盖首行格式与旧插值负控制、GET 有限重试、子票和父票恢复、结果未知时阻止重复 POST，以及旧证据保护。
