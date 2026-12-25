# examples/scale-stress —— 规模基线与性能预算守门（差距表 #2 的基准）

> 一句话：按 [docs/requirements-breakdown.md](../../docs/requirements-breakdown.md) §3 的规格参数
> 搭**全上限合成负载**（同屏 80 怪 + 200 掉落 + 128×128 双层地牢），把"60fps = 每 tick 16.6ms"
> 变成可重复测量、可守门的数字。题组即基准命令；行为/回放锁 + perf 合同线**全部阻塞**（M13 起，触线即 CI 红灯）。

## 负载口径（规格 → 世界）

| 规格参数（§3） | 本世界的落法 |
| --- | --- |
| 同屏怪 30–80 | **80 只**（上限）全在 320×180 竞技场内：追击/游荡 AI + 逐轴瓦片碰撞 + 宽相分离（每 tick 重建 `SpatialHash`，281 体 + 每怪一次区域查询） |
| 地面掉落物 50–200 | **200 件**（上限）同屏：Age/Ttl churn（Ttl 600，到期重定位 + `loot.expired` 事件） |
| 地牢 100×100 格以上 | **128×128 格双层瓦片**（地板 + 墙/柱）：地图大于视口，相机开窗——大图小窗的真实形态 |
| 60fps = 每 tick 16.6ms | `perf-scalestress` 以 `frame-budget` 检查每帧合同预算（均 tick + 帧提交合计 ≤ 16.6ms，M13 起阻塞）+ drawCalls/事件回归锁；`tools/scale-bench.ps1` 汇总"合计/帧"对 16.6ms 合同线 |
| 战斗/事件面 | 每 30 tick 一次范围攻击（宽相查询 192px 区域、最多 8 目标），hit/died 事件流进事件预算 |

全程确定性：实体散布为纯算术、AI 随机只走 `SimRng` 合同、查询结果 id 升序。快照 = 281 实体 + 128×128×2 瓦片。

## 回归线（`tasks/`，CI 守门）

| 任务 | 锁什么 | CI |
| --- | --- | --- |
| `behavior-scalestress` | 固定哈希 `dc376dd86a6ae2e6`；`loot.expired` 恰 400（可推导）、`hit` 218、`m00.Monster.Hp=2` | 阻塞 |
| `replay-scalestress` | 规模快照/回放逐检查点同哈希（`fixtures/scalestress.replay.json`，每 300 tick 一检查点） | 阻塞 |
| `perf-scalestress` | **每帧合同预算 ≤ 16.6ms**（`frame-budget` = 均 tick + 帧提交合计，M13 收紧）+ drawCalls ≤ 600、事件 ≤ 800（回归锁） | 阻塞 |

`behavior-scalestress` 的 400 计数同时是 **eval 事件计数截断缺陷的回归线**（修复前 `events`/
`event-budget` 被 `limit ?? 50` 静默截在 50——轻载题从未超过 50 所以一直没暴露；已修，
`DebugSession.Events` 的 50 默认保留给调试面，计数方显式传无界 limit）。

## 基准快照（2026-12-25，参考机，Debug 构建，tick 1200）——观察期留档

| 指标 | 实测 | 预算线（宽，防抖） | 合同线 |
| --- | --- | --- | --- |
| 模拟吞吐 | ~1660–1700 tick/s（均 tick 0.59–0.60ms） | ≥ 200 tick/s | 均 tick ≤ 16.6ms |
| 模拟总时长 | ~700–725 ms | ≤ 6000 ms | — |
| draw calls | 503（= 253 瓦片 + 250 精灵；31 体被遮挡剔除——怪物叠罗汉时画列表剔除生效） | ≤ 600 | — |
| 渲染提交 | 1.2–2.1 ms | ≤ 50 ms | 与 tick 合计 ≤ 16.6ms |
| **合计/帧** | **~1.8–2.7 ms** | — | **≤ 16.6ms（余量 6–9×）** |
| 事件总量 | 720（400 churn + 320 战斗） | ≤ 800 | — |
| 快照 + 回放 | 752,836 bytes（`fixtures/scalestress.replay.json`，ARPG 规模规范快照的真实尺寸） | — | — |

预算口径：**合同线阻塞**（2026-12-25 M13 兑现，v2.3.0）——`frame-budget` ≤ 16.6ms 触线即 CI 红灯；
宽线三项（吞吐/时长/提交 ≤ 50ms）随观察期退役（上表"预算线"列是宽线时代的留档），drawCalls/事件
回归锁沿用。数字出处 = `tools/scale-bench.ps1` 的输出（eval 的 op 类 check 汇报 `measured` 原始
测量值 + `frame-budget` 的 tickMs/submitMs 分项）。

```powershell
dotnet build examples\scale-stress\ScaleStress.csproj
powershell tools\scale-bench.ps1                # 基准表
dotnet examples\scale-stress\bin\Debug\net10.0\ScaleStress.dll eval examples\scale-stress\tasks --json
```

同一 exe 是完整 `niantu` CLI 面；`run --shot out.png` 可看竞技场画面（80 红 + 200 黄同屏）。
