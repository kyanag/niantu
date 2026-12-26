# niantu.games.lifesim —— ① 生活模拟小样「晴坪农场」（v3-plan M16）

> 真身位于 `examples/games/LifeSim/`（solution 外、显式注册形态），由
> `niantu new-game niantu.games.lifesim --external --project-ref` 起手。验收线 **5/6**，
> 对应引擎版本 **v2.6.0**。地图切换约定第三用户（差距表 #1 便利件候选终局评估）；
> 小样只做验收/实证，不承担缺口发现（引擎 `docs/requirements-breakdown.md`）。

## 形态与玩法

星露谷 2–4 屏农场量级竖切：三张 40×24 瓦片地图（农场 / 镇 / 矿洞，各 2 层），
每图 320×180 视口相机跟随；耕种闭环 + 日循环 + 采矿售卖。随机只走 `SimRng`（品质 0/1/2），
固定 tick 序，生成状态全部进快照。

| 键位（`ActionMap.Default()`） | 行为 |
| --- | --- |
| 方向键 / WASD | 四向移动（逐轴瓦片碰撞）；走上传送门切图 |
| Space / Z（`jump`） | 农场上下文工具：开垦 → 播种 → 浇水 → 收获 |
| Enter / X（`confirm`） | 镇上出售作物/矿石、购买种子；矿洞敲矿石（2 击） |
| Esc（`cancel`） | 提前入睡（推进日循环） |

- **耕种闭环**：12 块地（3×4）；开垦 -4 体力、播种 -3 体力并消耗 1 包种子（SimRng 品质）、
  浇水 -2 体力；浇水每 tick 累计 `WaterTicks`，8 tick 发芽（Stage 3）、20 tick 成熟（Stage 4）；
  收获 -1 体力，覆盖品质加成 `qualityBonus`，地块回到已开垦（Stage 1）。
- **日循环**：120 tick 自动日切或 Esc 入睡；黎明恢复 100 体力、清空所有地块浇水标记、
  矿洞矿石复活（他图状态照常推进）。
- **三图切换**：`portal_farm_to_town` / `portal_town_to_farm` / `portal_town_to_mine` /
  `portal_mine_to_town`，镇上设 `shop_bin`（售卖：作物 10 + 品质加成 + 矿石 8）与
  `shop_seed`（5 金买 1 包种子）。

## #1 地图切换约定第三用户对账（便利件候选终局）

三用户逐条对账（`examples/map-switch` spike → ⑥ `Arpg` → ① `LifeSim`）：

| 约定 / 样板 | spike（farm↔mine） | ⑥ Arpg（town↔dungeon） | ① LifeSim（farm/town/mine） |
| --- | --- | --- | --- |
| map-local 坐标 | ✅ | ✅ | ✅ + `LifePositions` 逐图**安全返回点**（防出口乒乓，只有不压门时记录） |
| `MapId` 过滤 | 2 系统 | 5 系统 | 3 系统（工具/交互/传送），语义按类型分流 |
| `map.visibility` 末序同步 | 简单相等 | 叠加死活/拾取隐藏 | 叠加玩家 `LifeMapId` 同步；矿石复活靠日切不靠隐藏 |
| 换渲染层 + 传送 + `map.entered` | ✅ | ✅ | ✅ + 目标图安全坐标恢复 |
| 他图状态持续 tick 进快照 | 作物/巡逻 | 掉落/怪潮 | 作物生长、日切浇水复位与矿石复活 |

⑥ 记账的三处样板在 ① 的复现与分化：① `MapId` 过滤在三个系统按玩法语义分流（无机械重复）；
② `map.visibility` 的附加条件从「死活/拾取」变为「玩家当前图标签」，无法做成单一谓词；
③ `camera.follow` 三图统一 clamp，`hud.sync` 随相机反算屏幕坐标，与 ⑥ 城镇固定相机 + HUD 投影耦合不同。

**终局结论：不上提便利件，维持游戏侧并留档三用户约定与差异（#1 便利件候选销账）。**
收敛的是约 8 行的 `Sprite.Visible = (MapId == 当前图)` 同步循环与「换图 = 换瓦片层 + 传送 +
`map.entered`」约定；各用户在地图数（2/2/3）、返回坐标策略（固定入口 vs 逐图安全点）、
可见性附加谓词、相机策略、瓦片变更（spike 翻地 / Arpg 程序生成 / LifeSim 静态+日切复位）
上全部分化。按 layering.md「立口径、惰性拆」，不建 `TilemapRenderLayer` 偏移或 `MapScope`
空壳，不为统一命名重构四份现存代码；若日后出现第四个同构多图游戏再按上提流程评估。

## 结构与运行

- `LifeSimGame.cs` / `Components.cs` / `LifeSimState.cs` / `Systems.cs` / `Program.cs` / `SelfTest.cs`：
  本体、组件、自定义资源 codec（`LifePositions`、`SimRng`）、9 个系统与宿主自检。
- `tasks/`：6 道题 + `answers.sample.json` + `fixtures/`（含 545 tick 全闭环回放）。

```powershell
dotnet build LifeSim\LifeSim.csproj
LifeSim\bin\Debug\net10.0\LifeSim.exe play                 # SDL3 真机窗口
LifeSim\bin\Debug\net10.0\LifeSim.exe selftest             # 动作映射 / 三图 / 资源自检
LifeSim\bin\Debug\net10.0\LifeSim.exe run --ticks 545 --seed 0 --input tasks\fixtures\loop.inputs.json --shot out\farm.png --shot-scale 2 --json
LifeSim\bin\Debug\net10.0\LifeSim.exe eval tasks --answers tasks\answers.sample.json --json
powershell -File ..\verify.ps1                            # 六款小样整线验收（当前 132/132）
```

## 验收线（2026-12-26）

- **确定性**：idle 600/seed0 `42cb3fd0cf05bf42`、耕种+三图闭环 545/seed0 `bab2090a6260e6b9`、
  idle 200/seed42 `9da8cb94b026697c`（`play --headless` 与 `debug/continue` 同哈希）；
  5 道带输入题均进 `verify.ps1` 冻结表，`replay-lifesim` 10 检查点逐哈希一致。
- **题库 6/6**：`answer-lifesim-harvest`、`behavior-lifesim-loop`（闭环因果链 + `frame-budget ≤16.6ms`，
  实测 4.397ms）、`behavior-lifesim-mapswitch`（离图生长 + 逐图安全点 + `visibility`/`pixel`）、
  `behavior-lifesim-crop-stage`（8/20 tick 阶段 + SimRng 品质）、`behavior-lifesim-day-cycle`、`replay-lifesim`。
- **自检**：动作映射 7/7、三张 40×24 瓦片图、12 地块 + 6 矿石、4 门 + 2 商店、逐图坐标与日长。
- **整线**：M16 验收时 `verify.ps1` 109/109（平台跳跃 / 星夜灯塔 / 刷宝 ARPG / 队伍 RPG /
  晴坪农场）；当前六款整线 **132/132**，见 `examples/games/README.md`。
