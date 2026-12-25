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
| **3 游戏特化** | 某个**具体游戏**的设计决策：数值、关卡、剧情、专属规则 | **只能 `examples/`**（`examples/games/` + `examples/external/`）或仓库外的游戏项目 | 不打包、不交付 |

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

## 现状与口径的已知差异（待销账）

- ~~**平台运动学约定**（`OneWaySolid` / `AutoMover` / `Collision.OneWayLand` / `MoverSystem`）
  按本文口径属层 2，但住在 `Niantu.Std2D`（层 1）。~~ **已销账（2026-12-25，包版本 0.9.0）**：
  四件迁入层 2 `Niantu.Genres.Platformer`；`Collision.OneWayLand` 更名
  `PlatformerCollision.OneWayLand`（层 2 的类不挂在层 1 的 `Collision` 门面上）。
  调用方更名 + 加 `using Niantu.Genres.Platformer;` 即可（`niantu-games` 用的是游戏侧自写实现，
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
