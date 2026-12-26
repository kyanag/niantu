# niantu.games.brawler —— ② 横版清版动作小样「铁巷拳影」（v3-plan M17）

> 真身位于 `examples/games/Brawler/`（solution 外、显式注册形态），由
> `niantu new-game niantu.games.brawler --external --project-ref` 起手。验收线 **6/6**，
> 对应引擎版本 **v3.0.0**（v3 收口）。小样只做验收/实证，不承担缺口发现
> （引擎 `docs/requirements-breakdown.md` §4 对 ② 的浅表判决为「底座全备、无 ❗」，
> 本小样印证该判决，无新缺口）。

## 形态与玩法

双截龙2 量级单关卡竖切：640×180 卷轴街道（2 个 320×180 视口宽）、3 条伪深度 lane
（脚底 Y = 104 / 132 / 160）、Layer 3 全员带 `YSort { Mode = 0 }` 按脚底动态遮挡；
玩家 + 3 波共 8 名敌人（2 小兵 / 2 小兵 + 1 壮汉 / 1 壮汉 + 1 小兵 + 1 头目），
刷怪 lane 与 X 抖动只走 `SimRng`，生成状态全部进组件/资源快照；7 系统固定 tick 序。

| 键位（`ActionMap.Default()`） | 行为 |
| --- | --- |
| 方向键 / WASD | 左右移动 + lane 纵深上下移动（严格分 lane，相邻 lane 不互相命中） |
| Space / Z（`jump`） | 3 段近战连段（伤害 8 / 10 / 16，距离 23 / 26 / 29，窗口 14 tick）；第 3 段重击 |
| Enter / X（`confirm`） | 前冲（4 tick × 8px，冷却 24 tick） |
| Esc（`cancel`） | 长按防御：敌方命中伤害减半（向上取整） |

- **hitstop**：命中时置全局 `hitstop`（轻击 2 tick / 第 3 段 4 tick）；`hitstop.tick`
  倒数期间其余 6 个玩法系统全冻结（含输入/AI/刷怪），到 0 恢复；坐标与计时器零漂移。
- **波次推进**：`wave.spawn` 清空当前波后延迟 10 tick 刷下一波；第 3 波全灭置
  `stage = 1`（CLEAR）并发 `stage.clear`；玩家 HP 归零置 `stage = 2`（DOWN）。
- **相机与 HUD**：`camx` 跟随玩家夹取 `[0, 320]`；3 行 HUD 按相机反算保持屏幕固定，
  显示 HP / 波次 / 击杀 / 得分 / 连段 / 命中数 / hitstop。
- **工程要点**：命中盒 Y 高度 = 精灵高 + 2，lane 间距 28 > 16，因此纵深层次在判定与
  渲染两侧一致；路灯/木箱与角色同 Layer 3 + YSort，前后换 lane 会真实改变遮挡顺序。

## 验收线（2026-12-26）

- **确定性**：idle 600/seed0 `584f40e461f8d4ea`、三波清版 365/seed0 `0066ecece97280bb`、
  idle 200/seed42 `92d5463ec2c03637`（`play --headless` 与 `debug/continue` 同哈希）；
  5 道带输入题均进 `verify.ps1` 冻结表，`replay-brawler` 7 检查点（每 50 tick）逐哈希一致。
- **题库 6/6**：`answer-brawler-score`（score 3960）、`behavior-brawler-loop`
  （三波 8 杀 + 23 命中 + `frame-budget ≤16.6ms`，实测 1.59ms）、
  `behavior-brawler-combo`（3 段连段 + hitstop 4→1 期间按住右移位置冻结在 206）、
  `behavior-brawler-lane-front` / `behavior-brawler-lane-back`（`pixel` + `visibility=drawn`
  双向证明 YSort 前/后遮挡）、`replay-brawler`。
- **自检**：动作映射 7/7、640×180 街道、Layer 3 YSort、4 个 lane 道具、3 lane / 3 波 / 8 敌、
  连段伤害与 hitstop 递增、7 系统固定序。
- **整线**：`examples/games/verify.ps1` **132/132** 全绿（六款 solution 外小样，CI 双平台阻塞）。

## 结构与运行

- `BrawlerGame.cs` / `Components.cs` / `BrawlerState.cs` / `Systems.cs` / `Program.cs` /
  `SelfTest.cs`：本体、组件、规则与 `SimRng` codec、7 个系统、宿主自检。
- `tasks/`：6 道题 + `answers.sample.json` + `fixtures/`（365 tick 清版输入与 7 检查点回放、
  连段/hitstop 与前后 lane 输入）。

```powershell
dotnet build Brawler\Brawler.csproj
Brawler\bin\Debug\net10.0\Brawler.exe play                # SDL3 真机窗口
Brawler\bin\Debug\net10.0\Brawler.exe selftest            # 动作映射 / lane / 连段规则自检
Brawler\bin\Debug\net10.0\Brawler.exe run --ticks 365 --seed 0 --input tasks\fixtures\loop.inputs.json --shot out\stage.png --shot-scale 2 --json
Brawler\bin\Debug\net10.0\Brawler.exe eval tasks --answers tasks\answers.sample.json --json
powershell -File ..\verify.ps1                            # 六款小样整线验收
```
