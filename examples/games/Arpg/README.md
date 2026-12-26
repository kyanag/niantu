# niantu.games.arpg —— ⑥ 刷宝 ARPG 小样「烬火地牢」（v3-plan M14）

> 真身位于 `examples/games/Arpg/`（solution 外、显式注册形态），由 `niantu new-game niantu.games.arpg --external --project-ref`
> 起手（引擎开发期七件套项目引用；出包后可换 `PackageReference`）。验收线 **3/6**，对应引擎版本 **v2.4.0**。
> 小样只承担验收/实证职责，不承担缺口发现（见引擎 `docs/requirements-breakdown.md`）。

## 形态与玩法

种子化地牢（100×100 格双层瓦片，9 个随机房间 + 连通走廊）+ 刷怪 + 词缀掉落 + 装备比对换装 +
城镇/地牢双图 + HUD 与小地图状态投影；暗黑2 量级单区域竖切。

| 键位（`ActionMap.Default()`） | 行为 |
| --- | --- |
| 方向键 / WASD | 四向移动（逐轴瓦片碰撞，最近面推出） |
| Space / Z（`jump`） | 范围攻击（24px 内最多 8 个目标，伤害 = 2 + 装备战力） |
| Enter / X（`confirm`） | 拾取最近掉落并自动比对换装；城镇商人处回血 |
| Esc（`cancel`） | 地牢回城传送点（地图切换约定第二路径） |
| 鼠标滚轮上（`wheel.up`） | 地牢触发**怪潮**：补满到 §3 规格上限 80 怪 + 200 地面掉落（#2 规模交叉对照） |

刷宝闭环：刷怪 → `loot.dropped`（`SimRng` 抽 `Niantu.Content` 词缀表 id 引用）→ 拾取鉴定 →
比对当前装备战力 → 更强则 `item.equipped` → 回城补给 → 再刷。地牢闭环：城镇传送门进图 →
种子化房间探索（普通怪 dominant-axis 追击 / 精英 `GridPathfinder` 确定性 A*）→ 精英/Boss 战 →
传送点或回城门出图。地牢与城镇实体全程 tick 并进快照，跨图状态保留。

## 三件顺带实证（既有判决落地，不立新缺口）

1. **#5 小地图投影落地**：`Projection.cs` 的 `hud.project` 是调度序最后一个系统，把生成房间矩形、
   活体怪物点位、玩家点位投影成 HUD 精灵（36 条房间轮廓 + 80 个敌人点槽 + 玩家点 + 面板），
   并叠加相机偏移以便在 `FrameExtractor` 减相机后固定于屏幕右上角（244,4）72×72 区域。
   完全按数据画图标，不做第二视口——`behavior-arpg-minimap` 锁住 `visibility`/`pixel`/投影坐标；
   结论：**状态投影方案成立，#5 落地销账**；仅在投影不够用时重开"第二视口"立项。
2. **#1 地图切换约定第二用户记账**：沿用 `examples/map-switch/README.md` 五条约定
   （map-local 坐标 + `ArpgMapId` 过滤 + `map.visibility` 调度序最后同步 + 换渲染层/传送 +
   他图状态持续 tick 进快照）；第六/① 生活模拟为第三用户。本游戏记账到的重复样板：
   - `ArpgMapId` 过滤散落在 `door.switch` / `combat.attack` / `loot.pickup` / `monster.ai` / `wave.spawn`；
   - `map.visibility` 需与 `Sprite.Visible` 死活/拾取状态合并判断（本游戏多了死亡与已拾取隐藏）；
   - HUD 投影需随相机反算屏幕坐标，与地图切换的相机复位耦合。
   这些是**便利件候选的记账证据**，按第二用户规则不主动上提。
3. **#2 规模交叉对照**：真实游戏通过 `wheel.up` 拉到 §3 上限负载（80 怪 + 200 掉落 + 100×100 地牢），
   与 `examples/scale-stress` 全上限合成负载（80 怪 + 200 掉落 + 128×128 双层地牢）对照，
   同一 `frame-budget` 合同线（tick + 提交合计 ≤ 16.6ms，M13 起阻塞）：

   | 指标（tick 1200，seed 42） | `scale-stress` 合成负载 | `niantu.games.arpg` 真游戏负载 |
   | --- | --- | --- |
   | 同屏怪 / 地面掉落 | 80 / 200（全部挤在视口） | 80 + 初始 24 / 200 + 初始 24（分布 9 房间，随相机开窗） |
   | 实体总量（终态） | 281 | 516（含 36 房间轮廓 + 80 敌人点槽 + 8 HUD） |
   | 均 tick + 帧提交合计 | ~2.7 ms | ~3.8 ms（分项约 2.0 + 1.8；合同线 16.6ms，余量 ~4×） |
   | draw calls | 503 | 597（含 250 HUD 文本字形 + 投影精灵；回归锁 ≤ 900） |
   | 事件总量 | 720 | 459（回归锁 ≤ 800） |
   | 快照 + 回放 | 752,836 bytes | 1,240,815 bytes（`tasks/fixtures/arpg.replay.json`，每 300 tick 一检查点） |

   结论：真游戏负载在 HUD/minimap 投影与精英 A* 额外开销下仍在合同线内，与合成基准同量级；
   **#2 规模守门在真实游戏侧兑现**。

## 结构与运行

- `ArpgGame.cs` / `Components.cs` / `ArpgResources.cs` / `Systems.cs` / `Projection.cs` /
  `Program.cs` / `SelfTest.cs`：游戏本体、内容表、系统、投影与自检；词缀表通过 `Niantu.Content`
  的 `{ "rows": [...] }` 契约加载（环境数据，不进快照，状态只存 affix id 引用）。
- `tasks/`：6 道题 + `answers.sample.json` + `fixtures/`（输入脚本与规模回放）。

```powershell
dotnet build Arpg\Arpg.csproj
Arpg\bin\Debug\net10.0\Arpg.exe play                   # SDL3 真机窗口
Arpg\bin\Debug\net10.0\Arpg.exe selftest               # 动作映射 / 内容表 / 投影槽自检
Arpg\bin\Debug\net10.0\Arpg.exe run --ticks 200 --seed 0 --shot out\arpg.png --shot-scale 2 --json
Arpg\bin\Debug\net10.0\Arpg.exe eval tasks --answers tasks\answers.sample.json --json
powershell -File ..\verify.ps1                         # 六款小样整线验收（当前 132/132）
```

## 验收线（2026-12-26）

- **确定性**：idle 600/seed0 `3e5d42efac200e00`、速通闭环 200/seed0 `0f9b374a00f44ea0`、
  idle 200/seed42 `59c62c589ff924db`（`play --headless` 与 `debug/continue` 同哈希）；
  5 道带输入题均进 `verify.ps1` 冻结表，1 题 `replay` 逐检查点同哈希。
- **题库 6/6**：`answer-arpg-loop`（装备战力问答）、`behavior-arpg-loop`（刷宝闭环因果链）、
  `behavior-arpg-minimap`（#5 投影可见性/像素/坐标）、`behavior-arpg-mapswitch`（#1 跨图状态保留）、
  `perf-arpg`（#2 规模与合同预算）、`replay-arpg`（规模快照/回放）。
- **自检**：动作映射 8/8 绑定、词缀表 4 行且 id 唯一、36 房间轮廓 + 80 敌人点槽。
- **整线**：M14 验收时 `verify.ps1` 64/64（平台跳跃 + 星夜灯塔 + 刷宝 ARPG）；当前六款整线 **132/132**，见 `examples/games/README.md`。
