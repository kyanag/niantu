# 兼容性契约（v1）

> 冻结于 2026-12-24（NuGet 全家桶 0.1.0，[migration-plan.md](migration-plan.md) §7 切片 C3）。
> 确定性合同、快照格式、回放格式是引擎对外的**稳定面**：包版本按 SemVer 演进（0.x 起步，
> 1.0.0 = 面稳定后锁），本契约独立于包版本走——破坏性变更必须递增对应格式版本并提供迁移，
> 不得以"小版本"偷渡。

## 1. 确定性合同

- **同 build + 同 seed + 同输入序列 → 同快照、同状态哈希**；支持面 = **Windows / Linux**（双平台
  CI 回归逐位一致）。**macOS 不支持、无支持计划**——2026-12-22 曾实测 macOS arm64 同哈希，
  仅作历史记录，不在合同面内；渲染/音频质量本就零入哈希，与平台支持无关。
- 状态哈希 = **FNV-1a 64**，输入是**规范化快照 JSON** 的 UTF-8 字节，输出小写 16 位 hex
  （`SnapshotSerializer.Hash` / `HashHex`）。诊断数据（事件流、draw list、渲染输出）
  **不入哈希**——渲染零入哈希是合同的一部分。
- 哈希算法是合同的一部分：换算法 = 破坏性变更（所有冻结哈希基线同时失效，必须显式版本化）。

## 2. 快照格式（`WorldSnapshot` 规范化 JSON，v1 / v2）

信封键序**固定**（顺序即合同，逐字节冻结于 `CanonicalFormatFrozen` 守门测试）：

```json
{"Version":1,"Tick":5,"RngState":7,"HeldActions":["move.left"],
 "Generations":[0,1],
 "Entities":[{"Id":1,"Generation":1,"Components":{"Name":{"Value":"p"}}}],
 "Resources":[{"Name":"score","Value":3}]}
```

- `Version` = **1**；出现 `Players`（玩家槽输入状态）时为 **2**；其中含 `Strengths`
  （按压强度）时为 **3**。
- 输入**条件字段**按键序插在 `HeldActions` 与 `Generations` 之间：`Pointer`、`Analogs`、
  `Touches`、`Players`——**非默认才写**（指针在原点且无按压/无模拟量/无触点/无玩家槽状态时
  整键省略），所以不碰这些通道的快照**逐字节不变**（对 v1/v2/v3 同一规则）。
- `Players[]` = `{"P":槽号,"Held":[...],"Analogs":{...},"Strengths":{...}}`，按 `P` 升序、
  `Held` 按字典序、两个字典按名字排序；`Strengths` 只存偏离按住默认值（255）的条目
  （`Version` 3 的标志）。写出条件：槽 ≥ 1 有输入状态**或**任一按压强度非默认，且此时
  **含槽 0 的完整逐槽状态**——同一动作被多槽并持也能精确重建。`HeldActions` 仍是全槽并集。
- 实体 = `{Id, Generation, Components}`；组件按**名字**成键，值是该组件的规范化 JSON，
  组件字段序 = 类型声明序；`Generations` 与实体 `Generation` 一一对应。
- `HeldActions` 按字典序；`Resources` 按名字排序。

**演进规则**：键名、键序、字段序属于合同。新增/改名必须递增 `Version` 并保留 v1 读取路径
（或提供迁移器）。**版本门已随 v2 落地（2026-12-25），v3 同规则**：读取方接受 `Version`
1|2|3、其余 fail fast（`SnapshotSerializer.FromJson`）；v1 读取路径 = 无 `Players` 时全输入
归共享槽 0；v2 读取路径 = 条目无 `Strengths` 时按住默认满格。

**资源值是增量面**：`Resources[].Value` 的规范 JSON 由各资源自己的 codec 定义（如
`TilemapData` / `TilemapLayers`）。新增资源 codec 是**增量**（新资源名 + 新值形状，不改 v1
信封、不动既有资源的字节）；既有资源的值形状变更才属于版本变更。锚点：`TilemapRules`
（`TilemapData` canonical JSON 逐字节）/ `TilemapLayersRules`（`TilemapLayers` canonical JSON）。

## 3. 回放格式 v1（`ReplayFile` JSON）

键序**固定**（守门测试 `ReplayFormatFrozen`）：

| 键 | 语义 |
|---|---|
| `game` | 游戏 id（回放按 id 在注册表里绑游戏） |
| `seed` | RNG 种子 |
| `startTick` | 起点 tick（0 = 从种子开局） |
| `startSnapshot` | `startTick > 0` 时必填：起点的规范化快照 JSON |
| `finalTick` | 终点 tick |
| `stoppedBy` | 停止原因（可空） |
| `finalHash` | **必填**：终点状态哈希（16 位 hex）——回放 = 重放并验哈希 |
| `systems` | 显式系统清单（空 = 游戏默认调度） |
| `inputs` / `pointerInputs` / `analogInputs` / `touchInputs` / `strengthInputs` / `relativeInputs` / `textInputs` | 输入脚本七通道 |
| `checkpoints` | `[{tick, hash, snapshot}]`，逐点验哈希（可空） |

输入事件（`inputs` / `analogInputs` 的元素）带**可缺省** `player` 键（0 = 共享键鼠触槽，
省略不落字节——单人回放逐字节不变；1..7 = 手柄玩家槽，2026-12-25 起）和 `echo` 键
（按键重复标记，状态不变、只落每 tick 的 echo 边沿；省略不落字节）。

B 档新增三数组（2026-12-25，包 0.5.0）：`strengthInputs`（动作强度 0..255，偏离满格才
有意义）、`relativeInputs`（鼠标相对位移 dx/dy，逻辑像素）、`textInputs`（文本合成提交，
含 IME）。新键按"必须可缺省"的演进规则加入：旧回放缺这些键 = 空，照常可读；键序由
`ReplayFormatFrozen` 守门测试冻结。

**演进规则**：键名与语义属于合同；新增键必须可缺省（旧回放仍能读），改名/删除 = 版本变更。

## 4. 冻结锚点

- `tests/Niantu.Tests`：`CanonicalFormatFrozen`（快照字节 + 哈希基线）、`ReplayFormatFrozen`
  （回放键集）。
- `tasks/behavior-hash-lock.json`：任务级确定性合同锁（哈希变更必须是显式版本化决定）。
- 哈希基线示例：demo 120/seed42 = `56807fc7fc3d1707`；200/seed42 + 输入 = `3540e32c5b1fd5ae`；
  脚手架游戏 200/seed42 = `cb52dcf2b8b0df2a`；星夜灯塔 idle 300/seed0 = `d68d2746eacf0c90`。
