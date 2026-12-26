# Niantu（粘土引擎）

[![ci](https://github.com/kyanag/niantu/actions/workflows/ci.yml/badge.svg)](https://github.com/kyanag/niantu/actions/workflows/ci.yml)

> 粘土引擎：像小时候玩粘土游戏一样，先捏起来、能玩，再把"为什么坏了"查清楚。

Niantu 是一个面向游戏开发者的 2D 游戏引擎（.NET 10 / C#），目标是把游戏**做出来并调好**——
包括让 AI coding agent 直接替你写、修、调。它不追求功能大而全（个人项目，不追赶成熟引擎的功能清单），
只服务六类目标游戏：**生活模拟、横版清版动作、平台跳跃、剧情向队伍 RPG、视觉小说、刷宝 ARPG**
（星露谷物语、双截龙2、马里奥、Inotia、galgame、暗黑破坏神2 这一路；完整范围与边界见 [docs/scope.md](docs/scope.md)）。

用它做游戏，换来的是三样别的引擎不给的东西：

- **修 bug 可复现**：同 build + 同 seed/输入 → 同快照/哈希，每一次都停在出问题的那个 tick；
- **随时问"为什么"**：按路径查状态、看事件因果链、按像素问"这里画的是谁"——不靠 print 猜；
- **agent 可代劳**：CLI、JSON-RPC/MCP 调试服务是给机器的一等接口，AI agent 能自主走完"写游戏 → 复现 bug → 修复 → 验证"闭环。

当前状态：v2.3.0，已可写完整 2D 游戏（内置 Demo / Breakout / Sokoban / 平台跳跃 / 视觉小说五款可玩示例）；规模性能预算（16.6ms/帧 合同线）已 CI 阻塞守门。
引擎的技术设计与路线图见 [docs/design.md](docs/design.md)。

## 写游戏的编程模型

一个游戏 = **组件（状态）+ 系统（逻辑）+ 一份 `IGame` 装配**，全部是编译后的 C#：

- **组件**是普通 struct（`Position`/`Health`/`Inventory`……），标注 `[Component]` 即可，
  快照编解码器在编译期自动生成，不用手写序列化；
- **系统**实现 `ISystem`，按固定顺序每 tick 执行一次，全部可变状态都在 `World` 里
  （系统自身无状态）——这保证了同输入永远同结果；
- **输入**读"动作"（`move`/`jump`/`confirm`）而不是键位：键盘、手柄、触屏、滑动、模拟轴
  都映射到同一套动作（`ActionMap` 配置）；
- **表现**不直接画屏幕，而是产出 draw list 交给渲染器（SDL 窗口或 headless 软件渲染）；
  精灵、瓦片、文本、旋转/翻转走同一套像素规则，两个渲染器逐像素一致；
- **存档 = 快照**：任意 tick 的完整状态可导出、恢复、带中段起点继续回放；
- **音频**是命令（`ctx.PlayCue("hit")` / `PlayMusic(...)`），瞬态、不进快照。

例：**多层瓦片地图**（一层一素材）的最小接线——Tiled 导入 → 模拟态资源 → 分层渲染：

```csharp
// 载入：每层的字节网格 + 它绑定的 tileset（一层混刷多素材会报错提示拆层）
var map = TiledMap.Load("maps/farm.tmx");
var exports = map.ToTileLayers();                       // 例：ground / deco / canopy 三层

// 模拟态：多层网格进快照（破坏/门等变化可回放）；只让地面层碰撞
var tiles = new TilemapLayers(
    exports.Select(e => new TilemapData(map.Width, map.Height, map.TileSize, e.Values)).ToList(),
    collides: new[] { true, false, false });
world.DeclareResource("tiles", tiles, TilemapLayers.Codec);

// 碰撞：对碰撞开启层的并集求最小推出（与单层 TilemapData 同语义）
Collision.AabbTilemap(bounds, tiles, out var pushX, out var pushY);

// 表现：每层自己的图集；列表序 = 叠放序（后层盖前层），YSort 实体按脚底穿插其间
var draw = exports
    .Select((e, i) => new TilemapRenderLayer(tiles.Layer(i), map.BuildAtlas($"tiles.{e.Tileset.Name}", e.Name)))
    .ToArray();
FrameExtractor.Extract(world, ViewportWidth, ViewportHeight, default, draw, textures, fonts);
```

寻路用**确定性网格 A\***（同地图同起终点永远同路径，进确定性合同；整数代价，4/8 连通可选，
8 向禁拐角切割）：

```csharp
var route = new List<(int X, int Y)>();
if (GridPathfinder.FindPath(tiles, fromX, fromY, toX, toY, route, new GridPathOptions(AllowDiagonal: true)))
{
    // route 含起终点（格坐标）；每 tick 朝 route[1] 移动即是最小路径跟随。
    // 重算恒定：寻路是纯函数，无预算超限（MaxExpansions）就不会跑飞。
    // 自定义可走掩码走 bool[] 重载（index = y * width + x）。
}
```

平台跳跃的惯例件（单向平台 + 移动平台载人，游戏侧实证过的写法沉淀进类型通用件 `Niantu.Genres.Platformer`）：

```csharp
// 单向平台（下方跳穿、顶面承载）：标记组件 + 纯函数解析，永不横向阻挡
world.Set(lift, new OneWaySolid());
if (PlatformerCollision.OneWayLand(riderRect, platformRect, velocity.Y, out var pushY))
{
    position.Y += pushY;        // 落顶：脚底贴平台顶面（上升中的身体整体穿过）
    velocity.Y = 0f;
}

// 移动平台：AutoMover 巡航折返（端点钳位不越界），MoverSystem 在乘客解析之前跑
world.Set(lift, new AutoMover { Origin = 100f, Range = 32f, Speed = 1f, Direction = -1f, Axis = 1 });
var schedule = new Schedule().Add(new MoverSystem()) /* ... */ .Add(new RideSystem()); // 载人 = 这个顺序
```

数据驱动的内容表（物品/配方/对话……形状是游戏的，表机制是通用的；`Niantu.Content` 能力扩展包）：

```csharp
// 表 = JSON { "rows": [...] }，行带唯一 "id"；行读取器是游戏侧纯函数（形状游戏自定义）
var items = ContentLoader.LoadFile("content/items.json", ReadItemRow);
var recipes = ContentLoader.LoadFile("content/recipes.json", ReadRecipeRow);

// 启动期响亮校验：缺 id/重复 id/未知字段/坏类型都在加载时炸，带 rows[3].inputs[1] 定位；
// 内容 = 环境，不进快照不进哈希；状态用 string id 引用行。
if (!items.Contains(recipes.Get("oven-bread").Result)) throw ...;  // 跨表引用 = 游戏侧二段校验
```

系统排序、快照格式、事件因果、查询语言等细节见 [docs/design.md](docs/design.md)。

## 快速开始：做 / 修 / 查一个游戏

> 入门导览，按最常走的三条主线组织：**做**（从零捏出一个能玩的游戏）、**修**（复现 → 定位 → 修 → 验证）、
> **查**（随时问"现在是什么状态、为什么"）。一条命令一小节；命令与输出要点均于 2026-12-23 在本仓库
> 实测（PowerShell，Debug 构建）。完整选项与更多示例见文末「命令参考」。

### 准备

```powershell
dotnet build Niantu.slnx
```

下文把三个入口简写为（先在 PowerShell 会话里定义）：

```powershell
$niantu = "src\Niantu.Cli.App\bin\Debug\net10.0\niantu.exe"         # 无窗口 CLI：run/replay/events/describe/eval/new-game
$play   = "src\Niantu.Play.App\bin\Debug\net10.0\niantu-play.exe"   # SDL3 窗口宿主
$debug  = "src\Niantu.Debug.App\bin\Debug\net10.0\niantu-debug.exe" # 常驻调试服务（JSON-RPC / MCP）
```

### 做一个游戏

游戏 = 组件（状态）+ 系统（逻辑）+ 一份 `IGame` 装配。下面用脚手架从零走一遍。

#### 1. 脚手架生成游戏骨架

```powershell
& $niantu new-game niantu.games.asteroids
```

在 `examples/games/Niantu.Games/Asteroids/` 生成三个文件——`Components.cs`（组件）、`Systems.cs`（系统）、
`AsteroidsGame.cs`（游戏装配）——并在内置注册表（`Builtins.Games`）注册一行；生成的代码**开箱即编译运行**。
`--json` 给机器可读结果；`--out DIR` 改目标目录（此时注册转为手动，输出给出待添加的行）；`--force` 覆盖重生成。
（in-repo 模式生成在 `examples/games/`——游戏特化代码（层 3）在库内的唯一形态，见 docs/layering.md；
推荐形态是 `--external` 独立项目，见文末「现状与路线」。）

#### 2. 构建（组件编解码器在编译期生成）

```powershell
dotnet build Niantu.slnx
```

`[Component]` struct 的快照编解码器、schema、字段访问器由 `Niantu.CodeGen` 在编译期生成，
游戏代码不用手写任何序列化。

#### 3. 看看新游戏的面（schema 发现）

```powershell
& $niantu describe --game niantu.games.asteroids --json
```

一次列出组件/字段/类型、资源、系统顺序、动作、查询语法。实测要点：`"systems":["input.move","pawn.drift"]`，
组件含脚手架生成的 `AsteroidsPawn`、`AsteroidsEnergy`。字段名**大小写敏感**，后续查询路径以此为准。

#### 4. 无窗口跑起来

```powershell
& $niantu run --game niantu.games.asteroids --ticks 200 --seed 42 --json
```

单行 JSON 摘要。实测要点：`"finalHash":"cb52dcf2b8b0df2a"`，`summary` 含脚手架示例统计 `pawns`。
确定性合同：同 build + 同 seed/输入 → 永远同哈希。

#### 5. 出一张图看看

```powershell
& $niantu run --game niantu.games.asteroids --ticks 120 --seed 42 --shot out\asteroids.png --json
```

软件参考渲染器输出 PNG（`shot` 字段给路径），并附 `frameHash` 帧哈希与 `renderStats` 渲染诊断。

#### 6. 录一段回放

```powershell
& $niantu run --game niantu.games.asteroids --ticks 120 --seed 42 `
  --record out\asteroids.replay.json --checkpoints 40 --json
```

把输入流 + 起始快照 + 每 40 tick 的检查点写进回放文件。

#### 7. 重放校验

```powershell
& $niantu replay out\asteroids.replay.json --json
```

重新模拟并逐检查点比对哈希。实测要点：`"hashMatches":true`、`"checkpointsVerified":3`；
漂移时退出码 3 并报告首个漂移 tick。

#### 8.（可选）开窗玩

```powershell
& $play --game niantu.games.asteroids --record out\play.replay.json
```

SDL3 窗口 + 键盘（方向键 / WASD 移动，Esc 退出），`--game` 与 CLI 是同一套游戏选择；
退出时写出回放文件，`& $niantu replay out\play.replay.json` 可校验同一哈希（实测 `hashMatches:true`）。
自动化冒烟：`& $play --game niantu.games.breakout --headless --turbo --ticks 60 --seed 0 --json`
（实测与 CLI 同参数同哈希：`5ac939c88300eec9`）。

### 修一个问题

确定性把"修 bug"变成可重复实验：先复现到同一个 tick，再定位，修完用哈希和判分把关。

#### 1. 停在出问题的 tick

```powershell
& $niantu run --ticks 1200 --seed 42 --stop-when "player.Health.Hp<=0" --json
```

watch 条件（`entity.Component.field <op> number`，可用 `&&` 合取）逐 tick 求值，命中即停。
实测要点：`"stopReason":"watch"`、`"finalTick":416`——每一次都停在同一 tick。

#### 2. 看死亡因果链

```powershell
& $niantu run --ticks 1200 --seed 42 --stop-when "player.Health.Hp<=0" --why-died --json
```

`whyDied.chain` 给出带 `causedBy` 指针的事件链。实测要点：`contact(slime.alpha) → damage → died(player)`——
不用加一行日志。

#### 3. 查看不见的、和像素是谁的

```powershell
& $niantu run --ticks 120 --seed 42 --shot out\frame.png --what-at 44,94 --why-not-visible ghost --json
```

`--why-not-visible` 给出实体没被画出的原因码（实测 `ghost` → `Invisible`："Sprite.Visible = false"；
视口外 → `Offscreen`；零尺寸 → `ZeroSize`）；`--what-at X,Y` 按像素问"这里画的是谁"（实测 → `player`）。
两者均可重复，`--why-not-visible all` 为全量。

#### 4. 修完验证：回放不漂移

```powershell
& $niantu run --ticks 120 --seed 42 --input examples\inputs.json `
  --record out\run.replay.json --checkpoints 40 --snapshot-out out\snap.json --json
& $niantu replay out\run.replay.json --json
```

改代码/数据后，同 seed + 同输入重跑并逐检查点校验哈希（期望 `"hashMatches":true`）。
如果你的修改**就是**要改变行为，哈希当然会变——重新 `--record` 一份新基准即可。

#### 5. 修完验证：回归判分

```powershell
& $niantu eval tasks --answers tasks\answers.sample.json --json
```

跑自带评测任务集（answer/behavior/session 三类，机器可判分）。实测要点：36 个任务 33 过 3 挂——
挂的 3 个 `behavior-fix-*` 是**故意留 bug 的修复题**，修复前 FAIL 即题面；修完重跑 `niantu eval`
对应任务变绿就是完整闭环。退出码：全过 0，否则 1。

### 查一次状态

#### 1. 查能力面：有哪些组件、字段、系统

```powershell
& $niantu describe --json
```

组件/字段/类型/注释、资源、系统顺序、动作、查询语法一次列全；`--game` 指定游戏（默认 `niantu.demo.slimes`）。

#### 2. 按路径查状态

```powershell
& $niantu run --ticks 200 --seed 42 --input examples\inputs.json --get player.Health.Hp --get player.Position.X --json
```

`--get` 可重复；标量资源单段直查（如 `--get score`）。
实测要点：`"values":{"player.Health.Hp":10,"player.Position.X":0}`。

#### 3. 导出事件日志

```powershell
& $niantu run --ticks 200 --seed 42 --input examples\inputs.json --events-out out\events.json --json
```

规范 JSON + FNV-1a 日志哈希 + byType/bySource 聚合；`--events-in` 回灌校验，首个分歧 tick 即报（退出码 3）。

#### 4. 离线分析事件

```powershell
& $niantu events out\events.json --type gem.spawned --json
```

按 `--type` / `--source` / `--tick-from` / `--tick-to` / `--limit` 过滤聚合。
实测要点：`gem.spawned` 命中 6 条，`"hashMatches":true`。加 `--timeline` 把平铺事件按 `causedBy`
重组为因果树（`children` 嵌套）。

#### 5. 常驻调试服务（agent 的主入口）

```powershell
$requests = @'
{"jsonrpc":"2.0","id":1,"method":"debug/start","params":{"seed":42}}
{"jsonrpc":"2.0","id":2,"method":"debug/continue","params":{"stopWhen":"player.Health.Hp<=0"}}
{"jsonrpc":"2.0","id":3,"method":"debug/why-died"}
{"jsonrpc":"2.0","id":4,"method":"debug/query","params":{"path":"player.Health.Hp"}}
'@
$requests | & $debug
```

一行请求一行响应（JSON-RPC 2.0）。实测要点：`continue` 停在 tick 416、`why-died` 返回同一因果链、
`query` 返回 `{"path":"player.Health.Hp","value":0}`。`--tcp PORT` 供多客户端共享会话；
它同时讲 MCP 协议（`initialize` / `tools/list` / `tools/call`，工具一一映射 `debug/*` 方法），
`opencode.json` 已把它自动挂载为 MCP server。

### 命令参考（更多用法与完整示例）

CLI 工程输出可执行文件 `niantu`（例如 `src\Niantu.Cli.App\bin\Debug\net10.0\niantu.exe`）：

```powershell
# 列出组件、字段、资源、系统顺序（schema 发现）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- describe --json

# 无输入跑 200 tick
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 --json

# 用示例输入收集一颗宝石并躲避
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --get player.Position.X --get player.Health.Hp --json

# watch 停在首次死亡 tick，并输出死亡因果链（contact -> damage -> died）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 1200 --seed 42 `
  --stop-when "player.Health.Hp<=0" --why-died --json

# 软件参考渲染器生成 PNG，按像素回答 what-at，并解释实体为何没被画出来
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 120 --seed 42 `
  --shot out\frame.png --what-at 44,94 --why-not-visible ghost --json
# 结果：ghost 被跳过，code=Invisible（"Sprite.Visible = false"）；offscreen.sign 的 code=Offscreen

# 录制、回放并校验状态哈希（--checkpoints N 把中途检查点写进回放，逐点校验漂移）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 120 --seed 42 `
  --input examples\inputs.json --record out\run.replay.json --checkpoints 40 --snapshot-out out\snap.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- replay out\run.replay.json --json
# 中段录制：--from-snapshot 搭配 --record，起始快照随回放文件携带
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 200 --from-snapshot out\snap.json `
  --record out\mid.replay.json --checkpoints 40 --json

# 事件日志：落盘（规范 JSON + FNV 哈希 + 聚合）、回灌校验、离线分析
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --events-out out\events.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --events-in out\events.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- events out\events.json --type gem.spawned --json

# 内置游戏：Breakout（动作）/ Sokoban（解谜）——demo 为默认；--game 全链分发
# （run/replay/describe/eval/debug/play/observe）。平台跳跃与 VN「星夜灯塔」两个小样已
# 真搬迁出 src/Niantu.Games（docs/migration-plan.md §8），现六款小样住 examples/games/（solution 外，各自 exe 自注册）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --game niantu.games.breakout --ticks 300 --seed 0 --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- describe --game niantu.games.sokoban --json

# 中文文本：atlas 图集字体（fonts/ 挂载），场景实体挂 Text + TextFont 即出中文
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --scenario examples\cjk.scenario.json `
  --ticks 0 --shot out\cjk.png --shot-scale 3 --json

# UI 组合：九宫面板 + 聚焦/禁用按钮 + 中文标签（textures/ + fonts/ 一并挂载）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --scenario examples\ui.scenario.json `
  --ticks 0 --shot out\ui.png --shot-scale 3 --json

# 从快照恢复继续跑到 tick 200（最终哈希与不中断跑满 200 tick 相同）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- run --from-snapshot out\snap.json `
  --ticks 200 --input examples\inputs.json --json
```

窗口宿主 `niantu-play`（SDL3 窗口 + 键盘 + 固定 tick 循环 + 实时输入录制）：

```powershell
# 打开窗口玩示例游戏：方向键 / WASD 移动，Esc 退出
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build

# 玩完自动写出回放文件，退出后可用 `niantu replay` 复现同一哈希
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --record out\play.replay.json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- replay out\play.replay.json --json

# 无窗口自动化冒烟（SDL dummy 驱动，跑满 tick 自动退出并录制）
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- `
  --headless --turbo --ticks 120 --seed 42 --record out\play.replay.json --json

# 自定义按键映射（键名是 SDL scancode 名，如 Left/A/Space）
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --map examples\keymap.json
```

常驻调试服务 `niantu-debug`（JSON-RPC 2.0，换行分隔，一个请求一行、一个响应一行；`--tcp PORT` 时服务多个客户端并共享会话）：

```powershell
$requests = @'
{"jsonrpc":"2.0","id":1,"method":"debug/start","params":{"seed":42}}
{"jsonrpc":"2.0","id":2,"method":"debug/continue","params":{"stopWhen":"player.Health.Hp<=0"}}
{"jsonrpc":"2.0","id":3,"method":"debug/why-died"}
{"jsonrpc":"2.0","id":4,"method":"debug/crash-bundle","params":{"path":"out\\crash.json"}}
'@
$requests | dotnet run --project src\Niantu.Debug.App\Niantu.Debug.csproj --no-build
```

它同时讲 MCP 协议（`initialize` / `tools/list` / `tools/call`），21 个工具一一映射 `debug/*` 方法，
可直接注册为 MCP server 供 agent 调用：

```json
{
  "mcpServers": {
    "niantu": {
      "command": "dotnet",
      "args": ["run", "--project", "F:/projects/Niantu/src/Niantu.Debug/Niantu.Debug.csproj", "--no-build"]
    }
  }
}
```

评测任务与可配置场景（`Scenario` = 规范快照初始状态 + 系统列表）：

```powershell
# 跑自带评测任务集（3 个 behavior-fix-* 故意留 bug，修复前 FAIL 即为题面）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json

# 只看 JSON 结果（每任务 expected/actual/status；groundTruth 仅对已提交答案的任务给出，防泄题）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json --json

# 题库体检：稳定性（同题 N 次通过率）、死 check、重复题
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json --diagnose --runs 3
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- eval tasks --emit-blind out\blind-tasks
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- eval tasks --answers answers.json --work-dir out\blind-tasks

# 从场景文件启动（与内建 demo 等价，哈希一致）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.csproj --no-build -- `
  run --scenario examples\scenario.json --ticks 200 --input examples\inputs.json --json
```

> 实测（2026-12-22）：黑盒 agent 仅用 CLI + 调试协议即完成"答题 + 修 bug + eval 判分"闭环（6/6 答对、修复后 9/9）。
> 任务 JSON 为 UTF-8 BOM（PowerShell 5.1 可直接读）。真实评测用 `eval --emit-blind` 生成 agent 面题包、
> `--work-dir` 指向工作副本——见 [docs/eval-discrimination.md](docs/eval-discrimination.md)。
> `--why-not-visible` 可重复（`all` 为全量）、`--what-at` 可重复，输出为数组。

> `niantu-play` 与 CLI 共享同一份确定性：同一 seed + 同一动作序列 → 同一最终哈希。

硬件自检（真机听感/手感验证，见 `docs/design.md` §7）：

```powershell
# 听感：依次播放三个合成音效资产（明亮铃音 → 低沉撞击 → 下行坠落），确认顺序与音色
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --audio-check

# 手感：窗口实时显示动作映射（手柄按钮/摇杆轴/键盘 → 动作），Esc 退出
# 迟滞检查：摇杆在边缘轻推轻放，动作不得高频开关
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --gamepad-check

# 输入硬化全通道：触摸区域/滑动脉冲/指针准星/模拟轴条（鼠标即可验前三项），Esc 退出
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --input-check
```
> 窗口里按下的键按"生效 tick"记入回放文件，回放文件格式与 `run --record` 完全一致。

> 查询路径与 watch 的字段名**大小写敏感**，必须与 `describe --json` 一致（例如 `player.Health.Hp`）。
> `--ticks N` 是绝对目标 tick；带 `--from-snapshot` 时表示继续跑到 tick N。

退出码：`0` 成功，`1` 运行/数据错误，`2` 用法错误，`3` 回放哈希不匹配。带 `--json` 时成功和错误
都输出单行 JSON（错误为 `{ "ok": false, "error": { "code": "...", "message": "..." } }`）。

### 迭代提速（agent 快速回路）

实测（本机）：全解增量构建 ~7s、只建 CLI 工程 ~2s；`dotnet run --no-build` 每次 ~1.0s（MSBuild 税），
直跑 dll ~0.15s。改代码 → 试跑的快回路：

```
dotnet build src\Niantu.Cli.App\Niantu.Cli.csproj -v m
dotnet src\Niantu.Cli.App\bin\Debug\net10.0\niantu.dll run --ticks 200 --json
```

写新游戏用脚手架（生成 Components/Systems/Game 三件套 + 自动注册进 Builtins，生成物可直接
编译运行、双跑同哈希）：

```
dotnet src\Niantu.Cli.App\bin\Debug\net10.0\niantu.dll new-game niantu.games.asteroids
```

仓库外独立项目用 `--external`（生成 csproj + `Program.cs` 显式注册 + 三件套 + `nuget.config`，
**不改** Builtins）：默认按 `PackageReference` 引 `Niantu.*` 0.1.0 包，feed 由 `--feed SRC`
指定（缺省 `<engine>/artifacts/packages`，先 `dotnet pack Niantu.slnx -o artifacts/packages`）；
`--project-ref` 改为直连引擎项目引用（引擎内开发用）：

```
dotnet src\Niantu.Cli.App\bin\Debug\net10.0\niantu.dll new-game my.asteroids --external --out <dir>
```

真机游玩内置游戏用 `niantu-play --game <id>`；设备到侧的验证清单（手柄模轴/多点触控/
手写笔压感/听感）见 [docs/device-checklist.md](docs/device-checklist.md)。

## 你能用的库

写游戏代码时实际引用的引擎面（引擎内部结构见 design.md，写游戏不需要关心）：

| 库 | 你用它做什么 |
| --- | --- |
| `Niantu.Core` | `World` / `ISystem` / `TickContext` / `SimRng` / 事件——模拟骨架，你的系统只通过它读写 |
| `Niantu.Std2D` | 2D 组件（`Position`/`Size`/`Sprite`/`Velocity`/`Camera`/`Animator`/`Text`/`TextureRef`/`Rotation`/`Flip`/`Tween*`）、碰撞（AABB/圆/瓦片 + 最小推出）、`SpatialHash`、`TilemapData`、`TilemapLayers`（多层瓦片 + 逐层碰撞开关）、`GridPathfinder`（确定性网格 A*）、`ParticleSystem`、`MovementSystem`/`AnimationSystem`/`TweenSystem` |
| `Niantu.Assets` | 图像/纹理解码（PNG/JPEG/BMP/TGA/GIF/DDS/KTX……）、Tiled `.tmx` 地图导入、音频解码（WAV/OGG/MP3 + 流式 BGM） |
| `Niantu.Content` | 数据驱动内容表（能力扩展包，零引擎依赖）：`ContentLoader`/`ContentTable<T>`/`ContentRow`——响亮校验的表加载 + id 查找，行形状游戏自定义 |
| `Niantu.Input` | `ActionMap` 动作映射：键 / 手柄按钮 / 手柄轴 / 触摸区域 / 滑动手势 / 量化模拟轴 |
| `Niantu.GameApi` | `IGame` / `GameRegistry` 合约——你的游戏实现它并显式注册（游戏特化代码 = 层 3，住仓库外项目或 `examples/games/`，见 docs/layering.md） |
| `Niantu.Genres` | 游戏类型通用件（层 2）：某类型的业内通用做法的参数化抽象，按需引用 `Niantu.Genres.<Genre>`——现有 `Niantu.Genres.Platformer`（`OneWaySolid`/`AutoMover` 组件 + `PlatformerCollision.OneWayLand` + `MoverSystem` 平台运动学惯例件） |
| `Niantu.Abstractions` | 平台与渲染契约（自定义平台适配器/渲染器时才需要碰） |

## 对游戏开发者的承诺（稳定面）

以下契约在 v1 内**冻结**（破坏性变更 = 主版本号），做长期项目可以依赖：

- **存档兼容**：快照格式 v1（规范紧凑 JSON + FNV-1a 64 哈希）；新增字段一律条件写出，历史快照永远可读；
- **确定性**：同 build + 同 seed/输入 → 同快照/哈希（**支持面 = Windows x64 / Linux x64**，双平台
  CI 回归、冻结哈希逐位一致，模拟数学面有合同与测试执法）；
- **CLI 面**：`run`/`replay`/`events`/`describe`/`eval` 命令集、退出码 0/1/2/3、稳定错误码、`--json` 输出形状只加不删；
- **调试协议**：JSON-RPC 方法与 MCP 工具（21 个）语义稳定；
- **输入流/回放文件**：加性扩展，旧回放永远可校验。

**稳定面冻结声明（v3.0.0，2026-12-26）**：M13–M17 全程未变更快照格式 v1、回放格式、
任务格式与调试协议；上述清单**冻结不动**（后续只做加性扩展）。

明确**不承诺**：真机手感/触控/听感的体验品质（挂账清单见 [docs/device-checklist.md](docs/device-checklist.md)）。

## 已知限制（做游戏前需要知道）

- **文本**：两条路——内置 8×8 ASCII 点阵（调试/HUD）+ **atlas 中文文本**（`fonts/` 图集字体：
  CJK 断行含避头尾、多行、左/中/右对齐；生成器 `tools/font-atlas.ps1` 离线出图集，
  运行时零字体光栅化）。
- **UI 原语**：`NineSlice` 九宫面板、`UiLayout` 堆叠/网格/锚定布局、`UiInteraction`
  hit-test 与焦点导航（键盘/手柄）、`UiElement`/`UiFocus`——对话框、菜单、物品栏、tooltip
  由游戏侧组合（demo: `examples/ui.scenario.json`）；完整差距对照见 [docs/scope.md](docs/scope.md) 附录。
- **宿主资产挂载**（工作目录，CLI / `niantu-play` / `niantu-debug` 同式）：
  `textures/` 图像、`fonts/` 图集字体（`<名>.json` + 同名图）、`audio/<cue>.(wav|ogg|mp3)` 音效。
- **音频**：播放 WAV/OGG Vorbis/MP3（`audio/<cue>.wav|.ogg|.mp3`，无扩展名按 wav→ogg→mp3 定序解析；
  BGM 流式解码、循环无缝重绕；解码层见 `Niantu.Assets.AudioLoader`）。
- **渲染**：CPU 光栅化 + SDL 呈现，默认逻辑视口 320×180（大小由场景给定，SDL 窗口整数缩放）。
- **旋转/翻转是渲染层能力**：碰撞仍是轴对齐；遮挡剔除对旋转体保守跳过。
- **y-sort 已支持**：`YSort` 组件在同 `Layer` 内按脚底（`Position.Y + Size.H`）或自定义 `Key`
  动态排绘制序（平局按 `EntityId`，帧确定性不变）；未带组件的精灵保持历史序。
- **Tiled 导入是薄层**：正交地图、方形 tile、**一层一 tileset**（多 tileset 地图按层绑定，
  一层混刷多素材报错提示拆层）；多层瓦片合成与逐层碰撞开关已支持（`TilemapLayers`）；
  hex / 无限地图 / 多边形对象 / 图块集混刷明确报错。
- **碰撞够用即止**：AABB/圆/瓦片 + 最小推出；无斜坡。单向平台 + 移动平台载人是
  `Niantu.Genres.Platformer` 可选惯例件（垂直隐式载人 = 调度序合同，水平载人与手感常量留游戏侧）。
- **玩法上层建筑是游戏侧代码**：任务/对话/物品栏/连段/种植等规则由你的系统实现（引擎只给底座）——
  这是 [docs/scope.md](docs/scope.md) 的分层设计，不是缺失。
- **程序生成写在你的系统里**：场景文件不带随机生成器（RNG 状态随快照给定）；地牢/掉落等生成逻辑
  在游戏系统中实现，一样确定性可复现。
- **平台**：只支持原生 **Windows / Linux**（双平台 CI 回归）。**macOS 不支持，也没有支持计划**
  （不是容量问题、不等条件，就是不做）；web/wasm 同样明确不做；
  无可视化编辑器（将来也只是调试协议的一个客户端）。

## 现状与路线

- **现状**：游戏两条路——(1) 引擎仓库内经 `niantu new-game` 生成、编译期注册进 `Builtins`，
  编进 `niantu` / `niantu-play` / `niantu-debug` 三个宿主；(2) **仓库外独立项目**：`niantu
  new-game --external` 生成骨架（或手写，见 `examples/external/`），引合约层 `Niantu.GameApi`
  写 `IGame`，游戏自己的 `main()` 显式注册给宿主入口（CI 独立构建 + 判分）。发布支持 NativeAOT
  单文件与 `dotnet tool`（`Niantu.Tool`）两条路线（`tools/release.ps1`）。
- **既定路线（B 派）**：游戏是独立项目，引擎是引用的库（code-first、无编辑器、游戏方拥有 `main()`）。
  迁移三件事（NuGet 打包 / 外部 `IGame` 注册 / 仓库外脚手架）见 [docs/design.md](docs/design.md) §8.2，
  实施切片与顺序见 [docs/migration-plan.md](docs/migration-plan.md)；**三件事已全部完成**
  （2026-12-24）——`Niantu.*` 全家桶 **0.1.0** 可 `dotnet pack`（本地 feed），外部模板默认走
  `PackageReference`，「快照格式 v1」冻结于 [docs/compatibility.md](docs/compatibility.md)；
  六款小样（solution 外、外部显式注册形态）在 `examples/games/`，由 CI 跑整线回归（平台跳跃 / 星夜灯塔 VN /
  M14 刷宝 ARPG「烬火地牢」/ M15 剧情向队伍 RPG「星痕同行」/ M16 生活模拟「晴坪农场」/
  M17 横版清版「铁巷拳影」，**验收线 6/6，v3.0.0**；#1/#2/#3/#4/#5 差距表全部终局收口，
  稳定面冻结声明见上；整线 `verify.ps1` 132/132 全绿）。
- **代码分层纪律（2026-12-25）**：三层结构落地（[docs/layering.md](docs/layering.md)）——
  引擎核心（层 1）/ 游戏类型通用件（层 2，`Niantu.Genres.<Genre>`）/ 游戏特化（层 3，**只以
  `examples/` 形态在库**）。内置示例游戏搬 `examples/games/`，`Niantu.Genres` 首件 = 平台运动学
  惯例件（`Platformer`），依赖方向由 CI 守门测试执法；包版本 **0.9.1**。后续新类型的通用做法
  按"第二用户规则"上提（从一款游戏长出的代码先按层 3 对待）。
- **缺口发现口径（2026-12-25 修订）**：缺口靠**需求拆解表**自顶向下发现——把目标游戏类型拆到
  系统级逐项对账（[docs/requirements-breakdown.md](docs/requirements-breakdown.md)），
  **不做小样撞缺口**；小样只做验收/实证（scope.md 附录「验收记录」）。
  差距表已收口（2026-12-25），排期见 [docs/v3-plan.md](docs/v3-plan.md)。

## 更多文档

| 文档 | 内容 |
| --- | --- |
| [docs/scope.md](docs/scope.md) | 引擎范围：目标游戏类型、能力边界、拒绝线、现状差距附录 |
| [docs/requirements-breakdown.md](docs/requirements-breakdown.md) | 需求拆解表：目标游戏的系统级拆解、缺口发现口径与差距表 |
| [docs/layering.md](docs/layering.md) | 代码分层：三层结构（引擎核心/类型通用件/游戏特化）、分类判据、依赖方向与上提流程 |
| [docs/design.md](docs/design.md) | 技术设计：架构、确定性纪律、快照/回放格式、调试协议、路线图 |
| [docs/device-checklist.md](docs/device-checklist.md) | 真机验证清单（听感/手感/触控/笔压） |
| [docs/eval-discrimination.md](docs/eval-discrimination.md) | 评测体系与区分力（给 agent 出题/验收时看） |
| [docs/migration-plan.md](docs/migration-plan.md) | 交付形态迁移（B 派）：外部游戏注册的实施切片、决策与验收线 |
| [docs/engine-gaps-plan.md](docs/engine-gaps-plan.md) | 缺口④⑤实施记录（多层瓦片 + 确定性 A*） |
| [docs/input-gaps-plan.md](docs/input-gaps-plan.md) | 输入层差距与实施记录（Godot 基准，A/B 两档） |
| [docs/audio-gaps-plan.md](docs/audio-gaps-plan.md) | 缺口⑧实施记录（WAV/OGG/MP3 解码面 + 流式 BGM） |
| [docs/kinematics-gaps-plan.md](docs/kinematics-gaps-plan.md) | 缺口⑥实施记录（平台运动学惯例件） |
| [docs/content-gaps-plan.md](docs/content-gaps-plan.md) | 缺口⑦实施记录（内容表模式 + 类型特化三原则） |
