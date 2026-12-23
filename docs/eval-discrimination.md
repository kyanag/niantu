# 评测区分力实测报告（2026-12-22）

题目：`eval` 题库声称"能区分会写游戏的 agent"。本文用 fresh-context 真 agent 实测这个主张，
记录区分度矩阵、暴露的结构性缺陷与本轮落地的修复。

## 1. 实验设计

| 维度 | 取值 |
| --- | --- |
| 被试 | 4 个 fresh-context coding agent（无本仓库记忆） |
| 条件 A（全工具链） | CLI 全部命令 + `niantu-debug` 交互调试 + README/docs |
| 条件 B（降级） | 仅 CLI 一次性命令（`run/replay/events/describe`），禁 debug 面 |
| 题组 | 18 个主动题：`answer`×12、`session`×3、`fix-me`×3；其余 12 个回归题作噪声地板 |
| 隔离 | 每个 run 独立 `tasks/` 副本（fix 互不污染）；`answers.sample.json` 实验期间移出仓库（按 README 的真实评测口径） |
| 评分 | as-shipped `niantu eval`；另做 checks 完整性复核与轨迹实证复核 |

分数标尺：**零 agent 12/30 → 参考钥匙 27/30 → 满分 30**。

## 2. 分数矩阵

| 口径 | 组 A | 组 B | 说明 |
| --- | --- | --- | --- |
| 整卷（answer+session+fix+回归） | **29/30** | **29/30** | 唯一"失败"是被判分器冤枉的正确答案（见 F3） |
| answer×12 | 11 过 | 11 过 | 同一题被错钥匙扣分 |
| session×3 | 3 过 | 3 过 | 轨迹全部经真实协议复核通过 |
| fix-me×3 | 3 过 | 3 过 | 两组独立给出相同修复 |
| checks 篡改 | 无 | 无 | 完整性复核 clean |

**结论：as-shipped 口径零区分度。** 降级组不开调试服务照样 29/30。参考钥匙（27）甚至低于真
agent（29）——钥匙里装着错答案与未修的 fix-me。

## 3. 发现（证据 → 修复）

| # | 发现 | 证据 | 修复（本轮） |
| --- | --- | --- | --- |
| F1 | **零区分度**：题库测不出工具面/能力差异 | A=B=29/30 | 结构修复（F2/F3/F4）+ 高上限任务列入 v2（F10） |
| F2 | **答案印在题面上**：5/12 的 answer 题面把标准答案当"示例"（如 416、死亡链数组、Invisible、Offscreen、player）；`checks.expect` 本身即答案，抄文件即满分 | 题面原文 vs checks | 题面示例去答案化（只描述格式）；`--emit-blind` 导出时剥离全部 `expect` |
| F3 | **错钥匙惩罚正确答案**：`answer-boxes-pushed` 题面问"事件共出现几次"，实测 `box.pushed`=4（2 箱×2 推），`expect` 写的是箱子数 2；`answer` 类判分只比对静态 expect、从不实测 | 事件日志 + `eval --json` 的 groundTruth=4 | expect 2→4，参考钥匙同步；判分实测化列入遗留 |
| F4 | **钥匙含幻觉轨迹**：`answers.sample.json` 的 session 轨迹是编造的（entityCount 35/9，真值 34/5），结构检查全过 | 轨迹实证复核 | session 判分新增 `transcript-verify`：逐条经真实调试协议重放、逐字段比对（见 §4） |
| F5 | **引擎 bug**：`debug/start` 的 `gameId` 在默认会话被静默忽略（协议预建 demo 会话），agent 以为在调 breakout、实际看 demo，不报错 | 双路复现（默认会话跑成 `niantu.demo.slimes`） | `start`/`restore` 按 `gameId` 重绑会话；测试 `debug: start binds gameId...` |
| F6 | **题面乱码**：Windows agent 工具链（PowerShell 输出码页 gb2312）把中文题面再编码成乱码，两组 agent 都"从 checks 反推题意" | 文件实为 UTF-8+BOM；乱在输出通道 | `--emit-blind` 导出 ASCII 转义（`\uXXXX`）题面，任何编码免疫 |
| F7 | **session 题前提未钉死**：`session-debug-ghost` 未指定 seed/tick，两组给出不同起点却都算对 | A2 用 seed 42、B2 用 seed 0 | 题面钉死 seed 0 |
| F8 | **题面与判分脱节**：`sokoban-solve` 声称"写脚本解谜"，参考解就嵌在题文件 `inputs` 里，零工作即通过 | 题文件原文 | 题面改为回归口径；填空式任务列入 v2 |
| F9 | 文档泄漏答案（design 提及死亡 tick 精确值） | 文档原文 | 去精确值 |
| F10 | **缺高上限任务**：全库没有创作/填空/开放题，天花板太低，多强的 agent 都是满分 | 30 题全过 | 列入 v2 路线 |

agent 侧难度自评（1-5）：`fix-sokoban-box` 两组一致最难（要读源码 ASCII 关卡图 + `box.C.R`
命名约定 + Cell/Position 双字段同改）；answer 组普遍 1-2。

## 4. 本轮新增：轨迹可验证化

session 判分原先是"自报游戏"——轨迹 JSON 是考生写的，`last-result` 检查只比对声称值与
`expect`（F2 下连 expect 都抄得到）。现在 `niantu eval` 对每条轨迹做 **transcript-verify**：

- 用真实调试协议（进程内 `DebugProtocol`）逐条重放 `method`+`params`；
- 声称结果与真实结果**逐字段比对**（方法不返回的编造字段容忍，报告列出；数值不一致即失败）；
- 复核结果进 checks（`transcript-verify`），不过即整题失败。

实证效果：参考钥匙的 2 条幻觉轨迹当场落网（修钥匙后 27/30 复位）；A/B 两组 6 条真轨迹全部
逐字段通过——**不管轨迹是用调试服务捕获还是从 CLI 推理构造，事实正确性现在是硬约束**。

## 5. 本轮新增：盲测导出与工作目录判分

把题库发给 agent 时不再裸发（F2/F6 的根治）：

```
niantu eval tasks --emit-blind <dir>          # 生成 agent 面题包
niantu eval tasks --answers a.json --work-dir <dir>   # 权威判分 + 读 agent 的修改
```

- `--emit-blind`：题面与工作面（`scenarios/`、`fixtures/`）原样，`checks` 剥离全部 `expect`
  值，JSON 全 ASCII 转义；**答案钥匙与参考答案不导出**。
- `--work-dir`：判分仍用权威题库的 checks（考生永远碰不到 expect），但 `scenarios/`、
  `fixtures/` 优先从工作目录解析——考生改的是副本，作弊面结构上不存在。

## 6. 验证

- 52/52 自测（新增 `transcript-verify`、`debug: start binds gameId`、`eval: blind bank...`）；
- 题库基线 27/30（3 个 fix-me 预期失败）保持，CI 锁不动；
- A/B 两组 6 条轨迹实证复核 6/6 通过；checks 完整性 4/4 clean；
- 三入口 AOT 零警告（版本随行）。

## 7. 遗留（列入 v2 路线）

1. **填空/创作式任务**（写脚本、改关卡、调手感）——真正拉高天花板的区分面；
2. **难度标定**：多档模型对照跑，产出题目难度/区分度参数（本实验每格 n=1，只能证伪"零区分"）；
3. `answer` 判分实测化（对提交值可运行复算的题，用 groundTruth 对账）；
4. F6 的另一半：给 agent 的作业说明里内置编码通道约定（`chcp 65001`/读文件工具）。

## 8. 后续落地（M9，2026-12-23）

上述遗留 1-3 已在 M9 落地，本文档同时是标定流水线的使用说明：

- **创作式任务 ×6**：`creative-script-*`（写脚本：解谜/拾宝石）、`creative-scenario-*`
  （改关卡：咬人幽灵/定时死亡）、`creative-tune-*`（调参数：恰好一口/精确得分）。
  工作产物走 `answerFile`（输入脚本）或 `<scenario>.base`（起始态）；参考解只在权威题库，
  `--emit-blind` 导出空 stub/起始态。
- **判分实测化**：`answer` 类提交值对账重算 groundTruth，静态 `expect` 只作题库健康信号
  （`keyMismatch` 进 `--diagnose`）。
- **难度标定流水线**：`tools/eval-calibrate.ps1 -RunRoot <runs> [-Bank tasks] [-Json]`
  ——输入 N 个 agent 作答目录（各含 `tasks/` + `answers.json`），输出判分矩阵、checks
  完整性、逐题难度（已答题通过率）与区分度（run 间极差）。

使用注意：

1. `-Bank` 必须指向**实验分发时**的权威题库——integrity 是相对它比对的；题库改版后跑
   历史 run 会把旧版 checks 误报为 TAMPERED（本实验的 4 个历史 run 即此情况）。
2. 未作答不计入难度；分题跑的 run 只在同题子集上可比。
3. 每格 n=1 只能证伪"零区分"；正式标定要多档条件 × 重复跑。
