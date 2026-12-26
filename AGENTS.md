# 项目 Agent 入口

## 开始任务

1. 在仓库根运行 `git status --short`，保留既有改动。
2. 时间语义与术语见 `CONTEXT.md`，办公室部署先读 `docs/办公室部署.md`。视觉、交互、主题、窗口尺寸或参考图任务先用 `rg -n '^#{1,3} ' DESIGN.md` 取目录，依次读 `DESIGN.md` §2、§7、§9、§13 和对应界面章节（悬浮窗 §10）。
3. 源码和测试只查 `src/`、`tools/` 或仓库根 `-g 'Countdown*.ps*'`。无 `tests/` 目录，全仓 `rg` 加 `-g '!logs/**' -g '!assets/**'`。超长文件先按 `docs/agents/large-files-and-hotspots.md` 取符号行号。结构、入口与命令以 `README.md` 和实际脚本为准。
4. 临时跑 `dotnet` 命令用 `D:\Codex\tools\dotnet\10.0\dotnet.exe`（设了 `COUNTDOWN_DOTNET_EXE` 时用它）；PATH 上的系统 SDK 未必满足 `global.json` 钉值，按 `tools/Test-CountdownBuildPreflight.ps1` 核实，构建脚本解析顺序见 `tools/Countdown.BuildPreflight.psm1` 的 `Resolve-CountdownBuildDotnet`。

## Git 边界

- 普通发布只提交并推送到用户拥有远端的 `main`，不创建或推送 `patch-stack/*`。
- 本地未提交改动本身不作为 issue 未完成或不可关闭的条件；只按 issue 验收标准及其可复核证据判断完成状态。

## 完成标准

- 窗口套件与本机验证只经 `README.md`「本机验证」的低影响启动器。选覆盖改动面的最窄检查，共享逻辑或发布边界变化时跑完整相关组合。`Countdown.Core.Tests.ps1` 自行隔离嵌套窗口步骤，禁止直跑内层窗口脚本或会渲染窗口的 CSharp / SourceValidation。安装器仅提供 `-CheckOnly`，不运行测试套件。
- UI、安装或部署变化同时满足 `DESIGN.md`、`README.md` 或 `docs/办公室部署.md` 中与该分支对应的验收合同。
- 包内源文件改动后直接经 README 的官方启动器构建和验证；Build 重新生成应用载荷清单，Deployer 在真实 ZIP 内生成全包 `package-manifest.json`，不要手算或同步静态哈希，也不要维护 `BuildInputFiles` / `SourceBuildFiles`。正式部署另核对提交 blob 原始字节、同一提交 CleanR2R 聚合、ZIP 与清单 SHA-256。逐项接替门见 `docs/agents/release-integrity-replacement.md`。
- 所有适用检查通过且 `git diff --check` 无错误后才声明完成；无法执行的检查必须明确报告原因和剩余风险。

## 工作流指针

- 编码标准（Code Review 规则）：`CODING_STANDARDS.md`
- GitHub Issues、Spec 与拆票：`docs/agents/issue-tracker.md`
- Triage 标签：`docs/agents/triage-labels.md`
- 领域文档与 ADR 路由：`docs/agents/domain.md`
- 大文件索引、并行热点与实拍证据定位：`docs/agents/large-files-and-hotspots.md`
