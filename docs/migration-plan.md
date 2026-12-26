# 交付形态迁移实施计划（B 派路线）

> 状态：迁移四件事**全部完成**（2026-12-24）——第 2 件事（§3 切片 1-5）、第 3 件事（§5）、
> 第 1 件事（§7，含 §6 前置验证）、两个小样真搬迁（§8）。`Niantu.*` 0.1.0 全家桶可 pack / 还原，
> 外部模板默认 `PackageReference`，「快照格式 v1」冻结于 [compatibility.md](compatibility.md)；
> 平台跳跃 / VN 真身在 `examples/games`（内置数组 5→3，题库 46→36）。
> **后续（2026-12-26，v3.0.0）**：两小样先在仓库外 `F:\projects\niantu-games\` 完成真搬迁
> 与外部 API 面验证（下述 §6/§8 历史记录保留），再与 M14–M17 新增四款一同迁回
> `examples/games/`（solution 外、显式注册形态不变），纳入 git 版本管理与 CI `verify.ps1`
> 132/132 回归，冻结哈希零漂移；外部 API 面仍由 CI `External game scaffold` 步骤持续守门。
> 顺序：**2 → 3 → 1 → 真搬迁**——外部游戏注册 → 仓库外脚手架 → NuGet 打包 → 两个小样迁出。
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

- **第 3 件事（仓库外脚手架）**：`niantu new-game` 增加"仓库外模板"模式（切片拆解见 §5），生成的
  `Program.cs` 抄切片 3 的入口范式——骨架写**显式注册行**（`CliHost.Run(args, new XxxGame())`）；
  `GameCatalog.Games` 数组与 in-repo 脚手架的插行契约不动（`RegisterBuiltins` 只管内置区播种，
  切片 1 已备好）。
- **第 1 件事（NuGet 打包）**：等 Platformer / 星夜灯塔两个小样搬出仓库、外部 API 面验证过后，再冻结版本策略与"快照格式 v1"稳定面；`Niantu.GameApi` 自然是第一个包。完成后把模板的 `ProjectReference` 换成 `PackageReference`。

## 5. 切片拆解（第 3 件事：仓库外脚手架）

> 开工 2026-12-24，紧接第 2 件事收口。每切片独立交付：构建全绿、测试全绿、`behavior-hash-lock.json` 不动。
> 语义对齐（2026-12-24 确认）：**骨架显式注册，数组不动**——外部模板的 `Program.cs` 写
> `CliHost.Run(args, new XxxGame())`；`GameCatalog.Games` 数组与 in-repo 脚手架的插行契约保持原样。

### 切片 A：`new-game --external` 外部模板模式

**已完成（2026-12-24）**。实施备注：`GameScaffold.GenerateExternal` 生成 6 件——三件套 +
`{Pascal}.csproj` + `Program.cs`（切片 3 入口范式）+ `.gitignore`；三件套生成器参数化 namespace
（in-repo 仍 `Niantu.Games.{Pascal}`，external 收敛为 `{Pascal}`），生成物行为与 in-repo 模板
逐字节同形（`run --ticks 200 --seed 42` = `cb52dcf2b8b0df2a`，与 README 教程哈希一致）。踩坑两处：
XML 注释不能含 `--`（模板注释措辞改 "external mode"）；生成的 Game 源补 `using Niantu.Games;`
（`IGame` 住合约命名空间，in-repo 靠命名空间嵌套才一直没暴露）。`--out` 默认值按模式分流
（in-repo: `src/Niantu.Games`；external: 当前目录）。新增 2 例测试（80/80）。

- **改什么**：`GameScaffold` 增加 external 模式（`niantu new-game <game-id> --external [--engine DIR]`）：
  生成独立项目骨架 `<out>/<Pascal>/`——`{Pascal}.csproj`（ProjectReference 指向引擎根下 `src/`
  各项目，路径相对生成项目计算；引擎根 = `--engine DIR`，默认从 `AppContext.BaseDirectory`
  向上探测 `Niantu.slnx`，探测失败且未给 `--engine` 则用法报错；CodeGen 挂 Analyzer）、
  `Program.cs`（切片 3 入口范式：`CliHost.Run(args, new XxxGame())` 全命令面 + `debug-server`
  子命令转 `DebugHost.Run`）、三件套（照抄 in-repo 模板，namespace 收敛为 `{Pascal}`）+ `.gitignore`。
  **不做** `GameCatalog.cs` 手术；in-repo 模式（默认）行为零变化。
- **验收**：新增测试锁住 external 模式的文件清单、csproj 引用形态（含 CodeGen Analyzer 挂法）、
  引擎根解析与缺失报错、`Program.cs` 入口范式文本；in-repo 脚手架测试原样通过。
- **完成定义**：`niantu new-game my.game --external --out <dir>` 一次生成可编译的独立项目骨架。

### 切片 B：生成项目整线验收 + CI + 文档销账

**已完成（2026-12-24）**。实施备注：CI 加步骤 `External game scaffold`（win/ubuntu）：`new-game
ci.scaffold --external` 生成到临时目录 → `dotnet build` → 连跑两次 `run --ticks 200 --seed 42`
同哈希（jq 比对）→ `describe --json` 断言 `.games[0] == "ci.scaffold"`（顺带锁住"显式注册 =
表首优先级"语义）+ 组件面非空。本地复走 replay（`hashMatches: true`）与 debug 主线（
`debug/start → continue → query`，tick 200 哈希 `cb52dcf2b8b0df2a` 与 CLI / replay 三方一致；
MCP `tools/list` = 21）。回归全家桶全绿（build 0 警告 0 错误、tests 80/80、eval 43/46、
`behavior-hash-lock.json` 逐字节不动）。

## 6. 切片拆解（第 1 件事前置：两个小样搬出仓库验证外部 API 面）

> 开工 2026-12-24，紧接第 3 件事收口。语义（2026-12-24 确认）：**外部副本验证**——内置 5 游戏
> 注册行、eval 题库、测试、哈希锁全不动（真搬迁会打破"构建/测试全绿"不变式，属 NuGet 冻结后
> 的另一步）；落点 `F:\projects\niantu-games\`（仓库外同级目录，当时作为两个游戏搬出后的真家）。
> 目的：§4 第 1 件的前置——外部 API 面被两个真实游戏（Platformer / 星夜灯塔）验证过后，
> 才冻结版本策略与"快照格式 v1"稳定面。

### 切片 A0：注册语义升级——显式注册覆盖内置孪生（开工实测暴露）

**已完成（2026-12-24）**。实施备注：`GameRegistry` 查重收窄为同区 fail fast（显式-显式、
内置-内置重复仍拒绝），`Resolved()` 里内置孪生让位于显式版（表中只留一份，两种播种顺序皆可）；
注册语义测试改写跨区用例 + 新增孪生遮蔽用例（81/81）；[design.md](design.md) §9 第 13 条增补。

- **背景**：验证开工第一跑即暴露（2026-12-24）——`Niantu.Cli` / `Niantu.Debug` 传递引用
  `Niantu.Games` / `Niantu.Demo`，内置游戏搭车进每个外部 exe；副本与内置孪生同 Id 撞
  `GameRegistry` 跨区查重 fail fast（实测 `game 'niantu.games.vn' is already registered`）。
  类型层另有 CS0436 孪生遮蔽（csproj `NoWarn` 压制即可，编译 0 警告 0 错误——过渡态产物，
  真搬出后孪生消失自消）。
- **决策（2026-12-24 确认）**：**显式注册覆盖内置孪生**——搬出过渡期语义：外部版可与内置孪生
  同 Id 共存，显式版胜出（表中只留显式版）；显式-显式、内置-内置重复仍 fail fast；
  首次 resolve 冻结不变。真搬出时 Id 跟随游戏、内置行同笔删除，此规则休眠。
- **改什么**：`GameRegistry` 查重改同区 fail fast + resolve 时显式遮蔽内置孪生；注册语义
  测试改写跨区用例 + 新增孪生遮蔽用例；[design.md](design.md) §9 第 13 条增补。
- **验收**：两个副本以真 Id（`niantu.games.platformer` / `niantu.games.vn`）在外部 exe
  直接起跑；仓库回归全绿。
- **完成定义**：副本代码与题库**零改动**可跑——切片 A/B 的验证保真度不打折。

### 切片 A：搬运 + 构建验证（API 面完整性）

**已完成（2026-12-24）**。实施备注：骨架用 `niantu new-game --external` 生成（类名恰好对上
`PlatformerGame` / `VnGame`），三件套换仓库内**原样拷贝**（VN 4 文件含 `Script.cs`），
`Program.cs` using 对齐 `Niantu.Games.*`。csproj 加 `NoWarn CS0436`——宿主入口传递引用
`Niantu.Games`，内置孪生同名同命名空间，副本故意遮蔽之（过渡态类型产物，真搬出自消）；
编译 0 警告 0 错误，**游戏代码零改动**。

- **改什么**（仓库外，仓库内零代码改动）：`F:\projects\niantu-games\{Platformer,Vn}\` 两个独立
  项目——骨架用 `niantu new-game --external` 生成（csproj / `Program.cs` / `.gitignore`，类名
  恰好对上 `PlatformerGame` / `VnGame`），三件套换 `src/Niantu.Games/{Platformer,VisualNovel}`
  **原样拷贝**（含 `namespace Niantu.Games.*`，靠命名空间嵌套解析 `IGame`——游戏代码零改动），
  `Program.cs` 的 using 对齐 `Niantu.Games.*`。id 保持 `niantu.games.platformer` / `niantu.games.vn`。
- **验收**：只引公开面（GameApi + Core + Std2D + Cli/Debug 入口 + CodeGen Analyzer）编译
  0 警告 0 错误；暴露缺口即回修引擎（单开切片）。
- **完成定义**：两个游戏**代码零改动**、仅公开面编译通过。

### 切片 B：行为对拍 + 整线走查 + 文档销账

**已完成（2026-12-24）**。实施备注：`F:\projects\niantu-games\verify.ps1` **16/16 全绿**——
8 组双宿主（`niantu.exe --game` vs 游戏 exe）对拍 `finalHash` 逐字节全同（VN idle
`d68d2746eacf0c90` 与 scope.md 冻结值一致；platformer idle `8022fff890632602`）；eval 子集
5/5×2（按 `"game"` 过滤，checks/answers/scenarios/fixtures 逐字节原样）；replay
`hashMatches`×2；debug `start → continue → query`×2（continue 哈希与 `run` 三方一致）。
踩坑两处记录在案：PS 5.1 把无 BOM 的 UTF-8 脚本按 GBK 解析、中文注释吞换行 → 脚本改纯 ASCII；
`@('a' + $x + 'b', 'c')` 的逗号优先级高于 `+`，三条 JSON-RPC 请求被粘成一行 → 拼接元素一律
加括号。回归全家桶全绿（build 0 警告 0 错误、tests 81/81、eval 43/46、
`behavior-hash-lock.json` 逐字节不动）。

## 7. 切片拆解（第 1 件事：NuGet 打包 + 版本冻结）

> 开工 2026-12-24，紧接 §6 收口。决策（2026-12-24 确认，详见 [design.md](design.md) §9 第 14 条）：
> **拆包**——宿主入口库不拖内置游戏（外部 exe 只装自己的游戏；§6 的孪生遮蔽 / CS0436 补丁
> 对新外部项目消失）；**门面留名 `GameCatalog`** 下沉 `Niantu.GameApi`（外部公共面零改动），
> 内置数组改名 `Builtins.Games`（§5 的"`GameCatalog.Games` 插行契约"随之一字迁移，插行行格式
> 不变）；全家桶**统一版本 0.1.0** 起（SemVer 0.x 先跑通环，1.0.0 = 面稳后再锁），
> 「快照格式 v1」独立契约 + 守门测试（不跟包版本走）。

### 切片 C1：拆包——宿主入口库与内置游戏解耦（包面纯净）

**已完成（2026-12-24）**。实施备注：`GameCatalog` 门面下沉 `Niantu.GameApi`（namespace 不变、
调用点零改动），`src/Niantu.Games/Builtins.cs` 承接 `Builtins.Games` 数组（in-repo 插行随之，
行格式不变）；三个 exe 的 `Main` 移入 `Niantu.Cli.App` / `Niantu.Play.App` /
`Niantu.Debug.App`（AssemblyName 不变，`niantu` 工具包 id = `Niantu.Tool`）。顺手解耦两处
PlayHost 的 demo 摸底：死代码 `PlayerHp`（无调用点）删除、输入自检环的视口常量本地化。
守门测试「宿主库程序集不引用内置游戏」（82/82）；实测外部 exe 输出目录只剩引擎库、
`describe` 只列自家游戏（§6 的孪生遮蔽 / CS0436 补丁对新外部项目消失）。

- **改什么**：`GameCatalog` 门面（`Register` / `RegisterBuiltins` / `Default` / `All` /
  `TryFind` / `Find` + 共享 registry）迁入 `Niantu.GameApi`（namespace `Niantu.Games` 不变，
  调用点零改动）；`src/Niantu.Games/GameCatalog.cs` → `Builtins.cs`（`Builtins.Games` 数组
  五行原样，in-repo 脚手架插行随之改插 `Builtins.cs`）；三个 exe 的 `Main` 移入新薄壳项目
  `Niantu.Cli.App` / `Niantu.Play.App` / `Niantu.Debug.App`（AssemblyName 不变：`niantu` /
  `niantu-play` / `niantu-debug`；`niantu` 的 PackAsTool 随行、PackageId 改 `Niantu.Tool`，
  ToolCommandName `niantu` 不变），薄壳 `Main` = `GameCatalog.RegisterBuiltins(Builtins.Games);
  return XxxHost.Run(args);`；`Niantu.Cli` / `Niantu.Debug` / `Niantu.Play` / `Niantu.Eval`
  去掉 `Niantu.Games` / `Niantu.Demo` 引用；README / release.ps1 / CI 的 exe 路径同步。
- **验收**：外部项目输出目录**无** `Niantu.Games.dll` / `Niantu.Demo.dll`、`describe` 只列
  自家游戏；新增守门测试「宿主库程序集不引用内置游戏」（82/82）；回归全家桶全绿。
- **完成定义**：包面纯净——外部 exe 只装自己的游戏，且 `niantu` / `niantu-play` /
  `niantu-debug` 三个二进制名与行为不变。

### 切片 C2：打包——统一 0.1.0 + 本地 feed

**已完成（2026-12-24）**。实施备注：`Directory.Build.props` 统一 `<Version>0.1.0</Version>`；
16 包（15 库 + `Niantu.Tool`）pack 到 `artifacts/packages`（gitignore 已收）；`Niantu.CodeGen`
走 analyzer 布局（`analyzers/dotnet/cs` + developmentDependency + 依赖不流转）。包面断言：
`Niantu.Tool` 是 tools/ 闭包（**含**内置游戏），`Niantu.Cli` 只有自己 + 纯净依赖（不带
Games/Demo）。临时项目从本地 feed 还原即跑：`cb52dcf2b8b0df2a` 与脚手架基线逐字节同。

- **改什么**：`Directory.Build.props` 加 `<Version>0.1.0</Version>` 与公共包元数据；逐包
  PackageId / Description（除三个薄壳与测试外的全部项目；`Niantu.CodeGen` 走 analyzer 包
  布局：`analyzers/dotnet/cs` + developmentDependency + Roslyn 依赖不流转）；
  `dotnet pack -o artifacts/packages` 出本地 feed。
- **验收**：全家桶 pack 0 警告；临时项目从本地 feed 还原（`PackageReference` + `nuget.config`）
  构建通过、依赖闭包正确（`Niantu.Tool` 包含内置游戏，库包不带）。
- **完成定义**：本地 feed 可还原即用，包面 = 模板六件套 + 传递依赖（+ `Niantu.Play` 窗口线）。

### 切片 C3：模板换 PackageReference + 「快照格式 v1」冻结

**已完成（2026-12-24）**。实施备注：`new-game --external` 默认发 PackageReference 六件套 +
`nuget.config`（`--feed` 指定源，缺省 `<engine>/artifacts/packages`），`--project-ref` 保留
项目引用形态（引擎内开发用）。[compatibility.md](compatibility.md) 冻结「快照格式 v1」：
确定性合同（FNV-1a 64 over 规范化快照 JSON、渲染零入哈希）、快照 / 回放键序、演进规则；
`ReplayFormatFrozen` 守门（84/84——较计划 83 多一例：回放格式守门独立成例）。CI：
pack → 生成 → 还原构建 → 双跑同哈希 → 纯净断言（输出无 `Niantu.Games` / `Niantu.Demo`）。
双形态同码对拍：PackageReference 与 ProjectReference 生成物 200/seed42 同哈希
`b47f721b2f73d334`，run / replay / debug 冒烟全过。踩坑三进宫：生成的 XML 注释含 `--`
（flag 名自带双连字符）→ 注释措辞避开 + 测试补「生成物必须是合法 XML」防线。回归全家桶全绿
（build 0 警告 0 错误、tests 84/84、eval 43/46、`behavior-hash-lock.json` 逐字节不动）。

- **改什么**：`new-game --external` 默认发 **PackageReference** 六件套 + `nuget.config`
  （`--feed` 指定源，缺省 `<engine>/artifacts/packages`）；`--project-ref` 保留项目引用形态
  （引擎内开发用）；「快照格式 v1」契约文档（snapshot / replay JSON 形状 + 确定性与哈希合同 +
  `Version = 1` 的承诺与演进规则）+ 守门测试（键集锁定）；CI：pack → 生成 → 还原构建 →
  对拍冒烟 + 纯净断言；文档销账。
- **验收**：生成项目从本地 feed 还原即跑（run / replay / debug 冒烟 + 与内置宿主对拍）；
  守门测试 83/83；`behavior-hash-lock.json` 逐字节不动。
- **完成定义**：模板默认走包引用、版本与「快照格式 v1」冻结落文档——**第 1 件事收口**，
  迁移三件事（2 → 3 → 1）全部完成。

- **改什么**：对拍脚本 `verify.ps1`（仓库外）——同 seed/inputs 双宿主（`niantu.exe` vs 外部 exe）
  `run --input` 对 `finalHash`（每游戏 idle + 2 组行为题输入）；外部 exe 跑该游戏题库子集
  （tasks 按 `"game"` 过滤 + scenarios/fixtures + answers.sample.json）`eval`；replay 校验 +
  debug 主线（`debug/start → continue → query`）；文档（本文 §4/§6 销账、[design.md](design.md)
  §8.2 备注、`examples/games/README.md`）。
- **验收**：哈希逐组全同（确定性逐字节对拍）；子集题全过；replay `hashMatches: true`；debug
  主线通；回归全家桶复跑全绿（仓库代码零改动）。
- **完成定义**：外部 API 面经两个真实游戏验证完整 + 确定性逐字节对拍一致——§4 第 1 件前置清零，
  可以冻结版本做 NuGet 打包。

- **改什么**：CI 加一步（`External game scaffold`）：`niantu new-game`（external）生成到临时目录 →
  `dotnet build` → 连跑两次 `run --ticks 200 --seed 42` 同哈希 → `describe --json`；回归全家桶
  （`dotnet build Niantu.slnx` + tests + `behavior-hash-lock` + `eval tasks`）；[design.md](design.md)
  §8.2 第 3 条销账、README 更新、本文销账。
- **验收**：§8.2 验收线在**生成的项目**上走通（CI：build + run 确定性 + describe；本地复走一次
  replay / debug 主线）；全仓回归全绿，`behavior-hash-lock.json` 逐字节不动。
- **完成定义**：`niantu new-game` 出的骨架即开即用；第 3 件事销账，剩第 1 件事（NuGet 打包）。

## 8. 切片拆解（第 4 件事：两个小样真搬迁）

> 目的：§6 只是「外部副本验证」——内置原版照常随发行，仓库外是复刻件；本件事把副本变成
> **唯一真身**：`src/Niantu.Games/{Platformer,VisualNovel}` 删码减行、题库随游戏走，引擎
> 仓库只留引擎语义。搬迁后「显式注册覆盖内置孪生」（§6 切片 A0）对这两款游戏自消——
> 同名内置孪生不复存在，注册一行不改（Id 跟随游戏走）。
>
> 测试归属（2026-12-24 拍板）：**行为覆盖迁去外部项目**——引擎 CI 看不见仓库外项目，游戏
> 行为覆盖由游戏自己的验收线承担（各自 `verify.ps1` + 题库子集为载体）；引擎侧只留引擎语义
> 的测试（注册表、确定性合同、包面纯净等）。

### 切片 A：外部侧覆盖承接（先承接，后删源头）

- **改什么**（仓库外 `F:\projects\niantu-games\`，先行保证覆盖不丢）：
  - 题库补覆盖（补引擎 C# 测试独有面）：新题 `behavior-vn-stargaze-route`（观星路线 →
    「流星」结局 + 双存档点 + 回看环 L1/L2 新者在前）。参考解性质（全收集 + 通关旗 /
    朋友结局节点 / 精确存档点数）**不**加进创意题 checks——那是题面下限，改 checks 即改
    题面语义——由下方冻结基线逐字节承接。
  - `selftest` 自检 verb（游戏拥有 main() 的扩展点示范）：两游戏 `Program.cs` 在
    `CliHost.Run` 前拦 `selftest`——动作映射覆盖 declared actions（可玩性守门）；VN 另查
    字库覆盖（`VnScript` 每个字符都有字形，样例图集防缺字）。Vn 项目自带 `fonts/cjk-sample`
    （宿主从 CWD `fonts/` 载字库，游戏资产随游戏走）。verify.ps1 加 selftest 步骤。
  - verify.ps1 语义升级：内置孪生消失后，「双宿主逐字节对拍」改为**冻结基线回归锁**——
    各 case 的 `finalHash` 冻结进脚本，run 与 debug continue 双路对基线。基线含 C# 侧四值
    原样迁移（平台跳跃 idle 600/seed0 `49f628000f397cde`、速通 500/seed0 `3b68128dd65bc276`；
    星夜灯塔 idle 300/seed0 `d68d2746eacf0c90`、速通 500/seed0 `a35d8d8f94f7bf72`）——
    搬迁零漂移的证明。
- **验收**：verify.ps1 全绿（selftest + 冻结基线 + 题库子集全过（5/5 + 6/6）+ replay +
  debug 主线）；四个基线与引擎侧 C# 测试逐字节同。

### 切片 B：引擎侧摘除

- **改什么**（仓库内）：删 `src/Niantu.Games/{Platformer,VisualNovel}`；`Builtins.Games`
  5 → 3（demo / Breakout / Sokoban，注释同步）；`tasks/` 删两游戏 10 题 + 2 场景
  （`creative-platformer.json(.base)` / `creative-vn.json`）+ 2 份参考解 fixture
  （`creative-script-{platformer,vn}.inputs.json`）+ `answers.sample.json` 删 2 条答案；
  tests 删 `PlatformerSolve` / `VnSolve` 两例，计数断言对齐（EvalSuite 46→36、43→33 等，
  EvalBankDiagnose 46→36，GameCatalogAndGames 5→3）；`GameRegistryTwinShadowing` 不动
  （StubGame 自含，语义对剩余内置孪生仍成立）；文档（README / scope.md /
  device-checklist.md）与 CI 注释同步。
- **验收**：`dotnet build Niantu.slnx` 0 警告 0 错误、tests 82/82、`eval tasks` 33/36
  （3 FAIL = 故意留 bug 的 `behavior-fix-*`）、`behavior-hash-lock.json` 逐字节不动。

### 切片 C：整线复验收口

- **改什么**：回归全家桶复跑（仓库内）+ verify.ps1 复跑（仓库外）+ 文档销账（本文状态行、
  [design.md](design.md) §8.2 第 4 件事 + §9 决策记录）。
- **验收**：两侧全绿；`niantu` / `niantu-play` / `niantu-debug` 的游戏表只剩 3 个内置，
  两个小样只在 `F:\projects\niantu-games` 出现。
- **完成定义**：副本成为唯一真身，行为覆盖由外部验收线（verify + 题库）承担——迁移四件事
  （2 → 3 → 1 → 真搬迁）全部完成。

**执行结果（2026-12-24，单提交收口）**：
- 切片 A：`F:\projects\niantu-games\verify.ps1` 改冻结基线语义后全绿（初版 38/38，补 play 冒烟后 **40/40**）
  ——四个 C# 基线
  （platformer idle `49f628000f397cde` / solve `3b68128dd65bc276`；vn idle `d68d2746eacf0c90` /
  solve `a35d8d8f94f7bf72`）**逐字节重现**（零漂移证明）；新题 `behavior-vn-stargaze-route`
  补观星路线覆盖；`selftest` 双绿（动作映射 + VN 字库 0 缺字，Vn 自带 `fonts/cjk-sample`）。
  计划微调一处：参考解性质不加进创意题 checks（那是题面下限），由冻结基线承接。
- 切片 B：`Builtins.Games` 5→3、题库 46→36（10 题 + 2 场景 + 2 参考解随游戏走）、
  tests 84→82（`PlatformerSolve`/`VnSolve` 覆盖由外部验收线承接）。`GameRegistryTwinShadowing`
  不动（StubGame 自含，语义对剩余内置孪生仍成立）。
- 切片 C：回归全家桶全绿（build 0 警告 0 错误、tests 82/82、eval 33/36——3 FAIL = 故意留 bug 的
  `behavior-fix-*`、`behavior-hash-lock.json` 逐字节不动）。
- **补口（2026-12-24，用户"如何运行两个游戏"一问暴露）**：搬迁后实机窗口入口悬空——
  `CliHost` 无 `play` 动词，内置孪生时代的 `niantu-play --game <id>` 已不可用。两个小样
  `Program.cs` 补 `play` 动词转 `PlayHost.Run`（游戏拥有 main() 的应有之义），verify.ps1 加
  `play --headless` 冒烟（与冻结基线同哈希——同哈希合同延伸到真机窗口）。**脚手架模板同笔补上**
  （`new-game --external` 的 Program.cs 加 `play` 动词，引用面六件套 → 七件套含 `Niantu.Play`，
  CI `External game scaffold` 步骤加 `play --headless` 冒烟；生成项目实测三哈希全同
  `e79a2e46dc7b0b92`）。
- **再补口（2026-12-24，用户实机试玩复现"不出画面"）**：宿主从**工作目录**挂 `textures/` /
  `fonts/`，Vn 小样只带了字库没带贴图（vn-bg / vn-moon / ui-panel 在引擎仓库 `textures/`），
  换个工作目录启动即黑窗。修法同「游戏资产随游戏走」：贴图复制进 Vn 项目（csproj 随构建
  复制到 bin）；`play` 动词改从 **exe 旁**挂资产（`SetCurrentDirectory(AppContext.BaseDirectory)`，
  双击/任意 shell 都能出画面）；selftest 补贴图覆盖守门（每个 `TextureRef` 可解析）。
  实测：游戏目录截图与引擎根截图逐字节全同，画面完整（星空/灯塔/对话框/中文文本）。
