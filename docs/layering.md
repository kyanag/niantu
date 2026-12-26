# Niantu 代码分层：三层结构与边界纪律

> 一句话：代码分三层——**引擎核心 / 游戏类型通用件 / 游戏特化**。
> 前两层住本仓库（随 NuGet 包面交付）；第三层**只允许以 `examples/` 形态留在仓库**，
> 其他形态一律禁止。边界由 CI 守门测试机器化（`tests` 的 LayerBoundaries）。

## 为什么需要这份说明

[scope.md](scope.md) 定义了"引擎为哪些游戏服务"，[design.md](design.md) 定义了技术规范；
本文回答的是**代码放在哪**。没有这条纪律，游戏特化代码会顺着"内置游戏"慢慢渗进引擎库，
最后引擎被第一款游戏的设计决策绑架——这正是 scope.md 要拒绝的"功能完整性绑架"的游戏侧版本。

## 三层定义

| 层 | 定义 | 归宿 | 交付 |
| --- | --- | --- | --- |
| **1 引擎核心** | 与游戏类型无关的底座：确定性 tick / ECS / 快照回放 / 事件因果 / watch、资产管线、输入、渲染适配、调试协议、评测、宿主 | `src/`（除 `Niantu.Genres`） | NuGet 包面 |
| **2 游戏类型通用件** | 某一游戏类型的**业内通用做法**的抽象：参数化的"做法"，不含任何内容 | `src/Niantu.Genres/`，内部 `Niantu.Genres.<Genre>` | NuGet 包面 |
| **3 游戏特化** | 某个**具体游戏**的设计决策：数值、关卡、剧情、专属规则 | **只能 `examples/`**（`examples/games/` + `examples/external/`）或仓库外的游戏项目；六款 v3 小样现住 `examples/games/`（solution 外、显式注册、`<IsPackable>false</IsPackable>`，CI 跑 `examples/games/verify.ps1`） | 不打包、不交付 |

类型名以 scope.md 的六类为准：`Platformer` / `BeatEmUp` / `LifeSim` / `Rpg` / `Vn` / `Arpg`。

**层 2 与层 3 的分工示例**（同一款 VN 游戏里）：打字机文本、对话框、选项焦点、回看环是层 2；
「星夜灯塔」的四结局、台词、路线是层 3。同一款平台跳跃游戏里：重力/可变跳高/单向平台是层 2；
马里奥的手感参数、关卡布局是层 3。

## 分类判据（裁决口径）

1. **换个同类型游戏还需要吗？** 需要且做法一致 → 层 2；只对这一款有意义 → 层 3。
2. **机制 vs 内容**：层 2 是机制/结构（参数化的做法），层 3 是内容/数值/设计决策。
   两者混在一份代码里就拆开——机制上提，参数从游戏侧注入。
3. **上提门槛（第二用户规则）**：从一款游戏里长出来的代码先按层 3 对待，等第二个真实用例
   出现、或确证是业内标准做法，才提为层 2。防止把第一款游戏的特化误抽象成"通用件"。

反向判据（**下沉**）：层 2 里某件东西被两种以上类型需要、且与类型语义无关时，评估下沉进
层 1（`Std2D` 是这类"类型无关 2D 件"的家）。

## 依赖方向（CI 守门）

```
层 1 (src/*, 除 Niantu.Genres)   ←   层 2 (src/Niantu.Genres)   ←   层 3 (examples/games/*)
```

- 层 1 任何工程**不得**引用 `Niantu.Genres` 或 `examples/` 下的任何工程。
- 层 2 只能引用层 1（Abstractions / Core / Std2D / CodeGen），**不得**引用任何游戏工程或宿主库。
- 层 3 只能被 `Niantu.Cli.App` / `Niantu.Play.App` / `Niantu.Debug.App`（内置体验的薄壳）
  与 `Niantu.Tests` 引用；引擎库引用层 3 是边界破坏。
- 层 3 `IsPackable=false`：游戏特化代码不进包面。
- 模拟侧代码（含层 2、层 3）延续 design §3.1 纪律：不引用宿主层（Platform.SDL3 / Play / Cli /
  Debug / Eval），仿真数学合同（无超越函数）对层 2 同样生效。

守门测试：`tests/Niantu.Tests` 的 `LayerBoundaries`（解析 csproj 引用图 + 物理位置 +
`IsPackable`）。绕过守门的改动属于边界破坏，不是守门的遗漏。

## 题库口径（tasks/）

评测题按"**断言编码的是什么**"分账：

- 断言**引擎语义**（哈希稳定、回放确定、watch/事件因果、渲染可见性……）→ 留 `tasks/`，
  用哪个游戏当载具无所谓；
- 断言**游戏设计事实**（breakout 300 分、sokoban 推 5 箱、特定死亡 tick……）→ 跟游戏走，
  挪 `examples/games/tasks/`，由示例游戏自己的回归线跑。

执行节奏：**立口径、惰性拆**——动到哪条拆哪条，不单独开工。

## 上提流程（层 3 → 层 2 → 层 1）

1. **层 3 → 层 2**：游戏仓库里长出的机制被第二款同类型游戏真实需要（或确证是业内标准做法）时，
   抽成参数化实现进 `Niantu.Genres.<Genre>`，游戏侧只剩参数与内容。
2. **层 2 → 层 1**：被两种以上类型需要、且与类型语义无关的件，下沉 `Std2D` 等层 1 工程。
3. 每次上提都是重构：调用方同步瘦身，不留"复制一份在游戏侧"的双真身。

**② 小样复核（2026-12-26，M17）**：`niantu.games.brawler`「铁巷拳影」的 lane 语义、3 段连段、
hitstop 冻结与波次编排全部落层 3（🎮 游戏侧）；底座 `YSort` / AABB / `SimRng` / 相机已够用，
无第二用户撞同一机制，**未触发新上提候选**。

### ⑤④ 上提评估（2026-12-26，M15，#3/#4 终局结论）

第二用户规则已触发（⑤ `examples/games/Vn`「星夜灯塔」+ ④ `examples/games/Party`「星痕同行」），
按上提流程对账两份游戏侧实现（完整对照表见 `examples/games/Party/README.md`）：

- **同构（最小状态核）**：Mode（reading/choosing/backlog/closed）、Line + Reveal 游标、
  上升沿输入锁、2 字/tick 打字机 + 首击跳全句、6 行字符串回看环——约 60 行简单状态，
  且 Reveal/L1..L6 本就是快照状态。
- **发散（决定形态的表面）**：内容载体（⑤ C# 静态 `VnScript.Nodes` vs ④ `Niantu.Content`
  JSON 表 + 门槛/效果字段）、分支导航（⑤ 引擎 `UiInteraction.SetFocus`/`UiLayout` vs
  ④ 任务/flag 谓词过滤索引）、节点入场效果（⑤ 存档点/结局/立绘 vs ④ 任务阶段/flag 集）、
  世界耦合（⑤ 独立 VN vs ④ NPC 邻近触发 + 对话期间冻结世界）、文本呈现（⑤ CJK 字库图集
  vs ④ 8×8 位图 + 32 字截断）。

**终局判决：不整体上提，维持游戏侧并留档差异（#3/#4 销账）。** 共同核不足以构成跨类型
惯例件；真正稳定的接口在数据格式层（§6：ink/Yarn 等叙事 DSL/JSON 并存，无引擎 API 层事实标准），
不创建空壳 `Niantu.Genres.Narrative`。若未来第三款对话密集游戏出现同一收敛形态，再按本流程
重构上提并同步瘦身两份调用方，不留双真身。

### 地图切换三用户对账（2026-12-26，M16，#1 便利件候选终局）

差距表 #1 的地图切换约定已有三份真实用例：`examples/map-switch` spike（farm↔mine）、
⑥ `examples/games/Arpg`（town↔dungeon）、① `examples/games/LifeSim`（farm/town/mine，完整对照表见
`examples/games/LifeSim/README.md`）。五条约定全部稳定成立；⑥ 记账的三处重复样板在 ① 复现且分化：
`MapId` 过滤从机械重复转为按玩法语义分流、`map.visibility` 附加谓词从「死活/拾取」变为
「玩家当前图标签」、相机/HUD 从「城镇固定 + 投影反算」变为「三图统一 clamp + HUD 反算」，
且 ① 新增逐图安全返回坐标（仅非压门时记录，防出口乒乓）。

**终局判决：不上提便利件，维持游戏侧并留档三用户约定与差异（#1 销账）。** 收敛核仅约 8 行
`Sprite.Visible = (MapId == 当前图)` 同步循环与「换瓦片层 + 传送 + `map.entered`」约定；
地图数、返回坐标策略、可见性谓词、相机策略、瓦片变更（翻地 / 程序生成 / 静态+日切复位）全部分化，
统一成 `Niantu.Std2D` 便利件（如瓦片层偏移或 `MapScope`）需要重构四份现存代码以统一命名与谓词，
代价大于收益，违背「立口径、惰性拆」。与 §6 外部佐证（多场景 API 形态各异、瓦片网格锚定世界原点）
一致。若日后出现第四个同构多图游戏再按本流程评估。

## 现状与口径的已知差异（待销账）

- ~~**平台运动学约定**（`OneWaySolid` / `AutoMover` / `Collision.OneWayLand` / `MoverSystem`）
  按本文口径属层 2，但住在 `Niantu.Std2D`（层 1）。~~ **已销账（2026-12-25，包版本 0.9.0）**：
  四件迁入层 2 `Niantu.Genres.Platformer`；`Collision.OneWayLand` 更名
  `PlatformerCollision.OneWayLand`（层 2 的类不挂在层 1 的 `Collision` 门面上）。
  调用方更名 + 加 `using Niantu.Genres.Platformer;` 即可（`examples/games` 用的是游戏侧自写实现，
  不受影响）。
- `niantu new-game`（in-repo 模式）生成的游戏落在 `examples/games/Niantu.Games/`，
  即层 3 的家；仓库外模板（`--external`）是层 3 的推荐形态。
- 内置示例游戏（`niantu.demo.slimes` / `niantu.games.breakout` / `niantu.games.sokoban`）
  随 `niantu` / `niantu-play` / `niantu-debug` 三个 App 交付内置体验——这是**薄壳搭车**，
  不改变它们的层 3 身份。

## 与其他文档的关系

- 目标游戏类型与能力边界：[scope.md](scope.md)
- 技术规范与稳定面：[design.md](design.md)（§3.1 不可破坏的纪律、§3.2 稳定面）
- 仓库外交付形态：[migration-plan.md](migration-plan.md)（外部游戏 = 层 3 的推荐形态）
