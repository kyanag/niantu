# 粘土引擎 Niantu：AI 友好的原生 2D 游戏引擎设计与 M0/M1 骨架

> 名字：**Niantu = 粘土**，即粘土引擎。寓意像小时候玩粘土游戏一样——先捏起来、能玩，再把"为什么坏了"查清楚。
>
> 状态（2026-12-25，包版本 0.9.1）：M0/M1 无窗口垂直切片已落地，M2 第一步（SDL3 平台适配器尖刺）已落地，
> M3（source generator、零反射、常驻调试服务 + MCP、崩溃包）已落地，
> M4 标准库第一片（碰撞/空间哈希/瓦片/相机/动画）与评测任务集（可配置场景 + `niantu eval` + 36 任务）已落地，
> 文本命令（内置点阵字体）与音频命令（`PlayCue` 管道 + WAV/OGG/MP3 解码后端）已落地，
> 纹理与精灵表（`Niantu.Assets` 多格式图像解码 + 双渲染器最近邻采样逐像素一致）已落地。
> 补间（7 通道 + 10 种缓动）、旋转/翻转（SAT 统一软件光栅化）与 Tiled 薄导入（含翻转 tile→D4 朝向）已落地，契约见 §4.7–§4.9。
> **共性缺口 ①–⑧ 全部销账**（④ 多层瓦片、⑤ 确定性 A*、⑧ 音频格式面、⑥ 平台运动学惯例件、⑦ 内容数据约定 + 类型特化三原则 §9-25；
> 实施记录见 [engine-gaps-plan.md](engine-gaps-plan.md) / [audio-gaps-plan.md](audio-gaps-plan.md) /
> [kinematics-gaps-plan.md](kinematics-gaps-plan.md) / [content-gaps-plan.md](content-gaps-plan.md)），
> 输入层 A/B 档已落地（[input-gaps-plan.md](input-gaps-plan.md)），B 派交付形态迁移已完成（[migration-plan.md](migration-plan.md)）；
> **三层分层纪律已落地**（§9-26 / [layering.md](layering.md)，2026-12-25）：示例游戏搬 `examples/games/`（层 3 只以
> examples 形态在库、不进包面），层 2 `Niantu.Genres` 首件 = 平台运动学惯例件（`Niantu.Genres.Platformer`），
> 依赖方向 `1 ← 2 ← 3` 由 `LayerBoundaries` 守门；包版本 0.9.1。
> 项目位于 `F:\projects\Niantu\`。
>
> 已实现且通过测试：固定步长 tick、World/ECS、组件 schema（**Roslyn source generator 生成**）、
> 确定性 RNG、JSON 快照与 FNV-1a 状态哈希（规范字节有冻结测试）、输入脚本回放、watch 停止条件、
> `--get` 路径查询、事件因果链（`why-died`）、不可变 draw list、软件参考渲染器（PNG + 实体 ID buffer）、
> `run` / `replay` / `events` / `describe` / `eval` / `new-game` / `observe` 七个 CLI 命令、三个内置游戏（demo / Breakout / Sokoban；平台跳跃 / VN 小样已真搬迁出仓库，见 §8.2 第 4 条）和 82 个自测。
> M2：SDL3 窗口 + 键盘/手柄动作映射（`ActionMap`）+ 固定 tick 循环（`TickClock`）+ 窗口宿主
> `niantu-play`（实时输入按生效 tick 录制为回放文件，`niantu replay` 校验同哈希）+
> `Sdl3Renderer` 消费同一 draw list 并与 `SoftwareRenderer` 帧级对齐（读回像素断言）；
> NativeAOT + SDL3 尖刺已验证（见 §7）。
> M3：`Niantu.CodeGen` 为 `[Component]` struct 生成规范 JSON 编解码器、schema 与字段访问器；
> 快照信封、资源、DTO、运行时输出全部去反射；重构前后快照字节/哈希逐字节一致；
> AOT 发布全链路 0 条 IL/裁剪警告；AOT 发布与验证已完成（2026-12-22，AOT 与 JIT 哈希/快照/输出逐字节一致）。
> 调试服务 `niantu-debug`：stdio JSON-RPC 2.0 + MCP 工具层（21 工具）+ 崩溃包（快照 + 输入 + 事件链 + 版本）。
>
> 尚未实现（见 §8）：高级表现层（粒子已有生命周期系统；更丰富的特效类待扩）、wasm/浏览器后端、编辑器。

## 1. 出发点：AI 做游戏，难在调试而不是写代码

对后端开发者来说，这个引擎最准确的类比是：**一个确定性的、内存里的游戏后端服务**。
AI 写游戏代码通常不缺语法能力，缺的是观察和验证手段。常见痛点和引擎对策：

| AI 的痛点 | 表现 | 引擎对策（后端类比） |
| --- | --- | --- |
| 隐藏状态 | 只能靠改代码打印坐标、血量 | 按路径查询状态，`describe` 列出组件/字段/系统（in-memory DB + schema） |
| 不可复现 | "昨天/上一次跑还有 bug" | 固定 tick、固定系统顺序、注入 RNG、完整输入日志 + 快照（DB snapshot + WAL） |
| 依赖 print 调试 | 每查一个问题就加日志、重编译 | watch 条件停在指定 tick；事件带 parent 因果链（结构化 tracing） |
| 看不见为什么没画出来 | 改了 Sprite 还是黑屏，靠猜 | draw list 提取时记录每个未绘制原因；软件参考渲染器生成 PNG 和 ID buffer（下游 DTO + 参考实现） |
| 输出淹没上下文 | 海量日志/整帧像素 | `--json` 单行摘要、`--trace` 按需展开、事件计数（机器可读输出 + 分页） |

核心立场：**AI 友好 = 可查询、可复现、可停在问题 tick、可解释"为什么"**，而不是在运行时接入 LLM。

## 2. 范围与非目标

- **目标**：AI coding agent 用 C# 编写、调试 2D 游戏；原生跨平台；headless 优先；机器可读输出优先。
- **目标游戏类型（范围的"为什么"）**：Niantu 是个人项目，不追求功能完备（不追赶 Cocos/Unity 的功能清单）。
  功能边界由六类游戏类型反推：生活模拟/经营（星露谷物语）、横版清版动作（双截龙2、恐龙时代/三国志）、
  平台跳跃（马里奥）、剧情向队伍 RPG（Inotia）、视觉小说（galgame）、刷宝 ARPG（暗黑破坏神2）；
  撑不到这些游戏的功能不做。能力面映射与拒绝线详见 [scope.md](scope.md)。
- **语言**：游戏逻辑和引擎都是编译后的 C#（当前 .NET 10 SDK 10.0.201，JIT 开发，NativeAOT 为发布目标）。
  场景/输入/回放可以是声明式 JSON；**不引入脚本运行时**，也不做任意 C# 代码求值的断点表达式。
- **确定性**：单线程模拟、固定 tick、固定系统顺序、显式注入 RNG 和输入、固定序列化顺序。
  确定性承诺先限定在"同一构建 + 同一平台"；跨平台统一数学后续经 `SimMath` 收敛到定点/确定性实现。
- **平台**：v0 只做原生；**web/wasm 明确推迟**。当前 `.NET 10 + SDL3` 没有实用的 wasm 路径
  （社区方向需要 .NET 11 + Emscripten 静态库）。未来浏览器后端应通过 `Niantu.Abstractions`
  新写适配器（`JSImport` + WebGL2/WebAudio/DOM 输入），或等 SDL3 wasm 可行；不把 web 代码混进 v0。
- **不做**：fork/魔改 Godot、LÖVE、Defold；不在 Bevy 上包一层；v0 不追求可视化编辑器、移动端、复杂物理和高级着色器。
  编辑器将来也只是协议的一个客户端。
- **热重载不是依赖**：靠确定性快照恢复 + 快速重启即可。
- **交付形态（B 派路线，2026-12-23 决策）**：目标形态是"**游戏是独立项目，引擎是引用的库**"——
  code-first、无编辑器、游戏方拥有 `main()`。判断依据：AI 时代"自建工具/管线/基础设施"的成本被
  coding agent 大幅压缩，而确定性、可查询、可复现、可验证的价值上升——B 派的短板（无编辑器、
  工具自负）不再是决定性差距，长板（代码即内容、结构清晰、天然可测试）恰是 agent 最需要的。
  当前交付形态是**过渡态**：游戏在引擎仓库内经 `niantu new-game` 生成、编译期注册进 `GameCatalog`
  并编进宿主二进制（零反射 / NativeAOT 契约的连带结果）；迁移三件事见 §8.2。

## 3. 架构总览

```
 游戏代码（层 3 · examples/games 或仓库外游戏；编译后的 C#：组件 struct + 无状态 System）
        │ 只通过 World / TickContext 读写
        ▼
 Niantu.Genres（层 2 · 游戏类型通用件：某类型的业内通用做法，参数化；Niantu.Genres.<Genre>）
        │ 只引用引擎核心，类型件不进核心
        ▼
 Niantu.Core（零平台依赖、零第三方依赖、零反射；组件编解码/schema 由 Niantu.CodeGen 编译期生成 · Niantu.Std2D 通用 2D 标准库）
   World/ECS · ComponentCatalog · Schedule · TickContext · InputState
   SimRng · EventTrace · SimMath · WatchExpression · SnapshotSerializer · IComponentCodec<T>
        ▲
        │ 不直接引用任何窗口/输入/音频库
 Niantu.Abstractions（端口 + 渲染 DTO：DrawList / DrawCommand / NotDrawn）
   IPlatform · IInputSource · IAudio · IFileSystem · IRenderer
        ▲                                     ▲
        │                                     │
 Niantu.Headless（已完成）              Niantu.Platform.SDL3（M2 尖刺已落地）
   NullPlatform · RecordingRenderer        Sdl3Platform（窗口 · 事件泵 · ActionMap）
   SoftwareRenderer（PNG + ID buffer）     Sdl3Renderer（消费 DrawList · 读回对齐）
        ▲
        │
 Niantu.Cli（已完成） · Niantu.Play（窗口宿主，已完成） · Niantu.Debug（常驻 JSON-RPC + MCP，已完成）
        │
   AI agent（curl / CLI / MCP）
```

能力分层："成熟库在线以下，语义归自己所有"：

- **线下**（只做能力）：SDL3（窗口/输入/音频）、`StbImageSharp`、`FontStashSharp`、`ppy.SDL3-CS`、
  `NVorbis`（OGG Vorbis 解码）、`NLayer`（MP3 解码）
  或 `edwardgushchin/SDL3-CS` 绑定、`System.Text.Json`、`MemoryPack`（后续二进制快照）。
- **线上**（自研语义）：组件与 schema、系统顺序、快照/回放格式、事件因果模型、查询/watch 语言、
  draw list 与未绘制原因、诊断命令与错误码。**不为一个库发明 DSL，也不把语义泄漏给库。**

后端概念映射：

| 引擎概念 | 后端类比 |
| --- | --- |
| `World` + 组件/资源 | 内存数据库 / 单例配置表 |
| `ISystem` + `Schedule` | 固定顺序执行的定时任务/管道中间件 |
| `TickContext`、`SimRng` | 注入的时钟和随机源；所有可变状态显式传入 |
| `EventTrace` + `CausedBy` | 领域事件 + 分布式 tracing 的 parent span |
| `WorldSnapshot` | DB 快照；`InputScript` + seed 相当于 WAL |
| `DrawList` | 向下游渲染器发布的不可变 DTO / 视图 |
| `SoftwareRenderer` | 参考实现，用来验证 DTO 和做像素级断言 |
| Debug 协议 / CLI | Actuator / admin API；agent 是调用方 |

### 3.1 不可破坏的纪律

1. 模拟层只通过 `World` / `TickContext` 变更状态；所有影响未来模拟的可变量（实体、组件、资源、
   RNG 状态、tick、按住的动作）都进入快照。
2. System 无状态：字段只放常量；每次 tick 按 `Schedule` 中固定顺序调用，单线程、按实体 ID 升序遍历。
3. `Niantu.Core` 不引用平台库，不出现 SDL/窗口/音频类型。所有平台能力走 `Niantu.Abstractions` 端口。
4. 默认产生机器可读输出，错误有稳定 code；自然语言只作为 `message` 附带。
5. 先 headless，再窗口；先诊断，再编辑器。窗口只是同一模拟上的一个展示适配器。
6. 事件日志、draw list 等诊断数据**不进入**模拟状态哈希；只有影响未来模拟的状态参与哈希。

7. **模拟数学面合同**（M8，机械执法）：模拟代码（`Core`/`Std2D`/`Headless`/`Input`/`Genres`/示例游戏）
   只允许整数运算、`+ - * /`、`Sqrt`（IEEE-754 精确舍入）、`Min`/`Max`/`Clamp`/`Floor`/`Abs` 这类
   逐位可移植操作，以及 `SimMath` 自带的确定性超越函数实现（`SinDegrees`/`CosDegrees`：度数域象限折叠 +
   多项式，纯 `+ - * /` + IEEE 余数、逐位可移植）；**禁止平台 transcendentals**（`Sin`/`Cos`/`Atan2`/`Pow`/`Log`
   等——libm 逐平台不同）。
   测试 `math: simulation surface is transcendental-free with locked hashes` 扫描源码执法（确需例外的行
   标 `// math-contract: allow`），并锁定跨平台哈希语料——CI 的 Windows/Linux 同跑同断言即"同哈希合同"的持续验证。

8. **三层分层纪律**（详见 [layering.md](layering.md)）：引擎核心（层 1）/ 游戏类型通用件（层 2，
   `Niantu.Genres`）/ 游戏特化（层 3）。游戏特化代码只允许以 `examples/` 形态留在仓库；依赖方向
   `1 ← 2 ← 3` 由 CI 守门测试（`LayerBoundaries`）机器化执法，层 3 不进包面。

### 3.2 稳定面与破坏性变更流程

稳定面清单（自哪个版本冻结哪些面）见 README「稳定面」；这里是**改动流程**：

1. **兼容新增**（只加不删）：新字段条件写出、新 check 词表项、新命令/旗标、新输出键——直接进，
   版本号按 minor 走。哈希合同面的历史字节必须零改动（新增字段默认不写出）。
2. **不兼容改动**（删字段、改语义、改字节）：先在上一 minor 标注弃用（文档 + 机器可读警告），
   下一 major 才落地。快照格式与冻结语料的字节永不追溯改写——格式升级 = 新旧并存换版本号。
3. **哈希合同面是硬线**：跨平台哈希语料、冻结常量只有"条件写出的新增"一种合法变更；任何历史
   字节变动 = 事故，按 bug 修复而不是按版本演进处理。
4. **弃用边界 = major 版本号**（v1 → v2）：跨 major 的行为差异在版本注记与 README 稳定面段注明。

## 4. 核心概念与当前实现

### 4.1 ECS（轻量、够用）

- `Entity(int Id, int Generation)`：回收 ID 时递增 generation，避免悬空句柄。
  空闲 ID 用有序集合管理，**总是优先复用最小空闲 ID**，因此快照不需要额外记录分配顺序。
- 组件是 `struct`，用 `[Component("Name")]` 声明稳定名字。`Name`（调试名）由 Core 自动注册。
- `World` 持有按类型/名字索引的组件存储、资源字典和代际表。系统用 `Query<T>()`
  按实体 ID 升序遍历；写入用 `Set<T>`，读取用 `Get<T>` / `TryGet<T>`。
- 组件 schema（名字、CLR 类型、字段名/类型）、规范 JSON 编解码与字段访问器由 `Niantu.CodeGen`
  （Roslyn source generator）从 `[Component]` struct **编译期生成**，运行时零反射；供 `describe`、
  快照和错误提示使用。不支持的字段类型/形状在生成期报错（NIANTU001–003），错误信息点名字段。
  Core 为自己的 `Name` 组件手写编解码器；资源值同样走 `IResourceCodec<T>`（内置基本类型 + 可传自定义）。

### 4.2 固定 tick 与输入

- `HeadlessSession` 拥有 tick 计数、`SimRng`、`InputState`、`EventTrace`、`World`、`Schedule`。
- 每个 tick：先按绝对 tick 号把 `InputScript` 的事件应用到 `InputState`（按住语义，同 tick 按文件顺序），
  再构造 `TickContext` 调用 `Schedule.Tick`，最后保存更新后的 RNG 状态并令 `tick++`。
- 输入动作是稳定的字符串（示例：`move.left/right/up/down`），与具体键位解耦；平台适配器负责把原始事件翻译成动作。
- RNG 为 SplitMix64，状态（`ulong`）进快照；示例游戏用它生成宝石位置。

### 4.3 事件因果链

`TickContext.Emit(type, source, data, causedBy)` 产生带自增 ID、tick、来源实体名、可选父事件 ID 和
字符串字典数据的 `SimEvent`。`EventTrace.Chain(id)` 从根因走到目标事件；默认保留 10 万条。
示例游戏在伤害路径上发出：

```
contact(slime.alpha, {with: player})            # 碰撞
  └─ damage(slime.alpha, causedBy=contact, {target: player, amount: 1, hp: ...})
       └─ died(player, causedBy=damage, {killer: slime.alpha})
```

`why-died` 直接取最近一次 `died` 的因果链，无需解析打印文本。注意：事件日志是诊断数据，不进快照，
恢复快照后会重新开始记录；它不参与状态哈希。

### 4.4 快照、哈希与回放

- `WorldSnapshot`（JSON，紧凑单行）：`version`、`tick`、`rngState`、`heldActions`、所有实体 ID 的
  `generations` 数组、存活实体（按 ID 升序）及其组件（按 schema 注册顺序，组件值来自生成的规范 codec）、
  资源（按名字排序）。
- `SnapshotSerializer` 固定序列化顺序；`Hash` 对规范 JSON 字节做 FNV-1a 64，输出 16 位十六进制。
  它覆盖 tick、RNG、按住输入、实体/组件/资源；不覆盖事件与绘制列表。
- `InputScript` 是绝对 tick 的动作事件列表（`{tick, action, down}`）。`ReplayFile` 记录
  `game`、`seed`、`startTick`（当前必须 0）、`finalTick`、`stopReason` 的表达式（`stoppedBy`）、
  期望 `finalHash` 和实际影响模拟的 `inputs`。
- 恢复时，`HeadlessSession.FromSnapshot` 导入世界状态，并用快照里的 `heldActions` 恢复按住状态，
  因此快照之后的事件只应用未来 tick；恢复后继续运行与不中断运行在同一 tick 哈希一致（已有测试覆盖）。

### 4.5 watch 与查询路径

- 统一路径语法：`entity.Component.Field`，例如 `player.Health.Hp`、`player.Position.X`、
  `player.Name.Value`。字段名**大小写敏感**，必须与 `describe --json` 输出的字段名完全一致。
- `World.GetPathValue` 供 `--get` 使用；错误会列出已知组件/字段/实体，便于 agent 自我修正。
- `WatchExpression` 只支持 `path <op> number`，`op` 为 `< <= > >= == !=`；数字使用 invariant culture。
  每个 tick 结束后求值，条件首次为真就停止，并在结果中返回 `stopReason: "watch"` 和 `stopDetail`。
  它不是图灵完备表达式，也不执行任意代码。

### 4.6 Draw list、可见性原因与软件参考渲染器

- 渲染契约在 `Niantu.Abstractions.Rendering`：`DrawList(Width, Height, Commands, NotDrawn)`；
  `DrawCommand(EntityId, EntityName, Layer, Bounds, Color, Alpha)`，颜色 `0xRRGGBBAA`，
  可选 `Texture`/`Source`/`Rotation`/`PivotX`/`PivotY`/`FlipX`/`FlipY`（见 §4.8/§4.9）。
  渲染器只消费 draw list，不读取 `World`。
- 示例的 `ExtractFrame(world)` 遍历所有带 `Name` 的存活实体，按顺序检查并产出 draw command 或
  `NotDrawn` 原因：`NoPosition`、`NoSize`、`NoSprite`、`Invisible`、`AlphaZero`、`ZeroSize`、
  `Offscreen`；绘制命令按 `(Layer, SortKey, EntityId)` 排序（`SortKey` 来自 `YSort` 组件：
  脚底 `Position.Y + Size.H` 或自定义 `Key`；无组件的精灵为 0，保持历史 `(Layer, EntityId)` 序）。
- `SoftwareRenderer` 光栅化 draw list：RGBA 帧缓冲、简单 source-over alpha、实体 ID/名字 buffer
  （`what-at` 用）、无依赖 PNG 编码（zlib + CRC32）。示例开局含 `ghost`（`Sprite.Visible=false`）和
  `offscreen.sign`（在 320×180 视口外），用于演示 `why-not-visible`。
- `RecordingRenderer` 只保存帧，供测试/后续断言使用。`Sdl3Renderer` 消费完全相同的 draw list
  （经共享软件光栅化呈现，见 §4.9）。
- **文本命令**：draw list 另有 `TextCommand`（实体 id、文本、bounds、颜色、透明度、缩放），来自 `Text`
  组件的文本提取路径（无需 Size/Sprite；原因码 `EmptyText`/`InvalidScale`/`AlphaZero`/`Invisible`/`Offscreen`）。
  字形由 `Niantu.Abstractions.BitmapFont`（内置 8×8 公有领域点阵字体，行字节 LSB-left）展开为像素横条矩形；
  真机 UX 验证曾发现字形水平镜像（对称样例 "HP 10" 无法暴露、小写文本现形）——已修，并以非对称字形 L/S 断言锁定，
  **所有渲染器共享同一展开**——文本的帧级像素对齐（含 scale>1）逐像素相等，glyph 像素照常进 ID buffer。
  文本在四边形之后绘制（标签置顶），按实体 id 排序。
- **纹理与精灵表**：draw list 的 `DrawCommand` 可带 `Texture`（资产名）与 `Source`（精灵表源矩形，
  零尺寸=整图），来自 `TextureRef` 组件。纹理是主机侧资产（`TextureStore`），不进快照/哈希；
  提取期可校验资产存在性（原因码 `NoTexture`/`MissingTexture`），渲染期缺失资产回退纯色。
  采样规则统一为"目标像素中心 + 最近邻"（对齐后的像素域），软件与 SDL 渲染器同式——
  整数对齐的纹理帧**逐像素一致**（已断言，含 GPU 后端）。图像解码在 `Niantu.Assets`（StbImageSharp，
  按内容识别格式）：PNG 全位面/灰度/16位/交错 + JPEG/BMP/TGA/GIF/PSD/HDR/PNM，解码产物统一为 0xRRGGBBAA。
- 绘制顺序按 `(Layer, SortKey, EntityId)`（`SortKey` 见 `YSort` 组件）；不透明轴对齐命令做保守遮挡裁剪（原因码 `Occluded`；
  帧哈希与金样继续有效）时无像素差异（纹理与旋转体双向跳过）。相机、文本、纹理、瓦片、旋转/翻转已由标准库覆盖（§4.8/§4.9）。
- 文本两条路：无 `TextFont` 的标签走内置 8×8 点阵（像素矩形展开，历史像素不变）；
  带 `TextFont` 的标签按 `FontAtlas` 图集排版（`TextLayout`：CJK 断行含避头尾、多行、对齐、
  tofu 补位），字形按 **alpha 蒙版填 `Text.Color`** 的着色文本规则绘制（精灵纹理块仍是
  纹理原色 + 纯色兜底，两个语义互不干扰）。度量全是整数，排版跨平台逐像素一致。
  宿主按工作目录挂载资产（CLI/`niantu-play`/`niantu-debug` 同式）：`textures/` 图像
  （`TextureLoader`）、`fonts/` 图集字体（`<名>.json` + 同名图，`FontLoader`）；图集由
  `tools/font-atlas.ps1` 离线生成，运行时零字体光栅化。
- UI 原语：`NineSlice` 在抽取期把面板实体展开成 3x3 切片网格（角不拉伸、边/中段拉伸；
  边距钳制与退化塌角规则见组件注释，Rotation/Flip 不支持——稳定原因码
  `NineSliceOrientation`），渲染器零改动；`UiLayout`（Row/Column/Grid/Anchor/Apply）
  纯浮点确定性排布；`UiInteraction` 按绘制序 (Layer, SortKey, EntityId) 取顶层做
  hit-test，焦点是 `UiFocus` 标记（快照状态，回放看到同一焦点史），方向导航空间最近
  （轴距 → 垂距 → EntityId），`MoveOrder` 按 `FocusOrder` 循环；禁用态经
  `UiElement.Disabled` 同时退出选取与焦点。

### 4.7 补间（Tween 通道契约）

- **每通道一个组件**：`TweenX/Y/W/H/Alpha/Color/Rotation`，同构字段
  `From/To/Duration/Delay/Elapsed/Easing/Mode/Finished`（字段序即规范快照序，`TweenColor` 端点为 uint）。
  并行补间（移动+淡出、缩放+旋转）就是同实体挂多个通道；串行/编排由游戏系统在 `tween.finished` 后接力。
- `TweenSystem`（system 名 `tween`）按注册 opt-in：只遍历已注册的通道组件；写目标组件
  （`Position`/`Size`/`Sprite.Alpha`/`Sprite.Color`/`Rotation.Degrees`）。
- **值语义**：普通线性插值，端点精确吸附（Once 完成时值 == `To`，不归一化）。角度补间不绕圈——
  连续旋转写 `To = From + 360`（一整圈）；`Sprite.Alpha` 应用时钳制 0..1；颜色四字节独立插值
  （中点四舍五入到整字节）。`Tweens` 门面（`MoveTo/MoveBy/FadeTo/SizeTo/SpinTo/SpinBy/ColorTo/Stop`）
  自动取当前值为 `From`，中段改目标即从当前值续接。
- **缓动白名单**（`TweenEase`，10 种，全多项式，Apply(e,0)≡0、Apply(e,1)≡1 精确）：
  Linear、Smoothstep、QuadIn/Out/InOut、CubicIn/Out/InOut、BackOut（过冲）、BounceOut。
  sin 类缓动（Elastic）因数学面合同（§3.1 第 7 条）明确不做。
- **模式**（`TweenMode`）：Once（置 `Finished`）、Loop（取模重启）、Yoyo（三角波往返，无状态）。
  `Duration <= 0` 视为立即完成。
- 补间态是快照状态（回放一致）；`tween.finished` 事件（source=实体名，data: `channel`/`to`，
  颜色目标为 `0xRRGGBBAA` 文本）是诊断输出不进哈希。规范字段序有冻结测试。

### 4.8 瓦片、图集与 Tiled 导入契约

- **字节值约定**：`TilemapData` 值 `0=空、非 0=实心`（碰撞语义，`Collision.AabbTilemap` 直接可用）；
  渲染侧 `值-1 = 图集 local id`（`ToTileBytes` 产出 `local id + 1`，超 254 明确报错）。
- **渲染元数据在 Abstractions，不进快照**：`TilesetAtlas`（纹理名 + 列数 + tile 尺寸 + margin/spacing，
  `SourceRect(localId)`）；`TileOrientations`（每格 `TileOrientation(Quarters, FlipX, FlipY)`，
  转 0..3 个 90° + 轴翻转的完整 D4 朝向集）。
- **瓦片渲染直通**（`FrameExtractor.Extract(..., tiles, tileset, orientations, tileColor, tileLayer)`）：
  相机剔除后每个可见 tile 一条 draw command（零实体开销），像素命名 `tile.X.Y`（EntityId 0，
  `what-at`/遮挡消息可定位到格子）。
- **Tiled 薄导入**（`Niantu.Assets.TiledMap`）：正交地图、方形 tile、单 tileset（内嵌或外部 .tsx）、
  有限网格；图层 CSV 或 base64（uncompressed/zlib/gzip）；object 层转生成表。越界即报错（多 tileset、
  无限地图、非正交/方形、hex 旋转标志、XML 逐 cell 格式）。
- **翻转标志 → D4 朝向映射**（TMX 语义：对角翻转先，然后水平/垂直；打包 H=1/V=2/D=4）：
  H→左右镜像、V→上下镜像、H+V→180°、D→270°+翻X（转置）、D+H→90°、D+V→270°、D+H+V→90°+翻X。
  映射表由 8 态测试锁定；翻转只影响纹理采样，纯色 tile 翻转无视觉差异。

### 4.9 旋转与翻转（渲染层变换契约）

- `Rotation` 组件（`Degrees` + `PivotX/PivotY` 中心像素偏移枢轴，全零=绕中心）与 `Flip` 组件
  （`X`/`Y` 轴镜像，透传 `DrawCommand.FlipX/FlipY`）是**呈现层**能力；
  游戏逻辑建议向量制（朝向/速度），需要角度数学时用 `SimMath.SinDegrees/CosDegrees`（确定性）。
  碰撞仍是轴对齐的（AABB/圆/瓦片）；翻转不改 bounds，遮挡剔除照常参与。
- `DrawCommand` 变换语义：**先镜像（FlipX/FlipY 关于自身中心），再绕枢轴顺时针旋转（Y-down）**。
  `Rotation % 360 == 0` 走原轴对齐快路径（golden 帧零漂移）。
- **像素覆盖**：旋转四边形与像素方块的严格正重叠（SAT 四轴）；θ=0 时数学上严格退化为
  Floor/Ceiling 规则。**纹理采样**：像素中心 → 逆旋转 → 去镜像 → 源矩形最近邻（clamp）。
- **逐像素一致由构造保证**：`Sdl3Renderer` 委托共享的 `SoftwareRenderer` 光栅化整帧后上传离屏纹理、
  SDL 只负责 letterbox 放大呈现。不使用 `SDL_RenderTextureRotated`——GPU 采样规则无法与软件规则
  逐像素对齐。读回断言验证的是上传/呈现链路。
- 遮挡剔除对旋转体双向跳过（轴对齐 `Covers` 测试不适用，保守保像素）；旋转/翻转像素照常进 ID buffer。

### 4.10 内容表（数据驱动内容约定）

游戏内容（物品/配方/作物、技能/装备/任务、对话节点……）走**内容表**：JSON 文件 +
游戏侧行读取器，由能力扩展包 `Niantu.Content` 加载（§9-25 类型特化三原则的首个应用）。

- **表形状**：`{ "rows": [ 行... ] }`；行 = JSON 对象，必带**非空唯一 `"id"`**；行序 = 文件序 =
  遍历序（确定性）。id 是状态引用行的句柄——游戏状态存 string id，不存行内容。
- **行形状游戏自定义**：行读取器是纯函数 `Func<ContentRow, T>`（`ContentRow` 提供
  Require/Optional 全类型访问器 + `Only` 拒未知字段 + `Raw` 克隆出口）；引擎不认识业务字段。
- **校验语义 = 响亮**：坏 JSON / 根非对象 / `rows` 缺失或非数组 / 行非对象 / 缺 id / 重复 id /
  未知字段 / 缺必填 / 坏类型，一律启动期 `InvalidDataException`，消息带 `{source}: {路径}`
  （`rows[3].inputs[1]`）定位。宁可炸在启动，不炸在 tick。
- **内容 = 环境**：不进快照、不进哈希（照字体/贴图/音频先例）；表加载后只读，改内容 =
  重新加载 = 新会话。
- **二段校验（跨表引用、业务规则）留游戏侧**：引擎只管形状与 id 唯一；recipe→items 引用完整性、
  对话节点 next/choices/ending 三选一这类规则是行形状的一部分，样例示范其模式
  （`examples/content-*.json` + 测试 `content: farm and dialogue tables...`）。

## 5. 已落地项目结构

> 代码分层纪律（三层：引擎核心 / 游戏类型通用件 / 游戏特化）见 [layering.md](layering.md)；
> 下面的目录树是该纪律的落地形态。

```
Niantu/
  Niantu.slnx
  Directory.Build.props          net10.0, nullable, warnings as errors, invariant globalization
  README.md
  examples/inputs.json           示例输入脚本（收集第一颗宝石并躲避）
  examples/keymap.json           示例输入映射（键/手柄按钮/手柄轴 → 动作，含阈值迟滞）
  src/
    Niantu.Abstractions/         IPlatform, IInputSource, IAudio, IFileSystem, IRenderer + DrawList DTO、
                                 BitmapFont、TextureStore/TextureData、TilesetAtlas、TileOrientations
    Niantu.Assets/               资产管线：TextureLoader（StbImageSharp 图像解码，PNG/JPEG/BMP/TGA/GIF/PSD/HDR/PNM）；
                                 AudioLoader（WAV/OGG/MP3 → S16LE，NVorbis/NLayer，流式 + 内容嗅探）；
                                 TiledMap（轻量 .tmx 导入：csv/base64 图层、外部 .tsx、object 层、翻转→D4 朝向）
    Niantu.Core/                 Entity, World, ComponentCatalog, Schedule, InputState, SimRng,
                                 EventTrace, SimMath（确定性 SinDegrees/CosDegrees）, WatchExpression,
                                 SnapshotSerializer（手写规范 JSON）, IComponentCodec<T>, IResourceCodec<T>
    Niantu.CodeGen/              Roslyn source generator：[Component] struct → 编解码器/schema/字段访问器
    Niantu.Std2D/                通用 2D 标准库：Position/Size/Sprite/Velocity/Camera/Animator/Text/TextureRef/
                                 Rotation/Flip/TweenX/Y/W/H/Alpha/Color/Rotation、
                                 Collision（AABB/圆/瓦片 + 最小推出）、SpatialHash、TilemapData（资源 + codec）、
                                 FrameExtractor（相机 + 瓦片直通 + 旋转/翻转 + 不可见原因）、
                                 MovementSystem/AnimationSystem/ParticleSystem/TweenSystem（Tweens/TweenEase/TweenMode 补间面）
    Niantu.Headless/             NullPlatform, SystemFileSystem, RecordingRenderer, SoftwareRenderer + PNG,
                                 InputScript, InputRecorder, HeadlessSession, RunOptions/RunResult, ReplayFile,
                                 JsonOutput + NiantuJsonContext（STJ source-gen）
    Niantu.Input/                设备中立输入策略层: ActionMap（键/按钮/轴/触摸区域 → 动作）, ActionInputSource（多来源合成 + 指针）
    Niantu.Platform.SDL3/        Sdl3Platform（窗口/事件泵: 键盘/手柄/鼠标/触摸）, Sdl3Renderer（DrawList → SDL 渲染, 读回）,
                                 TickClock；唯一引用 ppy.SDL3-CS 与 unsafe 的地方
    Niantu.Genres/                 层 2 游戏类型通用件（见 layering.md）：Niantu.Genres.<Genre> 按类型分
                                 子命名空间，只放"某类型的业内通用做法"（参数化机制）；现有
                                 Platformer（OneWaySolid/AutoMover/MoverSystem +
                                 PlatformerCollision.OneWayLand 平台运动学惯例件）
    Niantu.Play/                   窗口宿主 niantu-play：固定 tick 循环 + 实时输入录制 + 回放文件输出
    Niantu.Debug/                  常驻调试服务 niantu-debug：JSON-RPC 2.0（debug/*）+ MCP 工具层 + 崩溃包
    Niantu.Eval/                  评测任务：TaskSpec（任务 JSON）+ TaskGrader（answer/behavior 判分）
    Niantu.Cli/                   可执行文件 `niantu`：run（含 --scenario）/ replay / describe / eval
  tests/
    Niantu.Tests/                控制台测试程序（82 个自测；SDL 用例无显示环境时跳过）
  examples/
    games/                       层 3 示例游戏（游戏特化代码唯一允许的在库形态，见 layering.md）：
                                 Niantu.Demo（slimes，Components/Systems/DemoGame）+
                                 Niantu.Games（Breakout 动作 + Sokoban 解谜 + DemoGameDescriptor）；
                                 三个 *.App 薄壳搭车内置，IsPackable=false
    external/                    仓库外游戏整线示例（ExternalGame：独立 main + 显式注册）
    inputs.json / scenario.json / keymap.json / content-*.json / ui.scenario.json / cjk.scenario.json
  tasks/                         自带评测任务集 + answers.sample.json + scenarios/ + fixtures/
```

依赖方向：`Niantu.Abstractions` 无依赖；`Niantu.Core` 无项目依赖（当前也不使用 Abstractions 类型）；
适配器/游戏/CLI 单向依赖它们。三层边界（`1 ← 2 ← 3`、层 3 只在 examples、不进包面）见
[layering.md](layering.md)，由测试 `LayerBoundaries` 守门。`Niantu.Core` 里没有 `unsafe`、P/Invoke 或 SDL 引用。
`Niantu.Platform.SDL3` 引用 `Niantu.Abstractions` + `Niantu.Headless`（复用 `SystemFileSystem` 与回放类型），
是唯一 `unsafe`、唯一引用 `ppy.SDL3-CS` 的工程；SDL 类型不出该工程边界。
（组件与资源的 JSON 编解码由生成器与手写 codec 完成，运行时无反射序列化，见 §7 限制。）

### 5.1 示例游戏 `niantu.demo.slimes`

- 视口逻辑像素 320×180；坐标原点左上，Y 向下。
- `player`：8×8，HP 10，速度 2 像素/tick，20 tick 无敌帧；动作 `move.left/right/up/down`。
- 两只 `slime`：`slime.alpha` (260,60)、`slime.beta` (260,120)，沿差值较大的轴每 tick 追 1 像素。
- 每 30 tick（tick 1、31、61…）在 RNG 选定的位置生成 `gem#<id>`（5×5，最多同时 5 颗）；
  碰到后 `score += 1` 并销毁，事件 `gem.contact → gem.collected`。
- 系统固定顺序：`input.move` → `gem.spawn` → `slime.chase` → `gem.pickup` → `damage`。
- 无输入、seed 42 时约 tick 416 死亡（测试与 CLI 都以此验证 watch 和 `why-died`）。
- 初始实体：`player`、`slime.alpha`、`slime.beta`、`ghost`（不可见 demo）、`offscreen.sign`（视口外 demo）。

### 5.2 CLI 约定

```
niantu describe [--json]
niantu run [--ticks N] [--seed N] [--input FILE] [--record FILE] [--snapshot-out FILE]
          [--from-snapshot FILE] [--scenario FILE] [--stop-when EXPR] [--stop-on-event TYPE[@SOURCE]]
          [--get PATH]... [--why-died]
          [--why-not-visible NAME|all]... [--shot FILE.png] [--what-at X,Y]... [--trace] [--json]
niantu replay <replay.json> [--json] [--shot FILE.png] [--get PATH]... [--why-not-visible NAME|all]... [--trace]
```

- `--ticks N` 是**绝对目标 tick**（默认 120）；配合 `--from-snapshot` 表示继续跑到 N。
- `run --json` 输出单行 JSON，包含：`ok`、`game`、`seed`、`ticksRequested`、`startTick`、`finalTick`、
  `ticksExecuted`、`stopReason`（`completed` / `watch`）、`stopDetail`、`finalHash`、`playerHp`、`score`、
  `entityCount`、`eventCount`，以及按需的 `values`、`visibility`（数组，`--why-not-visible` 可重复、`all` 为全量）、
  `whatAt`（数组，`--what-at` 可重复）、`whyDied`、`events`、文件路径，以及渲染帧时的 `frameHash`（16-hex 帧哈希）与 `renderStats`（submitMs/commands/texturedQuads/textRuns/glyphRects/drawCalls）；`--shot-scale N` 按整数倍最近邻放大 PNG 输出（1..16）。
- `replay` 重新运行并比较哈希：匹配输出 `{ok:true,replayed:true,hashMatches:true,...}`；不匹配输出
  `hashMatches:false`、`expectedHash`、`actualHash`、`error.code = "replay_mismatch"`，退出码 3。
- 退出码：`0` 成功；`1` 运行/数据错误；`2` 用法错误；`3` 回放/事件校验不匹配。带 `--json` 时错误也输出单行
  `{ok:false,error:{code,message}}` 到 stdout，否则写到 stderr。
- 错误码示例：`usage`、`io_error`、`invalid_input`、`invalid_snapshot`、`invalid_replay`、`invalid_events`、
  `unsupported_game`、`query_failed`、`replay_mismatch`、`events_mismatch`、`invalid_json`、`invalid_data`、`runtime_error`。
- 中段录制/回放：`--record` 可与 `--from-snapshot`/`--scenario` 同用（起始快照随回放文件携带）；
  `--checkpoints N` 把中途检查点快照写入回放文件，`niantu replay` 逐点校验哈希并报告首个漂移 tick。
- 已知限制：`--seed` 对 `--from-snapshot` 无效；事件日志不进快照；字段/组件名大小写敏感。

### 5.3 窗口宿主约定（`niantu-play`）

```
niantu-play [--game ID] [--seed N] [--ticks N] [--record FILE] [--snapshot-out FILE] [--scale N]
            [--map FILE] [--no-vsync] [--turbo] [--hidden] [--headless] [--title TEXT] [--json]
```

- 与 CLI 共享同一份确定性：同一 seed + 同一动作序列 → 同一最终哈希（有自测覆盖）。
- 键盘/手柄/鼠标/触摸事件经 `Niantu.Input` 的 `ActionMap` 翻译为**离散动作转换**；轴按阈值按下、低于释放阈值松开（迟滞，`threshold`/`release`），
  手柄按钮/轴名用 SDL 权威拼写（`a`/`b`/`x`/`y`/`dpleft`/`leftx` 等）；触摸/指针经**区域映射**（`touches`：rect→动作，多指独立按住=多动作同按）
  与**指针通道**（`PointerState` 量化整数逻辑像素，进 InputState/快照/录制）；**滑动手势**（`swipes`：纯几何判定 → 一 tick 动作脉冲）
  与**量化模拟轴**（`analogs`：死区/反转 → 0..255 通道，`InputState.Analog`）。每个动作/指针/模拟变化按**生效 tick（当前 tick + 1）**记入回放文件，
  `--record` 写出的 `ReplayFile` 与 `run --record` 格式一致，可直接 `niantu replay` 校验哈希。
  同一动作的多键绑定、按住不重复记录，语义与 `InputScript` 按住模型一致。
- 固定 tick 循环：`TickClock`（默认 60 tick/s，累加器，长卡顿丢弃积压防螺旋）；`--turbo` 每帧 1 tick，
  供自动化使用；`--headless` 用 SDL dummy 视频驱动且不建渲染器，CI 可跑。
- `--map FILE` 载入输入映射（`bindings` 键名是 SDL scancode 名如 `Left`/`A`；`buttons` 是手柄按钮名如 `a`/`dpleft`；`axes` 是手柄轴如 `leftx` 带 `threshold`/`release` 迟滞，见 `examples/keymap.json`）。
- 退出码与 JSON 约定同 CLI：`0` 成功 / `1` 运行错误 / `2` 用法错误；`--json` 输出单行摘要
  （含 `finalHash`、`finalTick`、`stopReason`、`renderer` 等）。

### 5.5 评测任务集（`niantu eval`）

- **场景**：`Scenario` 文件 = `{ game, systems, snapshot }`，snapshot 是规范 `WorldSnapshot`
  （与快照/崩溃包同一格式，经生成/导入机制复用）。`run --scenario FILE` 从场景启动；
  场景与内建 demo 等价时哈希逐位一致（有自测锁定）。
- **任务 JSON**：`{ id, kind: "answer"|"behavior"|"session", prompt, seed, inputs, scenario, untilTick,
  stopWhen, checks: [...] }`。文件引用（inputs/scenario/回放 fixture）按任务文件所在目录解析；
  任务目录扫描只取顶层 `*.json`（`scenarios/`、`fixtures/` 是被引用的资料，不是任务）。
- **check 体系**（18 种）：运行态 9 种——`watch-stop`（停点 tick）、`query`（路径值）、
  `event-chain`（why-died 类型序列）、`events`（计数）、`visibility`（`drawn` 或原因码）、
  `pixel`（实体名）、`final-hash`、`state`（`path op value` 断言）、`replay`（`hashMatches`）；
  性能预算 5 种——`duration`（墙钟 ms）、`throughput`（tick/s）、`frame-budget`（每帧合同预算 =
  均 tick + 帧提交合计，60fps 合同线 16.6ms，附 tickMs/submitMs 分项）、`event-budget`（事件数预算，
  确定性）、`frame-stats`（渲染诊断字段 `op value`，drawCalls 等计数确定性、submitMs 墙钟）；
  会话轨迹 4 种——`used-methods`（用过哪些工具）、`call-order`（调用顺序子序列）、
  `call-budget`（调用次数预算=效率）、`last-result`（最后一次指定调用的结果字段值）。
  每种产出 actual 值与 `expect` 比较（数值容差 1e-6；数组逐元比较）。
- **判分语义**：`kind: "answer"` 把 **agent 提交的答案**当 actual（同时给出 grader 计算的 `groundTruth`
  供诊断）；`kind: "behavior"` 在**当前构建**上运行并断言——"修完 bug 重跑 `niantu eval` 变绿"就是
  完整工作流，确定性断言（`final-hash` / `replay`）随行把关；`kind: "session"` 判分**提交的调试会话轨迹**
  （JSON 数组 `[{ "method": ..., "result": ... }]`，方法名容忍 JSON-RPC 与 MCP 工具名两种写法）——
  评"怎么调的"而不只是"答了什么"：工具覆盖、顺序、调用预算、结论值。答案文件：`{ "answers": { "<id>": value } }`。
- **退出码**：全过 `0`，否则 `1`；`--json` 输出每任务 `expected` / `actual` / `status`
  （`passed` / `failed` / `unanswered` / `error`）。
- 自带 `tasks/`：12 个 answer 任务（死亡 tick、死亡因果链、ghost/offscreen 不可见原因、像素归属、
  带输入血量、Breakout/Sokoban 玩法值等）+ 21 个 behavior 任务（哈希回归锁定、回放复现验证、性能预算 `perf-tick-budget`、
  3 个故意留 bug 的修复题 `behavior-fix-ghost`（场景故意带 ZeroSize bug）/`behavior-fix-breakout-velocity`/`behavior-fix-sokoban-box`，修复前 FAIL 即为题面）
  + 3 个 session 任务（`session-debug-ghost` 等：调试轨迹的工具覆盖/顺序/调用预算/结论值）。
- **实测记录（2026-12-22）**：黑盒评测 agent 仅凭 `niantu` CLI + `niantu-debug` 协议完成闭环——
  6 道 answer 题全对、修复 `behavior-fix-ghost` 后 `niantu eval` 9/9 全绿。暴露并已修复的问题：
  ① `--why-died --json` / `--trace --json` 序列化崩溃（M3 去反射后的真回归，事件现走字典化输出）；
  ② `--why-not-visible` 不可重复且静默覆盖（现可重复，并支持 `all` 全量；`--what-at` 同样可重复，
  `visibility`/`whatAt` 输出统一为数组）；③ 任务文件中文在 PowerShell 5.1 下乱码（任务 JSON 现存为
  UTF-8 BOM）；④ eval 的 `groundTruth` 对未答题泄题（现仅对已提交答案的任务给出）；
  ⑤ `debug/query` 缺批量入口（现支持 `paths` 数组）。
  题库纪律：**答案与题解必须置于 agent 视野外**（本仓库的 `answers.sample.json` 与文档含示例答案，
  真实评测需隔离）。

### 5.4 调试服务与 MCP（`niantu-debug`）

- **传输**：stdio 或 TCP（`niantu-debug --tcp PORT`，127.0.0.1）换行分隔 JSON-RPC 2.0——一个请求一行、
  一个响应一行，通知无响应。多会话：一个协议实例承载一个会话注册表，TCP 多个客户端共享
  （多工具可附着同一会话）；每次调用可带可选 `sessionId`（缺省=当前会话）。
- **原生方法 `debug/*`**：`start`、`state`、`describe`、`step`、`continue`、`query`（`path` 单查或
  `paths` 批量）、`watch`、`unwatch`、`watches`、`events`、`explain`、`why-died`、`why-not-visible`、
  `what-at`、`frame-stats`、`snapshot`、`restore`、`replay`、`crash-bundle`、`sessions`、`close`。
  `start`/`restore` 会创建/切换会话（`start {"sessionId":"s2"}` 开新会话）；`close` 后再访问返回
  `unknown_session`。参数与 CLI 同名同义（如 `untilTick` 是绝对目标 tick）。
- **MCP 层**：`initialize` / `tools/list` / `tools/call` / `ping`；21 个工具一一映射 `debug/*` 方法。
  工具错误按 MCP 约定返回 `isError: true` + 文本载荷（内含稳定错误码），不是协议错误；
  协议错误走 JSON-RPC 标准码（-32700/-32600/-32601/-32602）+ `-32000` 应用错误
  （`error.data.code`：`no_session`、`query_failed`、`invalid_expression`、`invalid_params`、
  `unknown_event`、`no_death`、`invalid_snapshot`、`invalid_replay`、`io_error`、`runtime_error` 等）。
- **opencode 集成**：项目根 `opencode.json` 把 `niantu-debug` 挂为 MCP 本地服务器（`mcp.servers` +
  `protocol: legacy` 跳过新协议探测），opencode 会话自动拉起 stdio 进程，19 个工具随每个会话可用；
  已知工作流注意点：MCP 进程运行期间锁住 `src/Niantu.Debug/bin`，重新构建前先 `/mcps` 断开或结束进程。
- **watch/断点**：tick 边界求值的固定小表达式（`path op number`，可用 `&&` 连接合取项）；
  `continue` 跑到首个为真的 watch（`stopWhen` 参数或已注册 watch）、事件断点
  （`stopOnEvent` 类型 + 可选 `stopOnEventSource` 过滤源实体）、或 `untilTick`，
  返回 `stopReason`（`watch`/`event`/`tick-limit`）/ `stopDetail`。CLI 同义：`--stop-when`、`--stop-on-event TYPE[@SOURCE]`。
- **快照即断点状态**：`snapshot` 导出规范快照 JSON + 哈希；`restore` 从快照续跑（可带后续输入）。
- **崩溃包**：单 JSON 对象（`version` / `environment` / `state` / `watches` / `snapshot` / `inputs` /
  `events` / `whyDied`），`crash-bundle` 可内联返回或落盘；agent 可单文件带走全部复现材料。
- 复用而非复制：会话逻辑直接调用 `HeadlessSession` / `DemoGame` / `SoftwareRenderer` / `SnapshotSerializer`，
  与 CLI 共享同一套语义与哈希（有自测锁定）。

## 6. 快速开始

> 新手入门导览（**做 / 修 / 查一个游戏**，一条命令一小节）见根目录 [README](../README.md)
> 「快速开始：做 / 修 / 查一个游戏」；本节是设计文档内的命令速览。

在 `F:\projects\Niantu` 下（PowerShell）：

```powershell
dotnet build Niantu.slnx
dotnet run --project tests\Niantu.Tests\Niantu.Tests.csproj --no-build

# 能力/字段/系统（schema 发现）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- describe --json

# 运行 200 tick，读取最终血量与位置
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --ticks 200 --seed 42 `
  --input examples\inputs.json --get player.Health.Hp --get player.Position.X --json

# watch 停在死亡 tick，并解释因果链
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --ticks 1200 --seed 42 `
  --stop-when "player.Health.Hp<=0" --why-died --json

# 软件参考渲染 + 像素命中 + 不可见原因
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --ticks 120 --seed 42 `
  --shot out\frame.png --what-at 44,94 --why-not-visible ghost --json

# 录制、回放验证
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --ticks 120 --seed 42 `
  --input examples\inputs.json --record out\run.replay.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- replay out\run.replay.json --json

# 快照恢复继续运行（结果哈希应与不中断跑到同一 tick 一致）
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --ticks 120 --seed 42 `
  --input examples\inputs.json --snapshot-out out\snap.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- run --from-snapshot out\snap.json `
  --ticks 200 --input examples\inputs.json --json

# 窗口宿主（SDL3）：窗口里玩，退出时写出可校验的回放文件；--headless 供 CI 冒烟
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- --record out\play.replay.json
dotnet run --project src\Niantu.Play.App\Niantu.Play.App.csproj --no-build -- `
  --headless --turbo --ticks 120 --seed 42 --record out\play.replay.json --json
dotnet run --project src\Niantu.Cli.App\Niantu.Cli.App.csproj --no-build -- replay out\play.replay.json --json
```

64 个自测覆盖：相同 seed+输入哈希一致；快照规范 JSON 往返与恢复续跑一致（含跨快照 tick 的按住输入）；
回放哈希与错误 seed 不匹配检测；watch 停在死亡 tick 且 `why-died` 三级因果链正确；watch/查询解析与错误提示；
draw list 各类原因、软件渲染器 ID buffer 命中与 PNG 头/尺寸；输入按住语义与校验；RNG 确定性；系统固定顺序与重名拒绝；
动作映射默认/重绑定/JSON 往返与错误；手柄按钮/轴映射语义（多来源合成同一动作、轴阈值迟滞、方向翻转、未知键忽略、v1 映射文件兼容）；`TickClock` 固定步长累加器；实时输入按生效 tick 录制后回放同哈希；
SDL 键事件→动作翻译（含多键绑定、Esc 退出）与 SDL/软件渲染器帧级对齐（不透明帧逐像素相等、半透明容差 ≤2；
无 SDL 显示环境时该用例自动跳过）；规范快照信封字节与 3 组 demo 哈希常量（格式冻结，变更须显式更新常量）；
生成编解码器的规范 JSON、字段访问与自定义资源 codec 往返；调试会话的 step/continue/watch/query/why-died
语义（含与 golden 哈希一致）；JSON-RPC 分发/通知/稳定错误码；MCP initialize/tools/list/tools/call 映射；
崩溃包内容（快照 + 输入 + 事件链 + 版本）与落盘；碰撞原语（AABB/圆/瓦片）的最小推出向量与平局轴序；
`SpatialHash` 查询与插入序无关；瓦片查询与资源 codec 往返；相机偏移与 offscreen 原因翻转；
`MovementSystem`/`AnimationSystem` 的确定性推进与 `animation.finished` 事件；
场景文件与内建 demo 哈希等价；评测套件的判分语义（样例答案 8 过 1 败、缺答案 unanswered、错答案 failed、
修复 bug 后对应任务变绿）；CLI `--json` 输出形状与错误信封（why-died 链、trace 事件、可重复
visibility/what-at、usage/query_failed/replay_mismatch 稳定错误码、回放退出码 3）；
文本提取原因码与 glyph 像素归属（ID buffer）、文本帧渲染与 SDL/软件逐像素一致（含 scale=2）、
音频命令逐 tick 排队/取走语义与"cue 不触碰状态"（死亡运行 9 hit + 1 die 且哈希不变）、
SDL3 音频后端的缺失资产失败模式；资源路径查询（标量资源直查、资源 watch 项、未知资源错误清单）；PNG 解码（自带写读往返、Sub/Up/Paeth 滤波、RGB/调色板、错误变体）、图像格式覆盖（灰度/16位/交错 PNG，BMP/GIF/TGA 像素锚定、JPEG 近似容差、`tests/fixtures/image-samples` 冻结样例）、
精灵表源矩形提取与 `NoTexture`/`MissingTexture` 原因码、最近邻采样块映射、纹理帧 SDL/软件逐像素一致
（含缺失纹理回退纯色）。

## 7. 当前实现与目标架构的差距（诚实清单）

| 项目 | 现状 | 影响 / 后续 |
| --- | --- | --- |
| Schema 来源 | `Niantu.CodeGen`（Roslyn source generator）为 `[Component]` struct 生成 schema、规范 JSON 编解码与字段访问器；Core 自带 `Name` 手写编解码 | 零反射已完成；字段类型暂限 bool/string/数值原语（不支持时报 NIANTU001–003）；"文档"（字段注释进 describe）已落地（CodeGen 读字段 XML 注释进 codec `Fields[].Doc`） |
| 快照序列化 | 规范 JSON 信封手写编解码 + 组件/资源走 codec；字节与反射时代**逐字节一致**（冻结测试锁定） | 规范字节与 FNV-1a 哈希算法一起版本化；未来可加 MemoryPack 二进制快照作为第二格式 |
| 平台能力 | `Niantu.Platform.SDL3`（窗口、键盘/手柄/鼠标/触摸 → 动作与指针、事件泵、WAV/OGG/MP3 音频）+ `Niantu.Input` 设备中立输入策略层 + `Niantu.Play` 窗口宿主；`Niantu.Headless` 仍是无窗口路径 | 听感/手感/字形均已经真机验证通过（2026-12-22，自检模式 `niantu-play --audio-check` / `--gamepad-check`；该验证还抓到并修复了字形镜像 bug）；SDL 类型只出现在适配器内，Core 零平台依赖不变 |
| 调试形态 | 常驻 `niantu-debug`：stdio 或 TCP（`--tcp PORT`，多客户端共享会话注册表）JSON-RPC 2.0（`debug/*`，含 `sessions`/`close` 多会话路由）+ MCP 工具层（21 工具）+ 崩溃包；断点：watch（`&&` 合取）+ 事件断点（`stopOnEvent`）+ `untilTick`；一次性 CLI 仍在 | 尚无调试 UI、条件命中断点（忽略次数等）；编辑器将来也只是这套协议的客户端 |
| 事件日志 | **已销账（2026-12-22）**：内存列表，环形上限 10 万（`DroppedCount` 如实汇报丢弃数），不进快照；`run --events-out` 落盘（规范 JSON + FNV-1a 日志哈希 + byType/bySource 聚合）、`run --events-in` 回灌校验（首个分歧 tick 即报，exit 3 `events_mismatch`）、`niantu events` 离线聚合/过滤（`--type`/`--source`/`--tick-from`/`--tick-to`/`--limit`） | 崩溃包落盘、事件分页尚未做 |
| 标准库 | `Niantu.Std2D`：通用组件（Position/Size/Sprite/Velocity/Camera/Animator/Text/TextureRef/Rotation/Flip/TweenX/Y/W/H/Alpha/Color/Rotation）、确定性碰撞（AABB/圆/瓦片 + 最小推出、平局固定轴序）、`SpatialHash`（查询结果排序去重，与插入序无关）、瓦片资源（含快照 codec）、相机帧提取 + 瓦片直通（每个可见 tile 一条命令，`TilesetAtlas`/`TileOrientations`，Tiled 翻转→D4 朝向）、旋转/翻转变换（SAT 像素覆盖 + 先镜像后旋转，θ=0 走原快路径）、文本命令（内置点阵字体，全渲染器共享字形展开、帧级逐像素一致）、纹理与精灵表（零依赖 PNG 解码 + 最近邻采样双渲染器逐像素一致）、音频命令（`TickContext.PlayCue` → 会话 drain → `IAudio`，瞬态不进哈希）、`MovementSystem`/`AnimationSystem`/`ParticleSystem`（生命周期 + 速度推进）/`TweenSystem`（每通道补间：10 种多项式缓动 + Once/Loop/Yoyo + `Tweens` 门面，值语义与快照契约见 §4.7）、动画帧/完成/tween.finished 事件；字段注释进 `describe`；Demo 已迁移到标准库组件（哈希零漂移） | PNG 解码已升级 `Niantu.Assets`/StbImageSharp（全位面/灰度/16位/交错 + JPEG/BMP/TGA/GIF/PSD/HDR/PNM）；音频听感与 SDL3 后端已真机验证通过（2026-12-22 自检）；Tiled 导入是薄层（多 tileset/hex 旋转标志/无限地图明确报错） |
| 内容与评测 | 可配置场景（`Scenario` = 规范快照 + 系统列表，`run --scenario`）+ `niantu eval` 任务判分（answer/behavior/session 三类、18 种 check：运行态 + 性能预算 + 会话轨迹）+ 自带 36 任务（12 answer / 21 behavior / 3 session，含 Breakout/Sokoban 游戏任务与 3 个修复题）与修复闭环验证 | 场景不带随机生成器（RNG 状态随快照给定）；墙钟类 check（duration/throughput）是宽松容错，机器间会有波动；`frame-budget`（每帧合同预算 16.6ms）随 M13 阻塞化，触线即 CI 红灯 |
| 渲染 | `Sdl3Renderer` 消费同一 `DrawList`，**委托共享的 `SoftwareRenderer` 光栅化整帧**（320×180 CPU 光栅化 + 上传离屏纹理，SDL 只做 letterbox 放大呈现；本机 `direct3d11` 后端）——轴对齐与旋转/翻转四边形**逐像素一致由构造保证**（读回断言验证上传/呈现链路；不透明/文本/纹理帧逐像素相等，共享字形展开与最近邻采样规则；旋转用 SAT 覆盖 + 逆变换采样，θ=0 严格走原快路径）；**遮挡剔除**（后令不透明全覆盖则弃前者，像素逐位不变，`NotDrawn` 记 `Occluded` 原因码；旋转体双向跳过）；逻辑视口可整数缩放（`SDL_LOGICAL_PRESENTATION_INTEGER_SCALE`）；**golden 帧库**（`golden/`：6 帧冻结 PNG + `manifest.json` 帧哈希，`NIANTU_UPDATE_GOLDEN=1` 再生）；**渲染诊断**（`RenderStats`：submitMs/**gpuMs**（readback 排空代理，SDL 无 timer query）/commands/texturedQuads/textRuns/glyphRects/drawCalls，进 `--json`/`frame-stats`）+ 帧哈希 `frameHash` | `--shot-scale` 整数放大已支持（1..16） |
| NativeAOT | **已完成（2026-12-22）**：`niantu-play`/`niantu`/`niantu-debug` 三入口 AOT 发布成功（VS Build Tools 2026 C++ 工作负载 + Windows SDK 10.0.26100，全链路 0 条 IL/裁剪警告、无任何压制）；验证矩阵全绿：AOT 二进制运行哈希 = JIT 冻结值（`56807fc7fc3d1707`/`3540e32c5b1fd5ae`）、AOT 快照与 describe 输出对 JIT 逐字节一致、AOT↔JIT 回放互认、AOT 调试服务停点哈希一致 | 发布命令 `dotnet publish <proj> -c Release -r win-x64 -p:PublishAot=true`；NU1903 残留已消除（2026-12-22）：SDK 10.0.201 → 10.0.405（`Microsoft.DotNet.ILCompiler` 10.0.5 → 10.0.16，修复 GHSA-p3jp-9v83-76w9），去掉 `-p:WarningsNotAsErrors=NU1903` 后三入口发布全绿零警告（显式钉版本方案仍不可行，已验证）；SDK 升级后复验：AOT 运行/回放哈希 = JIT 冻结值、AOT 快照与 describe 对 JIT 逐字节一致、AOT↔JIT 回放互认、测试 50/50 全绿（调试服务停点哈希一项沿用原验证数据，未随 SDK 重测） |
| 回放起点 | **已销账（2026-12-22）**：中段录制/回放（`run --from-snapshot X --record` 携带 `StartSnapshot`，快照起点复现同哈希）、中途检查点（`--checkpoints N` 写入 ReplayFile，`niantu replay` 逐点校验哈希、首个漂移 tick 即报）、动作/指针/模拟三类输入流全量入文件 | 无 |
| 数学 | `SimMath` 很薄（Clamp/Abs/Sign），坐标为 float | **实证（2026-12-22）：冻结哈希在 Windows x64 / Linux x64 / macOS arm64 逐位一致**（测试断言通过；macOS 数据取自首跑，仅作历史记录——2026-12-24 判决：macOS 不支持、无支持计划，CI 矩阵固定 Windows/Linux 双平台）——当前数学面跨平台天然确定；**保承诺已落地（2026-12-22）**：§3.1 第 7 条数学面合同（禁 transcendentals）+ 源码扫描执法测试 + 跨平台哈希语料锁定（demo 777t/breakout 1000t）|
| 交付形态 | 游戏编译期注册进 `GameCatalog`、与宿主同仓构建（`niantu new-game` 脚手架三文件 + 注册行）；`--game` 分发覆盖 run/replay/describe/eval/debug 与 `niantu-play` 开窗（M10） | **B 派目标形态（独立项目引库）未产品化**（决策见 §2 末条）：无 NuGet 包/项目模板，外部 `IGame` 无注册机制（编译期注册契约的连带结果），CLI/宿主只认编译期 `GameCatalog`；迁移三件事见 §8.2 |
| wasm/浏览器 | 明确未做 | 未来独立浏览器后端或 SDL3 wasm 可行后再加，不进 v0 |

## 8. 路线图（下一步）

> v0 走到 M4（v0.1.0 已存档）；**M5–M8 与 v1 的优先级、工作量、验收标准见 [docs/v1-plan.md](v1-plan.md)**。

> v1 已收口（v1.1.0）；**M9–M12 归 v2（可证/好用/看见/铺开），蓝图见 [docs/v2-plan.md](v2-plan.md)。**

> v2 已收口（v2.2.0）。**缺口发现口径（2026-12-25 修订）：对目标游戏类型做系统级拆解
> （需求拆解表 [docs/requirements-breakdown.md](requirements-breakdown.md)）得出差距再排期，
> 不做小样撞缺口；小样只做验收/实证。**

> 差距表已收口（2026-12-25）。**M13–M17 归 v3（验收线 2/6 → 6/6 + perf 预算收紧阻塞化
> + 层 2 上提评估），蓝图见 [docs/v3-plan.md](v3-plan.md)。** M13 已落地（2026-12-25，v2.3.0：
> perf 合同线 `frame-budget` CI 红灯）；M14 已落地（2026-12-26，v2.4.0：⑥ 刷宝 ARPG 小样，
> 验收线 3/6 + #5 小地图投影落地结论）；M15 已落地（2026-12-26，v2.5.0：④ 剧情向队伍 RPG
> 小样，验收线 4/6 + #3/#4 上提终局=留档差异，见 [layering.md](layering.md)）；M16 已落地
> （2026-12-26，v2.6.0：① 生活模拟小样，验收线 5/6 + #1 第三用户终局=不上提便利件，
> 见 [layering.md](layering.md)）；M17 已落地（2026-12-26，**v3.0.0**：② 横版清版小样，
> 验收线 **6/6** + 差距表终态封存 + 稳定面冻结声明，见 [v3-plan.md](v3-plan.md)）。

- **M2 · 原生平台适配器与渲染**（尖刺部分已落地 2026-12-21）：
  已完成：`Niantu.Platform.SDL3` 只在这里引用 `ppy.SDL3-CS`（备选 `edwardgushchin/SDL3-CS`；两者都包在自己的端口后，
  不把 SDL 类型泄漏到 Core/游戏代码）；窗口 + 键盘 → `ActionMap` 动作映射 + `TickClock` 固定 tick 循环 +
  实时输入按生效 tick 录制（`InputRecorder`），窗口宿主 `niantu-play` 的会话可写出 `niantu replay`
  校验同哈希的回放文件；`Sdl3Renderer` 消费同一 `DrawList`，与 `SoftwareRenderer` 做帧级断言
  （不透明帧逐像素相等、半透明容差 ≤2，读回 RGBA8888 比对）；NativeAOT + SDL3 尖刺已核实（见 §7）。
  待做：（无——听感/手感已于 2026-12-22 真机验证通过）。
  已完成（2026-12-22）：**输入层硬化·切片 A**——`Niantu.Input` 设备中立输入策略层（ActionMap/多来源合成
  迁出 SDL3 适配器，键/按钮/轴/**触摸区域** 四类词表）、**指针通道**（`PointerState` 量化逻辑像素进
  InputState/快照信封/录制格式；快照仅在非默认时写 `Pointer` 字段，存量哈希零漂移）、鼠标/触摸事件管线
  + `PushPointer` 测试钩子。
  已完成（2026-12-22 后半）：**切片 B**——滑动手势（纯几何判定：位移主轴 + 最小距离，产出一 tick 动作脉冲
  down@T/up@T+1，无时钟依赖）、量化模拟轴（死区/重缩放/反转 → 0..255 通道，`InputState.Analog` 进快照
  条件字段与录制，恢复续跑同哈希）、多点触控（多指独立驱动区域=虚拟手柄，主指针语义保持，录制格式零改动）。
  真机验证（2026-12-22，`niantu-play --input-check` 全通道可视化）：触摸区域/滑动脉冲/指针通道/多来源合成
  全部通过（四方向脉冲、跨带转换、无自抖、准星跟手）；模拟轴单元测试覆盖、真机手柄补验待接设备；
  多点触控需触摸屏。切片 C 已完成（2026-12-22）：逐触点位置（`InputState.Touches`，含压感 0..255）暴露给模拟
  （`ctx.Input.Touches`）、手写笔压感（SDL pen 轴事件进同一触点通道）；触点进快照（非空才写、历史字节零改动）
  与输入流（`touchEvents`），快照续跑同哈希。
- **M3 · 调试服务、生成器与 AOT 就绪**（已落地 2026-12-21）：
  已完成：Roslyn source generator `Niantu.CodeGen`（component schema、快照 codec、字段访问器），
  运行时零反射（快照信封/资源/DTO/运行时输出分别用手写编解码与 STJ source-gen context），
  快照字节与哈希与反射时代逐字节一致，AOT 发布警告清零；
  常驻 `Niantu.Debug` 会话（JSON-RPC：`step`、`continue`、`watch`、`query`、`what-at`、
  `why-not-visible`、`explain`、`snapshot`、`restore`、`replay`、`crash-bundle` 等）+ MCP 工具层
  + 崩溃包（快照 + 最近输入 + 事件链 + 版本信息）。
  已完成（2026-12-22）：资源路径查询——单段路径即标量资源（`--get score`、`debug/query`、
  `state` watch 项 `score >= 1` 均可直查/直断），未知资源报错列出已知清单，复杂资源明示走快照。
- **M4 · 标准库、内容与 Agent 评测**（标准库第一片已落地 2026-12-21）：
  已完成：`Niantu.Std2D` 通用 2D 组件（Position/Size/Sprite/Velocity/Camera/Animator）与确定性碰撞
  （AABB/圆/瓦片 + 最小推出向量、平局固定轴序）、`SpatialHash` 空间哈希宽相（查询与插入序无关）、
  瓦片地图（资源 + 快照 codec + AABB-瓦片推出）、相机帧提取、`MovementSystem`/`AnimationSystem`。
  待做：资源路径查询进 `debug/query`（小缺口，见 M3 待做）。
  已完成（2026-12-22 后半）：评测任务新形态——`session` 任务类（判分调试会话轨迹：`used-methods`/
  `call-order`/`call-budget`/`last-result`，方法名容忍 JSON-RPC 与 MCP 工具名）与性能预算 check
  （`duration`/`throughput`/`event-budget`/`frame-stats`；确定性预算为主、墙钟宽松容错）；
  新增 `debug/frame-stats`（渲染诊断 + 帧哈希）；自带任务 9 → 11（`session-debug-ghost`、`perf-tick-budget`）。
  已完成（2026-12-21 后半）：可配置场景（`Scenario` = 规范快照 + 系统列表，`run --scenario`）、
  评测任务集（`niantu eval`：answer/behavior/session 三类、17 种 check、自带 36 任务含 3 个故意留 bug 的修复任务，
  "修完 bug 重跑 eval 变绿"闭环已验证）。
  已完成（2026-12-22）：CLI `--json` 回归测试；文本命令（内置 8×8 点阵字体 `BitmapFont`，`Text` 组件 +
  `TextCommand`，全渲染器共享字形展开、帧级逐像素一致）；音频命令（`TickContext.PlayCue` →
  `HeadlessSession.DrainCues` → `IAudio`，demo 接线 hit/die/gem.collected，SDL3 WAV 后端 `audio/<cue>.wav`）；
  纹理与精灵表（零依赖 PNG 解码器、`TextureStore` 主机侧资产、`TextureRef` 组件 + 源矩形、
  最近邻采样双渲染器逐像素一致、缺失资产原因码与纯色回退）；`ParticleSystem`（粒子生命周期）、
  动画帧事件（`animation.frame`）、字段注释进 `describe`（生成器提取 XML 注释）。

### 8.1 SDL3 绑定调研结论（2026-12-21，供实现时备忘）

- `ppy.SDL3-CS`：MIT，活跃维护，NuGet 下载量高；原生 .NET 项目首选候选。其 WebAssembly 支持 issue #277 /
  PR #292 仍未落地，需 .NET 11 + Emscripten 静态库，因此 v0 不依赖。
- `edwardgushchin/SDL3-CS`：Zlib，原生 NuGet 包（含 Shadercross 等库），NativeAOT 发布在 issue #335 中
  报告 net8–10 可用但尚未正式标记 AOT 兼容；作为备选。
- `flibitijibibo/SDL3-CS`：可用但不接收 LLM 生成的上游 PR。
- `bottlenoselabs/SDL3-cs` 已归档；`XdlSharp` 很新（实验性）不用于 v0。
- 结论：绑定选择放在 `Niantu.Platform.SDL3` 一个可替换适配器后面；先做 AOT + 窗口/输入/音频/渲染尖刺，
  再决定固定版本。当前 Core 完全不依赖 SDL。

### 8.2 交付形态迁移（B 派路线，2026-12-23 决策，2026-12-24 全部完成）

> 决策依据见 §2 末条与 §9 第 9 条。目标：在引擎仓库**外**新建项目、引用 Niantu 库开发游戏，
> 享受同一套 CLI / 调试协议 / 评测的"做 / 修 / 查"。实施切片与执行顺序（2 → 3 → 1 → 真搬迁）
> 见 [migration-plan.md](migration-plan.md)。

1. **打包**：`Niantu.Abstractions` / `Niantu.Core` / `Niantu.Std2D` / `Niantu.CodeGen` /
   `Niantu.Assets` / `Niantu.Headless` 拆 NuGet 包（或项目模板），游戏仓库以 `PackageReference`
   或项目引用接入；版本策略与"快照格式 v1"稳定面一起冻结。
   **（✅ 已完成 2026-12-24：`Niantu.*` 全家桶统一 **0.1.0** 本地 feed 可 pack / 还原；
   包面**拆包**（宿主入口库不拖内置游戏，`GameCatalog` 门面下沉 `Niantu.GameApi`、薄壳
   `Niantu.*.App` 接线内置，工具包改 id `Niantu.Tool`）；外部模板默认 `PackageReference` +
   `nuget.config`（`--project-ref` 留引擎开发形态）；「快照格式 v1」冻结于
   [compatibility.md](compatibility.md) + 守门测试。实施记录见
   [migration-plan.md](migration-plan.md) §7）**
2. **外部游戏注册**：为引擎仓库外的 `IGame` 提供注册机制——保持编译期注册、零反射、NativeAOT
   （已定 2026-12-24：**宿主入口显式注册 API**，见 §9 第 13 条；**不用运行时反射扫描**）；
   `niantu` CLI / `niantu-debug` 的 `--game` 与会话绑定支持外部游戏。
   **（✅ 已完成 2026-12-24：`Niantu.GameApi` 合约层 + `GameRegistry` + `CliHost/PlayHost/
   DebugHost.Run` 宿主入口；`examples/external/` 整线验收 + CI 独立回归，实施记录见
   [migration-plan.md](migration-plan.md)）**
3. **仓库外脚手架**：`niantu new-game` 增加"仓库外模板"模式（生成独立项目骨架 + 显式注册，而非写入
   `Niantu.Games`）。宿主侧 `--game` 分发已全链对齐（run/replay/describe/eval/debug 与 `niantu-play`，
   M10），此项只剩模板形态。
   **（✅ 已完成 2026-12-24：`niantu new-game <id> --external [--engine DIR]`——生成 csproj +
   `Program.cs`（显式注册入口范式：`play` 实机窗口 + `debug-server`）+ 三件套 + `.gitignore`，
   即开即用；CI `External game scaffold` 步骤锁住生成项目的 build / run 确定性 /
   play 同哈希冒烟 / describe 优先级，见
   [migration-plan.md](migration-plan.md) §5）**
4. **两个小样真搬迁**：平台跳跃 / 星夜灯塔 VN 从 `src/Niantu.Games` 迁出成仓库外游戏
   （当时 `F:\projects\niantu-games`，2026-12-26 随六款小样迁回 `examples/games`），副本成为唯一真身；行为覆盖迁去各自验收线
   （`verify.ps1` 冻结基线 + 题库 + `selftest`），引擎侧只留引擎语义测试。
   **（✅ 已完成 2026-12-24：内置数组 5→3、题库 46→36（10 题随游戏走）、四个 C# 行为基线
   哈希逐字节迁入 verify 冻结表（零漂移证明）+ 新题 `behavior-vn-stargaze-route` +
   `play` 实机入口（转 `PlayHost.Run`）+ `selftest` 自检 verb，实施记录见
   [migration-plan.md](migration-plan.md) §8）**

**验收**：在引擎仓库外新建项目 → 引用 Niantu 库 → 写组件/系统/`IGame` → 用同一套
`run`/`replay`/`events`/`describe`/`eval` 与 `niantu-debug` 走完"做 / 修 / 查"全流程，
确定性合同（同 build + 同 seed/输入 → 同快照/哈希）与回放契约不变。

> 第 2 件事已按此验收线在 `examples/external/` 整线走通（2026-12-24）；第 3 件事的生成项目同样走通
> （2026-12-24，CI 锁住）；两个小样的仓库外副本再整线走一遍（2026-12-24，`F:\projects\niantu-games`
> verify.ps1 16/16，哈希与内置原版逐字节对拍全同）；打包一件同样走通（2026-12-24：包引用生成项目
> run/replay/debug 冒烟 + 双引用形态同哈希 `b47f721b2f73d334`）；真搬迁后两个小样以**唯一真身**
> 复走整线（2026-12-24，`F:\projects\niantu-games` verify.ps1 40/40：selftest（动作映射 + 贴图/字库资产覆盖）
> + 冻结基线（四个 C# 基线逐字节迁移）+ 题库 5/5 + 6/6 + replay + debug + `play --headless` 冒烟。
> 两个补口同日收口：`play` 实机入口（两小样 + 脚手架模板），贴图随游戏走 + `play` 从 exe 旁挂
> 资产（用户实机"不出画面"复现的修复，见 [migration-plan.md](migration-plan.md) §8）。

### 8.3 引擎缺口补齐（④ 多层瓦片 + ⑤ 确定性 A*，2026-12-24 开工）

> 范围 = [scope.md](scope.md) 附录「共性缺口汇总」第 4、5 条（影响 3/6 类目标游戏的共同前置）。
> 实施切片与逐片记录见 [engine-gaps-plan.md](engine-gaps-plan.md)。

1. **④ 多层瓦片合成 + 逐瓦片碰撞语义**（✅ 已完成 2026-12-24）：`TilemapLayers` 多层资源
   （快照态：多层 byte 网格 + 逐层碰撞开关 + 规范 codec）+ `Collision.AabbTilemap` 栈重载
   （碰撞开启层并集求最小推出，单层行为逐项对拍）；`TilemapRenderLayer` + `FrameExtractor`
   多层重载（`tile.<L>.<X>.<Y>` 命名、SortKey = 列表层序、每层独立图集/orientations/颜色/渲染层）；
   Tiled 多层导入（`Tilesets` 列表 + firstgid 归属 + 一层一素材绑定 + 混刷报错提示拆层 +
   `ToTileLayers`）。`TilemapData` 与快照格式 v1 逐字节不动（新增 codec 是增量，
   见 [compatibility.md](compatibility.md) §2）。
2. **⑤ 确定性 A\* 寻路**（✅ 已完成 2026-12-24）：`GridPathfinder` 纯函数——整数网格 A*、4/8 连通
   （8 向禁拐角切割）、整数代价 10/14（Manhattan / Octile 启发式）、平局裁决全确定
   （f → h → y → x → 入队序，严格全序）、`GridPathOptions` 8 向开关 + 展开预算，与
   `TilemapLayers` 碰撞合成对接；无状态不进快照，"同地图同起终点 → 同路径"入确定性合同。
3. **⑧ 音频格式面**（✅ 已完成 2026-12-25）：`Niantu.Assets.AudioLoader` 统一 WAV（自研 RIFF 解析，
   PCM 8/16/24/32 位 + IEEE float）/OGG Vorbis（NVorbis）/MP3（NLayer）→ 交错 S16LE（`PcmAudio`），
   **内容嗅探**而非扩展名定格式（照 TextureLoader 判决）；cue 全量解码缓存、**BGM 流式解码**
   （`IPcmStream` 逐块拉取、内存恒定）+ 循环无缝重绕（`LoopingPcmStream`）；cue 解析定序
   wav→ogg→mp3 写进合同。瞬态命令、踪迹语义与确定性合同零波及。实施记录见
   [audio-gaps-plan.md](audio-gaps-plan.md)。
4. **⑥ 平台运动学惯例件**（✅ 已完成 2026-12-25，降级为可选惯例件）：游戏侧已实证可行
   （`examples/games/Platformer`：one-way 碰撞 + 载人移动平台），引擎只沉淀写法——
   `OneWaySolid` 标记 + `AutoMover` 巡航组件（`MoverSystem` 端点钳位翻转）、
   `Collision.OneWayLand` 纯函数（永不横向阻挡/永不阻挡上升者 + Y 最近面护栏）；
   垂直 mover 隐式载人（调度序：movers → 乘客解析）。手感常量/斜坡/水平载人留游戏侧。
   实施记录见 [kinematics-gaps-plan.md](kinematics-gaps-plan.md)。（2026-12-25 分层纪律落地：
   四件全部迁入层 2 `Niantu.Genres.Platformer`，包版本 0.9.0。）
5. **⑦ 内容数据约定**（✅ 已完成 2026-12-25，落为能力扩展包）：新包 `Niantu.Content`
   （**零引擎依赖**）——`ContentLoader`/`ContentTable<T>`/`ContentRow`，表形状
   `{ "rows": [...] }` + 非空唯一 `"id"`，响亮校验（缺/多/坏/重复 id 启动期报错 + 路径定位），
   内容 = 环境（不进快照/哈希，状态按 id 引用）。双类型样例（items/recipes + dialogue）
   证"类型通用"；跨表引用/业务规则 = 游戏侧二段校验。schema 合同见 §4.10，
   实施记录见 [content-gaps-plan.md](content-gaps-plan.md)。

## 9. 设计决策记录（简版）

1. **不 fork 现有引擎**，只组合成熟库，自研薄运行时层，掌握调试和确定性语义。
2. **C# 全栈**：引擎和 gameplay 都是强类型 C#；wasm 推迟后，.NET 10 + SDL3 的组合没有阻塞。
3. **headless-first**：先有 Null 平台、输入脚本和软件渲染器，再接窗口；测试和 agent 都不需要屏幕。
4. **诊断数据与模拟状态分离**：哈希/快照只包含影响未来的状态，事件和 draw list 可重建、可裁剪。
5. **机器可读优先**：默认 JSON，稳定错误码，退出码区分用法/运行/回放不匹配。
6. **小表达式语言而非脚本**：watch/查询路径固定且可校验，安全、可预测、不需要动态编译。
7. **端口与适配器**：`Niantu.Abstractions` 保持极小；平台库版本变化不影响 `Niantu.Core` 和游戏。
8. **名字叫 Niantu（粘土引擎）**：寓意小时候玩粘土游戏——先捏起来、能玩，再慢慢捏好。
9. **交付形态走 B 派**（2026-12-23）：游戏是独立项目、引擎是引用的库。判断依据：AI 时代
   "自建工具/管线/基础设施"的成本被 coding agent 大幅压缩，确定性与可查询/可复现/可验证的价值上升
   ——B 派的短板（无编辑器、工具自负）不再是决定性差距，长板（代码即内容、结构清晰、天然可测试）
   恰是 agent 最需要的。当前 in-repo、编译期注册的形态是过渡态；迁移三件事见 §8.2。
10. **补间按通道拆组件**（2026-12-23）：并行补间是常态（移动+淡出、缩放+旋转），单实体一个 Tween
    组件装不下多条曲线；每通道一个组件 + 系统按注册遍历，快照纯加性扩展、零迁移。角度补间保持值语义
    （不搞最短弧自动绕圈），因为"转一整圈"是主需求，最短弧会把 `To = From + 360` 变成原地不动。
11. **旋转渲染走统一软件光栅化**（2026-12-23）：`SDL_RenderTextureRotated` 的 GPU 采样规则随驱动/
    后端变化，无法与软件规则逐像素对齐；320×180 逻辑分辨率下 CPU 光栅化整帧 + 上传纹理让"双渲染器
    逐像素一致"由构造成立（SAT 覆盖规则在 θ=0 严格退化为原有 Floor/Ceiling 规则），SDL 只负责放大呈现。
    代价是放弃 GPU 逐命令绘制——在这个分辨率下本来就没有收益。
12. **Tiled 薄导入，翻转映射为 D4 朝向**（2026-12-23）：碰撞与仿真只见字节值（0=空/非 0=实心），
    翻转/旋转是渲染侧每格朝向（`TileOrientations`，不进快照）；TMX 三个翻转标志按"对角先、再水平/
    垂直"的规范映射到 (90° 倍数, 轴翻转)。hex 旋转标志与多 tileset 明确报错而不是静默近似。
13. **外部游戏注册走显式注册 API**（2026-12-24）：游戏方拥有 `main()`，外部 exe 的 `Main` 显式注册
    自己的 `IGame` 后调用宿主入口（不是把 dll 塞进宿主——零反射 / NativeAOT 契约下没有 plugin 路线）。
    语义三条：重复 Id fail fast、注册顺序 = 优先级（显式注册排内置前，`Default` = 表首语义不变）、
    首次 resolve 即冻结。source generator 留给注册行冗余成为真问题的阶段后补。
    **增补（2026-12-24，§8.2 第 1 件前置验证实测暴露）**：**显式注册覆盖内置孪生**——搬出过渡期
    语义：外部版可与内置孪生同 Id 共存，显式版胜出（表中只留显式版）；显式-显式、内置-内置重复
    仍 fail fast（"重复 Id fail fast" 收窄为同区内）。真搬出时 Id 跟随游戏、内置行同笔删除，
    此规则休眠。实施切片见 [migration-plan.md](migration-plan.md)。
    **（2026-12-24 真搬迁收口：平台跳跃 / VN 的内置孪生已删，遮蔽规则对两款游戏已休眠；
    规则保留——外部游戏仍可遮蔽其余内置孪生，测试 `GameRegistryTwinShadowing` 锁语义。）**
14. **NuGet 包面拆包、门面留名、统一 0.1.0**（2026-12-24）：宿主入口库（`Niantu.Cli` /
    `Niantu.Debug` / `Niantu.Play` / `Niantu.Eval`）**不拖内置游戏**——`GameCatalog` 门面
    下沉 `Niantu.GameApi`（外部作者看到的公共面零改动），内置数组改名 `Builtins.Games`
    （in-repo 插行契约一字迁移）；三个宿主 exe 的 `Main` 移入薄壳项目 `Niantu.*.App`
    （二进制名 `niantu` / `niantu-play` / `niantu-debug` 不变；`niantu` 工具包 id 改
    `Niantu.Tool`）。版本全家桶统一 **0.1.0** 起（SemVer 0.x，1.0.0 = 面稳后再锁）；
    「快照格式 v1」（`Snapshot.Version = 1` 的形状 + 确定性与哈希合同 + 回放格式）独立成
    契约 + 守门测试，不跟包版本走。实施切片见 [migration-plan.md](migration-plan.md) §7。
15. **游戏行为覆盖随游戏走**（2026-12-24，真搬迁拍板）：引擎 CI 看不见仓库外项目，游戏行为的
    回归覆盖由**游戏自己的验收线**承担（`verify.ps1` 冻结基线 + 题库子集 + `selftest` 自检）；
    引擎侧测试只留引擎语义（注册表、确定性合同、包面纯净、宿主纯度）。C# 行为测试的断言按性质
    分流：行为语义进题库（behavior 题带固定输入即回归测试）、参考解性质进冻结哈希（逐字节
    覆盖一切 outcome）、字库/可玩性进 selftest。创意题 checks 是题面下限，不为回归加码。
    实施切片见 [migration-plan.md](migration-plan.md) §8。
16. **游戏资产随游戏走，`play` 从 exe 旁挂资产**（2026-12-24）：字库/贴图/音频是**游戏资产**，
    随游戏项目走（csproj `Content` 随构建复制到 exe 旁），不借引擎仓库的资产目录。宿主默认从
    **工作目录**挂资产（工具动词 `run --shot` 等沿用此惯例）；游戏自持 `main()` 的 `play` 动词
    把工作目录设到 exe 旁（`SetCurrentDirectory(AppContext.BaseDirectory)`）——双击、快捷方式、
    任意 shell 启动都出画面。资产可解析性进游戏 selftest（每个 `TextureRef`、每个可显示字符
    有出处）。动因：真搬迁后 Vn 小样换工作目录启动黑窗（贴图留在引擎仓库 `textures/`）。
17. **一层一 tileset**（2026-12-24，缺口④拍板）：多层瓦片的每层绑定**一张**图集；Tiled 单图多
    tileset 按层归属（gid → firstgid 最大的 tileset），一层混刷多素材导出时报错提示拆层。
    不做格子级 tileset 引用：Tiled 常规画法即"一层一素材"，byte「local id + 1」格子语义零改动、
    图集查找 O(1)；真有"一层混多素材"刚需再升级，不冲突。实施见
    [engine-gaps-plan.md](engine-gaps-plan.md)。
18. **寻路是纯函数、平局全序**（2026-12-24，缺口⑤拍板）：`GridPathfinder` 整数 A*（直行 10 /
    斜行 14，Manhattan / Octile 启发式，零浮点）；开放集优先级 f → h → y → x → 入队序**严格
    全序**，路径不依赖堆实现与平台；8 向禁拐角切割；可选展开预算防大图跑飞。无状态不进快照，
    "同地图 + 同起终点 → 同路径"是确定性合同的一部分。实施见
    [engine-gaps-plan.md](engine-gaps-plan.md)。
20. **输入按压边沿 + 网格一格一步**（2026-12-25，真机试玩教训落地）：`InputState.Pressed(action)`
    补上"按下这一 tick"的边沿事件（同 tick 松开再按算新按压、跨 tick 重复 down 不算；边沿随
    `InputScript.Apply` 每 tick 清算，不进快照）；Sokoban `player.step` 从"按住每 tick 一格"
    （60 格/秒连发，真机反馈"按键过于敏感，不是一步一步的"）改为**按下走一格 + 长按每 15 tick
    续走一格**。行为基线**显式重冻结**：`sokoban-idle-50` `e07efd6e2abc0f75` → `eb3bc975dc54fec8`、
    `sokoban-solve` `105393cbb96c4be3` → `eb7db06929694c96`——12 步标准解的 moves=12 / solved=1
    逐项不变（走法时序不变），仅快照新增 `stepCooldown` 资源；题库答案键零改动。包版本
    0.2.0 → **0.3.0**（`InputState.Pressed` 增量面）。
21. **输入层 A 档补齐（Godot 基准对表，2026-12-25）**：`Released` 松开边沿（与 `Pressed`
    成对）；鼠标右/中/X1/X2 键动作绑定（默认右→`pointer.right`、中→`pointer.middle`；
    左键仍驱动指针通道）；滚轮四向一 tick 动作脉冲（默认 `wheel.up/down/left/right`，
    复用滑动脉冲管线）；手柄震动（`TickContext.Rumble` 瞬态命令 + `IHaptics` 端口，
    照音频队列模式）；**玩家槽**（槽 0 = 共享键鼠触笔，手柄按插入取 1..7 最低空槽；
    无参读法 = 全槽并集，单人行为逐字节不变，本地多人可分辨）。格式演进均走合同的增量
    路径：回放事件新增**可缺省** `player` 键（`WhenWritingDefault`，单人回放字节不变）；
    快照新增条件字段 `Players` 并随附**版本门**（`Version` 1|2、其余 fail fast；无玩家槽
    状态时逐字节保持 v1）。**零行为基线重冻结**（输入状态不进哈希）。包版本 0.3.0 →
    **0.4.0**。差距全景与 B/C 档见 [input-gaps-plan.md](input-gaps-plan.md)。
22. **输入层 B 档补齐（2026-12-25）**：双击一 tick 脉冲（`BindDoubleClick`，500ms 窗口可调）；
    组合键（`BindChord`，修饰键连带翻转动作）；**动作强度**（`GetStrength` 0..255，半推
    摇杆 = 半速，`strengthInputs` 录制通道 + 快照 `Strengths` ⇒ **快照 Version 3**，版本门
    扩到 1|2|3）；相对位移 + 鼠标捕获（`relativeInputs` 通道 + `SetMouseCapture`，捕获是
    宿主/自动化策略，模拟只见位移）；文本输入（`textInputs` 通道含 IME 提交 + `SetTextInput`）；
    按键 echo（`Echoed` 边沿 + 回放可缺省 `echo` 键）。三路新通道照旧全走录制/回放合同
    （回放映进规则允许可缺省新键，`ReplayFormatFrozen` 冻结键序）；相对/文本/echo 是逐
    tick 瞬态（同边沿语义，不进快照），强度是持久输入状态（走快照 v3）。`--input-check`
    新增双击/组合键/捕获(C)/文本(T)/echo 判据。包版本 0.4.0 → **0.5.0**。C 档维持不做。
19. **平台支持面 = Windows / Linux；macOS 不支持、无支持计划**（2026-12-24，明示判决）：
    CI 矩阵、分发 RID、承诺面**均不含 macOS**，后续路线也不排 macOS——不等容量、不等条件，
    就是不做。2026-12-22 首跑曾在 macOS arm64 实测冻结哈希逐位一致，该数据降级为历史记录，
    不构成任何承诺（[compatibility.md](compatibility.md) §1 同步）。web/wasm 维持不做。
23. **音频格式面 = 内容嗅探 + 流式音乐**（2026-12-25，缺口⑧拍板）：解码进 `Niantu.Assets`
    （`AudioLoader`，照 TextureLoader 的"内容定格式"判决，扩展名只做解析定序 wav→ogg→mp3）；
    WAV 自研 RIFF 解析、OGG/MP3 用纯托管库（NVorbis/NLayer，MIT，照 StbImageSharp 先例）；
    cue 全量解码缓存、**BGM 流式解码**（`IPcmStream` 逐块 + `LoopingPcmStream` 循环重绕，内存恒定，
    用户拍板不走整轨解码）。`IAudio` 端口、瞬态命令、踪迹语义、确定性合同零波及。
24. **平台运动学 = 可选惯例件**（2026-12-25，缺口⑥拍板）：游戏侧已实证 one-way 碰撞 +
    载人移动平台纯靠现有原语可行（`examples/games/Platformer`），引擎只沉淀写法不添底座——
    `OneWaySolid` 标记 + `AutoMover` 巡航组件、`Collision.OneWayLand` 纯函数（经典规则：
    永不横向阻挡、永不阻挡上升者；Y 最近面护栏防"从下方深叠被瞬移上顶"）、`MoverSystem`
    （端点钳位翻转）。**垂直 mover 隐式载人**（mover 先动、乘客解析后到即贴顶面）写成调度序
    合同而非 carry 状态；水平 mover 载人留游戏侧（"谁站在顶上"需精确相等或隐藏容差，前者
    浮点脆、后者违数学面纪律）。手感常量与斜坡明确不进引擎。见
    [kinematics-gaps-plan.md](kinematics-gaps-plan.md)。（落点后续由 §9-26 迁入
    `Niantu.Genres.Platformer`。）
25. **类型特化 = 类型通用 + 松耦合能力扩展包**（2026-12-25，缺口⑦拍板，后续一切类型特化的
    共同前提）：①**本体稳定**——`Abstractions`/`Core`（ECS、快照、确定性合同）只收与游戏类型
    无关的东西，类型特化永不回灌本体；②**特化按"类型通用"的粒度落**——动机可来自某一类游戏，
    落下的能力必须跨类型可用（不做"VN 对话引擎""农场合成引擎"），单类型规则（作物生长期、
    连段表、掉落玩法）留游戏侧；③**特化 = 松耦合能力扩展包**——独立包、对本体单向依赖、
    opt-in（注册/调度才生效），演进与本体解耦。先例：UI 原语（②）、平台运动学惯例件（⑥）；
    首个显式应用：`Niantu.Content`（⑦，零引擎依赖 = 最强单向依赖，架构锁测试机械锁死）。
    见 [content-gaps-plan.md](content-gaps-plan.md)。
26. **三层分层纪律 = 引擎核心 / 类型通用件 / 游戏特化**（2026-12-25，[layering.md](layering.md)）：
    层 1 与类型无关；层 2 = 某游戏类型的**业内通用做法**的参数化抽象（`Niantu.Genres.<Genre>`，
    六类型命名）；层 3 = 个别游戏的设计决策，**只以 `examples/` 形态在库**、不进包面。
    判据：换个同类型游戏还需要吗 / 机制 vs 内容 / **第二用户规则**（上提门槛）。依赖方向
    `1 ← 2 ← 3` 由 `LayerBoundaries` 测试守门。本条细化 §9-25 ②：特化落点允许按类型
    （"VN 对话框""平台运动学惯例件"可以是合法的层 2），但"单类型内容/规则留游戏侧"不变。
    首个层 2 落件：平台运动学惯例件从 `Std2D` 迁入 `Niantu.Genres.Platformer`（`OneWaySolid`
    / `AutoMover` / `MoverSystem` + `Collision.OneWayLand` 更名 `PlatformerCollision.OneWayLand`）。
27. **多图世界 = map-local 坐标空间 + MapId 过滤；瓦片网格锚定世界原点**（2026-12-25，
    地图切换 spike 拍板，[requirements-breakdown.md](requirements-breakdown.md) 差距表 #1）：
    `TilemapData` 网格无世界偏移（`ExtractTiles` 按 `tileX * tileSize - camera.X` 出屏坐标），
    空间分区多图对瓦片不成立；多图约定 = 每图一个 map-local 坐标空间 + `MapId` 组件 +
    可见性同步（`Sprite.Visible = MapId == 当前图`，他图实体 `why-not-visible` 报 `Invisible`）
    + 换渲染层/传送，各图状态全程模拟、全程进快照。实证与回归线：`examples/map-switch`
    （切换序列回放逐检查点同哈希）。附带修正：**贴边不是碰撞**（半开区间，与 `AabbAabb` 一致）——
    `OverlappingTiles` 的 `1e-6f` 边缘排他在坐标 ≥ ~64 时被 float32 舍入吞掉、贴边误判碰撞
    （自由移动在墙前莫名提前停），改为精确边界算术（`ceil(Right / tileSize) - 1`）；
    回归断言在 tests 的 collision 用例。
28. **规模预算 = 16.6ms 合同线 + 宽线先行**（2026-12-25，[requirements-breakdown.md](requirements-breakdown.md)
    差距表 #2）：规格口径（§3：同屏怪 30–80、掉落 50–200、地牢 100×100 格以上）取全上限立合成
    负载 `examples/scale-stress`（80 怪 + 200 掉落 + 128×128 双层地牢），perf check 机制从轻载
    升级为规模守门：`throughput`/`duration`/`frame-stats`/`event-budget` 检查 + `measured` 原始
    测量值随结果汇报（基准数字有出处）。预算**宽线先行**（≥8× 余量防 CI 机器抖动、非阻塞汇报），
    观察后由 v3-plan 收紧到合同线（tick + 提交合计 ≤ 16.6ms）并阻塞化。附带修正：eval 的
    `events`/`event-budget` 计数被 `DebugSession.Events` 的 `limit ?? 50` 静默截断——调试面的
    50 行默认保留，计数方显式传无界 limit（回归线 = scale-stress 的 400 计数）。
    **已兑现（M13，2026-12-25，v2.3.0）**：perf 任务收合同线口径（新增 eval check `frame-budget`
    = 均 tick + 帧提交合计 ≤ 16.6ms，附 tickMs/submitMs 分项；宽线三项吞吐/时长/提交 ≤ 50ms 退役），
    CI perf 检查阻塞化（触线红灯）；观察期基线留档 `examples/scale-stress/README.md`。
