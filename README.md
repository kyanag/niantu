# Niantu（粘土引擎）

[![ci](https://github.com/kyanag/niantu/actions/workflows/ci.yml/badge.svg)](https://github.com/kyanag/niantu/actions/workflows/ci.yml)

> 粘土引擎：像小时候玩粘土游戏一样，先捏起来、能玩，再把"为什么坏了"查清楚。

Niantu 是一个面向 AI coding agent 的确定性、headless 优先的 2D 游戏引擎骨架（.NET 10 / C#）。
目标是让 agent 能**查询状态、复现问题、停在出问题的 tick、问清"为什么"**，而不是靠截图和 print 猜。

当前状态：**M0/M1 垂直切片可用**（固定 tick、ECS、快照/回放、watch、查询、因果事件链、
draw list + 不可见原因、软件参考渲染器输出 PNG/ID buffer、CLI、headless 示例游戏、53 个自测），
**M2 第一步已落地**：SDL3 窗口 + 键盘动作映射 + 固定 tick 循环 + 实时输入录制回放文件
（`niantu-play`），SDL 渲染器消费同一 draw list 并与软件渲染器逐帧对齐（读回像素断言）。
**M3 生成器与调试服务已落地**：`Niantu.CodeGen`（Roslyn source generator）为组件生成规范 JSON 编解码器、
schema 与字段访问器，运行时零反射；快照字节与哈希与反射时代**逐字节一致**（有冻结测试）；
AOT 发布警告清零（IL/裁剪警告 0 条，仅剩环境前置的 MSVC 链接器）。
常驻调试服务 `niantu-debug`：stdio 或 TCP（`--tcp PORT`）JSON-RPC 2.0 + MCP 工具层（19 个工具），多会话路由，step/continue/watch/query/
explain/what-at/why-not-visible/snapshot/restore/replay/crash-bundle 一步到位。
**M4 标准库第一片已落地**：`Niantu.Std2D` 通用 2D 组件（Position/Size/Sprite/Velocity/Camera/Animator/Text）、
确定性碰撞（AABB/圆/瓦片 + 最小推出向量）、`SpatialHash` 宽相、`TilemapData` 瓦片资源、
相机帧提取、`MovementSystem`/`AnimationSystem`——Demo 已迁移到标准库组件，快照哈希零漂移。
**文本与音频命令已落地**：内置 8×8 公有领域点阵字体（`BitmapFont`，全部渲染器共享字形展开，
帧级逐像素一致）、`Text` 组件 + draw list `TextCommand`（含不可见原因码）；
音频命令走 `TickContext.PlayCue` → 会话 drain → `IAudio`（瞬态命令，不进快照/哈希），
SDL3 后端播放 `audio/<cue>.wav`。
**纹理与精灵表已落地**：`Niantu.Assets` 图像解码（StbImageSharp，按内容识别：PNG 全位面/灰度/16位/交错
+ JPEG/BMP/TGA/GIF/PSD/HDR/PNM）、
`TextureStore` 资产（主机侧内容，不进快照）、`TextureRef` 组件（精灵表源矩形）、
双渲染器最近邻采样同式——纹理帧级**逐像素一致**（含 GPU 后端）。
**M4 评测任务集已落地**：可配置场景（`Scenario` = 规范快照 + 系统列表）、`niantu eval` 任务判分器
（answer/behavior/session 三类、17 种机器可判分 check，含会话轨迹与性能预算类）、`tasks/` 自带 30 个任务（含 3 个故意留 bug 的修复题），
"修完 bug 重跑 eval 变绿"即为完整工作流。

完整设计和路线图见 [`docs/design.md`](docs/design.md)。

## 稳定面（v1.0.0 起）

以下契约在 v1 内**冻结**（破坏性变更 = 主版本号）：

- **快照格式 v1**：规范紧凑 JSON（字段序即契约），哈希 = 其字节的 FNV-1a 64（16-hex）；新增字段一律条件写出，历史字节零改动
- **确定性合同**：同 build + 同平台 + 同 seed/输入 → 同快照/哈希；模拟数学面只用整数、`+−×÷`、`Sqrt`、`Min/Max/Clamp/Floor/Abs`（design §3.1 第 7 条，测试扫描执法）
- **CLI 面**：命令集（`run`/`replay`/`events`/`describe`/`eval`）、退出码 0/1/2/3、稳定错误码、`--json` 单行输出形状（只加不删）
- **调试协议**：JSON-RPC 方法与 MCP 工具（21 个）语义稳定；多会话路由、`gameId` 会话绑定
- **输入流格式**：动作/指针/模拟/触点四类事件与回放文件（含中段起点/检查点），加性扩展
- **评测任务集**：answer/behavior/session 三类、17 种 check 词表

明确**不承诺**的部分：真机手感/触控/听感体验（A2 挂账）、macOS CI（容量恢复后回矩阵）。

## 快速开始

在 `F:\projects\Niantu` 目录下：

```powershell
dotnet build Niantu.slnx
dotnet run --project tests\Niantu.Tests\Niantu.Tests.csproj --no-build
```

CLI 工程输出可执行文件 `niantu`（例如 `src\Niantu.Cli\bin\Debug\net10.0\niantu.exe`）：

```powershell
# 列出组件、字段、资源、系统顺序（schema 发现）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- describe --json

# 无输入跑 200 tick
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 --json

# 用示例输入收集一颗宝石并躲避
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --get player.Position.X --get player.Health.Hp --json

# watch 停在首次死亡 tick，并输出死亡因果链（contact -> damage -> died）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 1200 --seed 42 `
  --stop-when "player.Health.Hp<=0" --why-died --json

# 软件参考渲染器生成 PNG，按像素回答 what-at，并解释实体为何没被画出来
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 120 --seed 42 `
  --shot out\frame.png --what-at 44,94 --why-not-visible ghost --json
# 结果：ghost 被跳过，code=Invisible（"Sprite.Visible = false"）；offscreen.sign 的 code=Offscreen

# 录制、回放并校验状态哈希（--checkpoints N 把中途检查点写进回放，逐点校验漂移）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 120 --seed 42 `
  --input examples\inputs.json --record out\run.replay.json --checkpoints 40 --snapshot-out out\snap.json --json
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- replay out\run.replay.json --json
# 中段录制：--from-snapshot 搭配 --record，起始快照随回放文件携带
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 200 --from-snapshot out\snap.json `
  --record out\mid.replay.json --checkpoints 40 --json

# 事件日志：落盘（规范 JSON + FNV 哈希 + 聚合）、回灌校验、离线分析
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --events-out out\events.json --json
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --events-in out\events.json --json
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- events out\events.json --type gem.spawned --json

# 内置游戏：Breakout（动作）/ Sokoban（解谜），--game 全链分发（run/replay/describe/eval/debug）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --game niantu.games.breakout --ticks 300 --seed 0 --json
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- describe --game niantu.games.sokoban --json

# 从快照恢复继续跑到 tick 200（最终哈希与不中断跑满 200 tick 相同）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- run --from-snapshot out\snap.json `
  --ticks 200 --input examples\inputs.json --json
```

窗口宿主 `niantu-play`（SDL3 窗口 + 键盘 + 固定 tick 循环 + 实时输入录制）：

```powershell
# 打开窗口玩示例游戏：方向键 / WASD 移动，Esc 退出
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build

# 玩完自动写出回放文件，退出后可用 `niantu replay` 复现同一哈希
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- --record out\play.replay.json
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- replay out\play.replay.json --json

# 无窗口自动化冒烟（SDL dummy 驱动，跑满 tick 自动退出并录制）
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- `
  --headless --turbo --ticks 120 --seed 42 --record out\play.replay.json --json

# 自定义按键映射（键名是 SDL scancode 名，如 Left/A/Space）
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- --map examples\keymap.json
```

常驻调试服务 `niantu-debug`（JSON-RPC 2.0，换行分隔，一个请求一行、一个响应一行；`--tcp PORT` 时服务多个客户端并共享会话）：

```powershell
$requests = @'
{"jsonrpc":"2.0","id":1,"method":"debug/start","params":{"seed":42}}
{"jsonrpc":"2.0","id":2,"method":"debug/continue","params":{"stopWhen":"player.Health.Hp<=0"}}
{"jsonrpc":"2.0","id":3,"method":"debug/why-died"}
{"jsonrpc":"2.0","id":4,"method":"debug/crash-bundle","params":{"path":"out\\crash.json"}}
'@
$requests | dotnet run --project src\Niantu.Debug\Niantu.Debug.csproj --no-build
```

它同时讲 MCP 协议（`initialize` / `tools/list` / `tools/call`），19 个工具一一映射 `debug/*` 方法，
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
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json

# 只看 JSON 结果（每任务 expected/actual/status；groundTruth 仅对已提交答案的任务给出，防泄题）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json --json

# 题库体检：稳定性（同题 N 次通过率）、死 check、重复题
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- eval tasks --answers tasks\answers.sample.json --diagnose --runs 3
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- eval tasks --emit-blind out\blind-tasks
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- eval tasks --answers answers.json --work-dir out\blind-tasks

# 从场景文件启动（与内建 demo 等价，哈希一致）
dotnet run --project src\Niantu.Cli\Niantu.Cli.csproj --no-build -- `
  run --scenario examples\scenario.json --ticks 200 --input examples\inputs.json --json
```

> 实测（2026-12-22）：黑盒 agent 仅用 CLI + 调试协议即完成"答题 + 修 bug + eval 判分"闭环（6/6 答对、修复后 9/9）。
> 任务 JSON 为 UTF-8 BOM（PowerShell 5.1 可直接读）。真实评测用 `eval --emit-blind` 生成 agent 面题包（剥离 checks.expect、题面 ASCII 转义、不含答案钥匙），判分用 `--work-dir` 指向 agent 的工作副本——见 docs/eval-discrimination.md。
> `--why-not-visible` 可重复（`all` 为全量）、`--what-at` 可重复，输出为数组。

> `niantu-play` 与 CLI 共享同一份确定性：同一 seed + 同一动作序列 → 同一最终哈希。

硬件自检（真机听感/手感验证，见 `docs/design.md` §7）：

```powershell
# 听感：依次播放三个合成音效资产（明亮铃音 → 低沉撞击 → 下行坠落），确认顺序与音色
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- --audio-check

# 手感：窗口实时显示动作映射（手柄按钮/摇杆轴/键盘 → 动作），Esc 退出
# 迟滞检查：摇杆在边缘轻推轻放，动作不得高频开关
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- --gamepad-check

# 输入硬化全通道：触摸区域/滑动脉冲/指针准星/模拟轴条（鼠标即可验前三项），Esc 退出
dotnet run --project src\Niantu.Play\Niantu.Play.csproj --no-build -- --input-check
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
dotnet build src\Niantu.Cli\Niantu.Cli.csproj -v m
dotnet src\Niantu.Cli\bin\Debug\net10.0\niantu.dll run --ticks 200 --json
```

写新游戏用脚手架（生成 Components/Systems/Game 三件套 + 自动注册进 GameCatalog，生成物可直接
编译运行、双跑同哈希）：

```
dotnet src\Niantu.Cli\bin\Debug\net10.0\niantu.dll new-game niantu.games.asteroids
```

真机游玩三个内置游戏用 `niantu-play --game <id>`；设备到侧的验证清单（手柄模轴/多点触控/
手写笔压感/听感）见 [docs/device-checklist.md](docs/device-checklist.md)。

## 目录结构

| 路径 | 职责 |
| --- | --- |
| `src/Niantu.Abstractions` | 端口与渲染契约：`IPlatform`、`IInputSource`、`IAudio`、`IFileSystem`、`IRenderer`、`DrawList`/`TextCommand`、`BitmapFont`（内置点阵字体）、`TextureStore`/`TextureData`（纹理资产） |
| `src/Niantu.Assets` | 资产管线·图像解码：`TextureLoader`（StbImageSharp，按内容识别 PNG/JPEG/BMP/TGA/GIF/PSD/HDR/PNM → 0xRRGGBBAA；灰度/16位/交错 PNG 全支持） |
| `src/Niantu.Core` | 零依赖模拟内核：`World`、`ComponentCatalog`、`Schedule`、`TickContext`、`SimRng`、`EventTrace`、`WatchExpression`、`SnapshotSerializer`（手写规范 JSON 信封）、`SimMath`；**运行时零反射** |
| `src/Niantu.Std2D` | 通用 2D 标准库：组件（`Position`/`Size`/`Sprite`/`Velocity`/`Camera`/`Animator`/`Text`/`TextureRef`）、`Collision`（AABB/圆/瓦片 + 最小推出）、`SpatialHash`、`TilemapData`（瓦片资源 + codec）、`FrameExtractor`（相机 + 文本 + 纹理 + 不可见原因）、`MovementSystem`/`AnimationSystem` |
| `src/Niantu.CodeGen` | Roslyn source generator：为 `[Component]` struct 生成 `IComponentCodec<T>`（规范 JSON 编解码、schema、字段访问器） |
| `src/Niantu.Headless` | 无窗口适配：`NullPlatform`、`SystemFileSystem`、`RecordingRenderer`、`SoftwareRenderer`、`InputScript`、`InputRecorder`、`HeadlessSession`、`ReplayFile`、`JsonOutput`；DTO 走 STJ source-gen context |
| `src/Niantu.Input` | **设备中立输入策略层**：`ActionMap`（键/手柄按钮/手柄轴/触摸区域/滑动手势/量化模拟轴 六类词表）、`ActionInputSource`（多来源合成 + 多点触控 + 指针通道）、`InputTransition`/`PointerSample`/`AnalogChange` |
| `src/Niantu.Platform.SDL3` | SDL3 平台适配器（M2）：`Sdl3Platform`（窗口/事件泵：键盘/手柄/鼠标/触摸 → 动作与指针）、`Sdl3Renderer`（消费 DrawList，可读回像素）、`TickClock`；SDL 类型只出现在这里 |
| `src/Niantu.Demo` | 编译后的 C# 示例玩法：`player` / `slime` / `gem`，5 个固定顺序系统，draw list 提取与 `why-died` |
| `src/Niantu.Games` | 游戏注册表（`IGame`/`GameCatalog` 编译期静态表，`--game` 分发）+ 两款内置游戏：Breakout（动作）、Sokoban（解谜，整数网格零 RNG） |
| `src/Niantu.Play` | 窗口宿主 `niantu-play`：SDL3 窗口 + 固定 tick 循环 + 实时输入录制（写出 `niantu replay` 可验证的回放文件） |
| `src/Niantu.Debug` | 常驻调试服务 `niantu-debug`：stdio/TCP JSON-RPC 2.0（`debug/*` 方法、多会话注册表）+ MCP 工具层 + 崩溃包 |
| `src/Niantu.Eval` | 评测任务判分：`TaskSpec`（任务 JSON）+ `TaskGrader`（answer 比对 / behavior 断言，9 种 check） |
| `src/Niantu.Cli` | 可执行文件 `niantu`：`run`（含 `--scenario`）、`replay`、`events`、`describe`、`eval` |
| `tests/Niantu.Tests` | 控制台测试程序（53 个自测；SDL 相关用例在无显示环境时自动跳过） |
| `tasks/` | 自带评测任务集（9 个）+ 样例答案 + 坏场景/回放 fixture（`behavior-fix-ghost` 故意留 bug） |
| `golden/` | golden 帧库：参考渲染器 6 帧冻结 PNG + `manifest.json` 帧哈希（`NIANTU_UPDATE_GOLDEN=1` 再生） |
| `opencode.json` | 项目级 opencode 配置：自动挂载 `niantu-debug` MCP 服务器（19 个调试工具随每个会话可用）。注意：MCP 会话运行期间会锁住 `src/Niantu.Debug/bin`，构建前先 `/mcps` 断开或结束 `niantu-debug` 进程 |
| `examples/inputs.json` | 示例输入脚本（`{ tick, action, down }` 绝对 tick 事件） |
| `examples/scenario.json` | 示例可配置场景（规范快照初始状态 + 系统列表，与内建 demo 等价） |
| `examples/keymap.json` | 示例按键映射（SDL scancode 名 → 动作） |

## 设计要点

- **确定性**：单线程、固定 tick、固定系统顺序、SplitMix64 RNG 状态入快照、输入脚本按绝对 tick 重放。
  同一构建、同平台、同 seed/输入 → 同一快照与 16 位 FNV-1a 哈希。
- **零反射、AOT 就绪**：组件 schema/编解码/字段访问由 `Niantu.CodeGen` 生成，快照信封与运行时输出是
  手写编解码；规范 JSON 的字节就是哈希输入，格式有冻结测试锁定（改动需按版本化流程更新常量）。
- **快照是完整的模拟状态**：实体/组件、资源、tick、RNG 状态、所有 ID 的代际、当前按住的动作；
  事件日志和 draw list 是诊断输出，不参与哈希。
- **无副作用系统**：全部可变状态在 `World`；`ISystem` 实现无字段状态、通过 `Schedule` 固定排序。
- **无窗口调试**：CLI 是诊断协议的第一个客户端。未来同一套操作可暴露为常驻 JSON-RPC 服务 + MCP 工具。
- **平台隔离**：`Niantu.Core` 不引用任何平台/模板库；SDL3 适配器（已落地）放在独立的
  `Niantu.Platform.SDL3` 项目中，只实现 `Niantu.Abstractions` 端口，消费同一份 `DrawList`。

## 当前刻意未做 / 已知限制

- **音频未做**：`Niantu.Platform.SDL3.Sdl3Audio` 目前是记录 cue 的 no-op 占位；SDL3 音频后端和音频命令属于后续 M2/M4。
- **GPU 渲染走 SDL_Renderer**（本机验证为 `direct3d11` 后端），不是手写 `SDL_gpu` 管线；`Sdl3Renderer` 把每帧
  光栅化到 320×180 离屏纹理再最近邻放大到窗口（letterbox），可读回像素与 `SoftwareRenderer` 逐帧对齐。
- 组件、资源、快照与运行时 JSON 输出已零反射（M3 生成器 + 手写编解码）；**NativeAOT 发布已完成**
  （`niantu-play`/`niantu`/`niantu-debug` 三入口，AOT 二进制与 JIT 哈希/快照/输出逐字节一致，回放互认）。
  NU1903 残留已消除（2026-12-22）：升级 .NET SDK 10.0.201 → 10.0.405（ILCompiler 10.0.5 → 10.0.16，
  修复 GHSA-p3jp-9v83-76w9）后，AOT 发布不再需要 `-p:WarningsNotAsErrors=NU1903`，全链路零压制。
- 调试服务已有常驻形态（`niantu-debug` JSON-RPC + MCP + 崩溃包 + TCP 多客户端 + 多会话 +
  watch/事件断点）；尚无调试 UI、条件命中断点（忽略次数等）——编辑器将来也只是这套协议的客户端。
- 标准库已有碰撞/空间哈希/瓦片/相机/动画/文本/纹理与精灵表（`Niantu.Std2D` + `TextureStore`）与
  音频命令（`TickContext.PlayCue` 音效 + `PlayMusic`/`StopMusic` 音乐通道，SDL 双流混音、循环由宿主 `Pump` 续流）。
  图像/纹理解码：常规位图由 StbImageSharp 全覆盖，压缩容器 DDS（BC1/DXT1-BC3/DXT5 + 掩码未压缩）与
  KTX 1（未压缩 + ETC1；ETC2/ASTC 明确报不支持）。
  示例视口仍固定 320×180（相机可移动但视口大小由场景给定；SDL 窗口支持整数缩放，--shot-scale 输出整数倍放大 PNG）。
  渲染诊断随 --json 输出（`renderStats` + `frameHash`）；golden/ 帧库冻结参考渲染器输出，渲染行为回归必被测试抓住。
  音频后端播放 `audio/<cue>.wav`，无声环境只能验证管道与失败模式；听感/混音面已含在 `--audio-check` 自检（2026-12-22 听感真机验证通过，混音段待复验）。
  手柄输入已支持（按钮/摇杆轴 → 动作，阈值迟滞；--map 的 `buttons`/`axes` 段配置），真机手感待体验。
  触点通道（切片 C）已支持：多点触控逐触点位置 + 压感暴露给模拟（`ctx.Input.Touches`）、手写笔压感，
  触点进快照/输入流（`touchEvents`）；触屏/手写笔真机待体验。
- 评测任务集覆盖查询/因果/可见性/哈希回归/修 bug 六类；场景尚不支持随机生成器（RNG 状态随快照给定），
  复杂玩法编排仍需 C# 系统。
- 回放文件支持从中段快照起步（`StartSnapshot`）与中途检查点（`--checkpoints N`，逐点校验哈希），
  动作/指针/模拟三类输入流全量入文件；`--record` 可与 `--from-snapshot`/`--scenario` 组合。
- wasm/浏览器后端延期，v0 不含任何 web 代码；未来通过新的适配器实现同一组端口。
