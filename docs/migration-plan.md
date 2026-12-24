# 交付形态迁移实施计划（B 派路线）

> 状态：**已完成**（2026-12-24；[design.md](design.md) §8.2 迁移三件事的实施拆解）。进度：切片 5 / 5 已完成——第 2 件事（外部游戏注册）交付收口，后续两件的接口位见 §4。
> 顺序：**2 → 3 → 1**——外部游戏注册 → 仓库外脚手架 → NuGet 打包。本文详拆第 2 件事，第 3/1 件只留接口位。
> 选型（2026-12-24）：注册机制定**宿主入口显式注册 API**；不用运行时反射扫描，source generator 留作后补（理由见 §2）。

## 0. 为什么是这个顺序

| 顺序 | 依据 |
| --- | --- |
| 2 先行 | 第 3 件依赖它（生成的骨架要写显式注册行）；第 1 件不阻塞任何人（§8.2 自己写了 `PackageReference` **或项目引用**接入）。三件里唯一有选型、牵动 NativeAOT / `--game` 分发 / 会话绑定，先拆不确定性 |
| 3 随后 | 注册 API 定型后基本是体力活（照抄 in-repo 脚手架三件套 + 一行注册），做完 §8.2 验收线即可整线走通 |
| 1 收尾 | 版本策略与"快照格式 v1"稳定面一起冻结——应发生在外部 API 面被两个小样（Platformer / 星夜灯塔）搬出去验证之后；先打包再改注册 API 会让包版本白 churn |

## 1. 背景与前提

- **现状**：游戏编译期注册进 `GameCatalog` 静态表（`src/Niantu.Games/GameCatalog.cs`），编进 `niantu` / `niantu-play` / `niantu-debug` 三个宿主；`IGame` 合约住在 `Niantu.Games` 项目里，Cli / Play / Debug / Eval 四处直接查表。
- **前提（贯穿所有切片）**：外部游戏跑在**游戏自己的 exe**里（B 派："游戏方拥有 `main()`"）——外部项目引用引擎库，`Main` 里显式注册自己的 `IGame`，再调用引擎宿主入口。不是把 dll 塞进 `niantu.exe`：零反射 / NativeAOT 契约下没有 plugin 路线。
- **不变式（任何切片不得破坏）**：确定性合同（同 build + 同 seed/输入 → 同快照/哈希）、`behavior-hash-lock.json`、回放格式、MCP 21 工具面、`--game` 全链分发（run / replay / describe / eval / debug / play）。

## 2. 已定决策

| 决策 | 内容 | 理由 |
| --- | --- | --- |
| 注册机制 | **宿主入口显式注册 API**（`Host.Run(args, new MyGame())` 一类） | 简单、零魔法、出问题好查；source generator 留给"游戏多了想省注册行"的阶段后补 |
| 重复 Id | fail fast：注册同 Id 直接抛错，不静默覆盖 | 静默覆盖会让 `--game` 行为随注册顺序漂移，排查成本高 |
| 优先级 | **注册顺序 = 优先级**，显式注册的游戏排在内置之前 | 单游戏外部项目不传 `--game` 就跑自己的游戏（`Default` = 表首的语义不变）；`niantu.exe` 不注册外部游戏，行为零变化 |
| 注册时机 | 第一次 resolve 即冻结，之后禁止注册 | 防运行期注册引入不确定性；注册只发生在 `Main` 早期 |
| 合约层归属 | 新建薄合约项目（暂名 `Niantu.GameApi`，引用 Abstractions + Core + Std2D）；`namespace Niantu.Games` 保留不动 | `IGame` 依赖 DrawList / TextureStore / FontStore（Abstractions）+ World / Schedule / ComponentCatalog（Core）+ VisibilityReport（Std2D），必须独立成层；namespace 不动让外部代码零迁移，命名等打包时终审 |

## 3. 切片拆解（第 2 件事：外部游戏注册）

每个切片独立交付：构建全绿、测试全绿、`behavior-hash-lock.json` 不动。

### 切片 1：GameCatalog → 可注册 GameRegistry

**已完成（2026-12-24）**。实施备注：内置 5 游戏的注册行**留在 `GameCatalog.Games` 数组**（未搬进
`RegisterBuiltins()` 方法体）——切片 2 会把 `GameRegistry` 迁去合约程序集，合约层不能认识内置游戏；
`RegisterBuiltins(params IGame[])` 批量播种内置区。附带收益：`GameScaffold` 的数组插入契约零改动。

- **改什么**：`GameCatalog.cs` 只读数组改可注册表，新增 `Register(IGame)` 与 `RegisterBuiltins(params IGame[])`（内置区播种）；`Find / TryFind / Default / All` 签名不变，四个宿主零改动。落实 §2 的查重 / 优先级 / 冻结三条语义；`GameCatalog` 类名暂留做别名，减少 diff。
- **验收**：
  - `tests/Niantu.Tests/Program.cs` 新增四例：注册、查重抛错、优先级（外部游戏插表首成 Default）、resolve 后冻结；
  - `niantu eval tasks --answers tasks/answers.sample.json` 全绿，`behavior-hash-lock.json` 不变。
- **完成定义**：内置 5 游戏行为逐字节不变（同 seed 同哈希），注册语义有测试锁。

### 切片 2：IGame 合约出仓

**已完成（2026-12-24）**。实施备注：`Niantu.GameApi` 只引用 Abstractions + Core + Std2D，**不引 CodeGen**——
合约层没有组件定义，生成器由游戏项目各自挂（Analyzer 引用，见 scratch 项目）。`namespace Niantu.Games`
按 §2 决策保留，跨程序集不可见的文档引用（`IGame` 注释里的 `GameCatalog` cref）改为同程序集的 `GameRegistry`。
验收的 scratch 项目落在仓库外临时目录（`%TEMP%\opencode\gameapi-scratch`，不进 slnx），最小 `IGame`（空世界 +
一个系统）编译通过，全程未引用 `Niantu.Games`。

- **改什么**：`IGame.cs` + `GameRegistry` 迁入新合约项目 `Niantu.GameApi`；`Niantu.Games`（内置游戏）改引用它，五个游戏文件与 `DemoGameDescriptor` 不动。
- **验收**：仓库外临时 scratch 项目仅引用合约层 + Core / Std2D / CodeGen（Analyzer），编译出一个最小 `IGame`（空世界 + 一个系统）；仓库内全量构建 + 测试全绿（纯搬家，无行为变化）。
- **完成定义**：外部项目不再需要引用 `Niantu.Games` 就能实现 `IGame`。

### 切片 3：宿主入口 API（游戏方拥有 main()）

**已完成（2026-12-24）**。实施备注：
- 三个宿主拆"公共入口 + 薄壳"：`CliHost.Run` / `PlayHost.Run` / `DebugHost.Run`（入口把 `games` 注册进
  registry，显式区插内置前，首注册 = 默认），三个 exe 的 `Main` 各退化为一行委托；tests 的进程内调用点
  `Niantu.Cli.Program.Main` 走薄壳，零改动。
- 外部验收暴露并修复一处存量宿主 bug：`PrintRunHuman` 硬编码 demo 的 `playerHp` / `score` 字段，导致
  **所有非 demo 游戏**（含 platformer / vn）的人读摘要 `run` 路径抛 KeyNotFoundException。现改为游戏
  `Summary` 键通用打印，demo 输出逐字节同形。
- 报错文案 `built-in games:` → `known games:`（注册表不再只有内置）；`niantu-play --help` 补 `--game`、
  去掉 "for the demo game" 措辞。

- **改什么**：三个宿主 `Main` 拆"公共入口 + 薄壳"：`CliHost.Run(string[] args, params IGame[] games)` / `PlayHost.Run(...)` / `DebugHost.Run(...)`；现有 exe 退化为一行 `return CliHost.Run(args);`。入口把 `games` 注册进 registry（按 §2 优先级语义），`--game` 分发与 `describe` 游戏列表全走 registry。
- **验收**：scratch 外部项目 `Program.cs` 五行（`return CliHost.Run(args, new MyGame());`），随后：
  - `dotnet run -- run --ticks 200 --seed 42 --json` → 摘要 + `finalHash`，连跑两次同哈希；
  - `dotnet run -- run --ticks 120 --shot out\ext.png` → 出图；
  - `dotnet run -- describe --json` → 列出外部游戏的组件 / 系统。
- **完成定义**：外部 exe 拥有与 `niantu` 完全一致的命令面；确定性合同不变。

### 切片 4：debug / eval 会话打通

**已完成（2026-12-24）**。实施备注：**零仓库代码改动**——查表收敛到 registry 后三条路径确实顺流而下，
本切片为外部实测验证。scratch 游戏补了死亡因果链（tick 120 `contact→damage→died`）和 `debug-server`
子命令（`DebugHost.Run(args[1..], game)`）。验证结果（外部 exe `gameapi-scratch`）：
- `debug/start`（gameId 绑定）→ `debug/continue`（tick 130 哈希 `ec3f660de9802160`，与 CLI `run` 逐字节一致）
  → `debug/why-died`（因果链三环齐全）→ `debug/crash-bundle`（含外部游戏的生成 codec 快照）全通；
- `debug/replay` 走 `DebugSession.VerifyReplay`（replay 绑定）：`hashMatches: true`；
- `"game":"scratch.minimal"` 的 behavior 任务（final-hash + event-chain + events 三检）在外部 exe 判分 PASSED；
- MCP `tools/list` = 21 工具，面不变。

- **改什么**：查表收敛到 registry 后基本顺流而下，重点是验证三条路径：`debug/start` 的 gameId 绑定、`DebugSession` 的 replay 绑定（`DebugSession.cs:451`）、eval 的 `TaskSpec` game 校验 + `TaskGrader` 判分（任务 JSON `"game":"my.game"`）。外部 exe 的 `DebugHost.Run` + MCP 21 工具面不变。
- **验收**：外部项目走通 `debug/start` → `continue` → `why-died` / `crash-bundle`；一个 `"game":"my.game"` 的 eval 任务在外部 exe 判分通过。
- **完成定义**："做 / 修 / 查"三条主线在外部游戏上全线可用。

### 切片 5：真·外部验收 + 回归锁 + 文档销账

**已完成（2026-12-24）**。实施备注：

- `examples/external/` 正式外部项目转正（**不进 `Niantu.slnx`**）：`Game.cs`
  （`MinimalGame`，id `example.minimal`；`Dot` 组件 + 计数 / tick 120 死亡链两个系统）、
  `Program.cs`（游戏自己的 `main()`：`CliHost.Run(args, game)` 全命令面 + `debug-server`
  子命令转 `DebugHost.Run`）、`ExternalGame.csproj`（游戏作者视角的引用形态）、示例 README；
- 回归锁 `examples/external/tasks/behavior-external-game.json`：`final-hash`
  （seed 42 / tick 130 = `9a1d1a804f8ae96a`）+ `event-chain` + `events` 三检，在游戏自己的 exe 判分；
  CI 加独立步骤 `External game example`（windows / ubuntu 双平台）：构建外部项目 + 跑这份判分；
- §8.2 验收线整线走通：`run` / `replay` / `describe` / `eval` + `debug/start → continue →
  why-died`（`contact→damage→died`）`→ crash-bundle → replay`（`hashMatches: true`），
  MCP `tools/list` = 21 工具面不变；
- 回归全家桶全绿：`dotnet build Niantu.slnx` 0 警告 0 错误、tests 78/78、`eval tasks` 43/46
  （3 个失败是故意留 bug 的 `behavior-fix-*`）、`behavior-hash-lock.json` 逐字节不动；
- [design.md](design.md) §8.2 第 2 条销账、README「现状与路线」已同步。

## 4. 后续两件的接口位（本文不展开）

- **第 3 件事（仓库外脚手架）**：`niantu new-game` 增加"仓库外模板"模式，生成的 `Program.cs` 就抄切片 3 的入口范式；届时内置注册行改为显式注册（切片 1 已备好 `RegisterBuiltins`）。
- **第 1 件事（NuGet 打包）**：等 Platformer / 星夜灯塔两个小样搬出仓库、外部 API 面验证过后，再冻结版本策略与"快照格式 v1"稳定面；`Niantu.GameApi` 自然是第一个包。完成后把模板的 `ProjectReference` 换成 `PackageReference`。
