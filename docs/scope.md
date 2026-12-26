# Niantu 引擎范围：目标游戏类型与能力边界

> 一句话：Niantu 不追求功能完备，**功能边界由目标游戏类型反推**。这是一条拒绝线。

## 为什么需要这份说明

Niantu 是个人项目，做不到、也不打算做 Cocos/Unity 那种历史悠久、功能完备的通用引擎。
对个人项目而言，危险的不是"功能少"，而是被功能完整性绑架——无休止地对标成熟引擎查漏补缺。
因此把范围写死：**引擎只为下面这几类游戏服务；撑不到这些游戏的功能不做，
做得出这些游戏的功能做深做稳。**

这份说明是长期边界依据，用途有三：

1. **拒绝线**：任何功能请求、任何 agent 提议的"引擎应该有 XX"，先问"目标游戏类型需要吗"，
   不需要就挂账或明确拒绝。
2. **排期依据**：能力差距按"离目标游戏类型最近"排序，而不是按功能清单查漏补缺。
   差距的**发现**靠对目标游戏类型做系统级拆解（需求拆解表：
   [requirements-breakdown.md](requirements-breakdown.md)），**不靠做小样撞缺口**；小样只做验收。
3. **分工边界**：超出引擎底座的玩法上层建筑（任务系统、对话逻辑、物品规则……）是游戏侧代码，
   不要求引擎提供。代码落位（引擎核心 / 游戏类型通用件 / 游戏特化三层）见 [layering.md](layering.md)。

## 目标游戏类型

往后用 Niantu 做的游戏主要是这六类：

| 类型 | 示例游戏 | 空间模型 | 对引擎的关键需求 |
| --- | --- | --- | --- |
| 生活模拟 / 经营（Life simulation） | 星露谷物语 | 俯视网格 | 多层瓦片、深度排序（y-sort）、时间推进、数据驱动内容（作物/物品/配方）、NPC 对话与日程、存档 |
| 横版清版动作（Beat 'em up） | FC 双截龙2、街机恐龙时代/三国志 | 横版 + 地面伪深度 lane | 卷轴相机、lane 移动 + y-sort、近战判定、动画状态机、刷怪编排 |
| 平台跳跃（Platformer） | 马里奥 | 横版平台 | 重力/跳跃（可变跳高）、瓦片碰撞（单向/移动平台）、相机跟随 |
| 剧情向队伍 RPG（JRPG 式） | Inotia 系列 | 俯视 | 队伍/技能/装备/任务数据、对话树、触屏输入、存档 |
| 视觉小说 / 文字冒险（Visual Novel / ADV） | Galgame 作品 | 纯 UI/文字 | 中文文本排版、对话框/立绘/选项分支、回看、存档点 |
| 刷宝 ARPG（Hack & Slash） | 暗黑破坏神2 | 斜俯视 | 种子化程序生成（地牢）、随机词缀物品、怪物群与寻路、掉落、物品提示 UI |

## 共同分母：引擎投资方向

六类游戏归纳出的最大公约数，就是引擎要"做深做稳"的能力面：

- **全部 2D、单机**：无联网、无对战同步、无 MMO。2D 精灵与瓦片是唯一的表现层。
- **三种空间形态**：横版（含伪深度 lane）、俯视/斜俯视、纯 UI/文字。
- **表现**：精灵/瓦片渲染（含多层合成）、深度排序、动画、文本与 UI——
  **中文排版是刚需**（galgame、RPG 对话、物品提示都靠它）。
- **模拟**：固定 tick 确定性模拟、"够用即止"的碰撞（AABB/圆/瓦片）、跳跃与简单运动、
  种子化随机（程序生成、随机词缀、掉落）。
- **内容与数据**：数据驱动的内容表（作物/物品/技能/任务/对话），存档与快照。
- **交互**：键盘、手柄、触屏，音频。

注意分层：任务系统、对话系统、物品/装备规则、种植/合成逻辑等**玩法上层建筑属于游戏侧**
（B 派 code-first，见 [design.md](design.md) §2），引擎只提供它们赖以生存的底座。
个别玩法细节（马里奥的可变跳高手感、清版动作游戏的连段规则）同样是游戏侧代码；
引擎负责的是让它们**可确定性复现、可查询、可调试**。
"游戏侧"的落位纪律与"某类型业内通用做法"的上提口径（机制进 `Niantu.Genres`、内容留游戏）见
[layering.md](layering.md)。

## 明确不做（拒绝线）

由目标游戏类型反推，以下**不做**（除非范围本身修订）：

- **3D / 2.5D 透视渲染**——全部 2D。
- **网络多人**：联机、对战同步、rollback netcode、MMO。
- **完整物理引擎**：刚体/关节/布娃娃/流体；碰撞做到"够用"为止。
- **可视化编辑器**：将来也只会是调试协议的一个客户端（design.md §2）。
- **shader graph / 高级着色器管线**、复杂 VFX 编辑器；简单效果用精灵、补间、动画实现。
- **功能完备性对标**：不追赶 Cocos/Unity/Godot 的功能清单，不因"别的引擎有"而做。
- **web/wasm**（v0 延期）与**脚本运行时**（游戏逻辑就是编译后的 C#）——技术范围详见 [design.md](design.md) §2。

诚实边界：即使在这六类游戏内，标准也是"**做出这类游戏的底座**"，而非"这类游戏功能清单齐全"。
个人项目的"够用"，指 agent（或人）能用它把上面六类游戏做出来、并享受确定性调试的全流程，
而不是开箱即得全部玩法系统。

## 与目标游戏类型的契合点

这六类不是随便划的，它们与确定性 headless 引擎的长板天然契合：

- 暗黑2 式地牢 = 种子化程序生成，`SimRng` + 快照/回放让"这张图不对"可复现到 tick。
- galgame/RPG 的分支与任务 = 数据驱动、可断言、可进评测任务集。
- 平台跳跃的"手感"问题被隔离在模拟层之外：模拟可确定性复现，手感调参就是可重复实验。
- 清版动作/农场模拟的长会话 = 快照恢复、检查点校验的主场。

## 与其他文档的关系

- **技术范围**（确定性承诺、语言、平台、交付形态）：[design.md](design.md) §2
- **设计与路线图**：[design.md](design.md)
- **缺口发现口径与需求拆解表**：[requirements-breakdown.md](requirements-breakdown.md)
- 本文只回答"引擎为做什么游戏服务、因此做什么、不做什么"；附录记录"现状 vs 目标游戏类型"的差距快照。

## 附录：现状差距对照（2026-12-25 快照，基于 v2.2.0 / 包面 0.9.0）

> 这是一张会过期的快照：随实现进展更新或销账。符号：✅ 够用 / 🟡 部分（有替代或在游戏侧）/ ❌ 缺。
> 总体判断：**骨干已全面够用**（确定性模拟、快照/存档、回放、调试协议、评测、输入全通道、
> 纹理/精灵表/旋转/翻转/补间/粒子、多层瓦片、确定性寻路、Tiled 导入、音频管线）。缺口收敛到
> **内容数据约定（⑦）**已按类型特化三原则落地（独立能力扩展包 `Niantu.Content`，见
> [content-gaps-plan.md](content-gaps-plan.md)）。按本文分层，
> 任务/对话/装备/连段/种植等玩法上层建筑归游戏侧、不算引擎缺口；表现层底座（中文文本、
> y-sort、UI 原语）与内容层底座（多层瓦片、寻路）已补齐。

### 逐类对照

#### 1. 生活模拟 / 经营（星露谷物语）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 多层瓦片 | ✅ | `TilemapLayers` 多层合成 + 逐层碰撞开关（复合碰撞 = 碰撞开启层的并集，`Collision.AabbTilemap` 栈重载）；每层自己的图集（`TilemapRenderLayer` 分层渲染，一层一 tileset）；Tiled 多层导入（`ToTileLayers`） |
| 深度排序（y-sort） | ✅ | `YSort` 组件：同 `Layer` 内按脚底（`Position.Y + Size.H`）或自定义 `Key` 动态排序，平局按 `EntityId`（总序、确定）；未带组件的精灵保持历史 `(Layer, EntityId)` 序 |
| 时间推进 | ✅ | tick 天然即时间，日历/季节是游戏侧系统 |
| 数据驱动内容（作物/物品/配方） | ✅ | 内容表模式已补（`Niantu.Content`：表加载 + 响亮校验 + id 引用，schema 约定 design §4.10；样例 items/recipes + dialogue）；作物生长期/合成规则等玩法留游戏侧 |
| NPC 对话与日程 | 🟡 | 对话逻辑游戏侧；底座已齐（中文文本 + `GridPathfinder` 寻路） |
| 存档 | ✅ | 快照即完整模拟状态，恢复续跑同哈希；存档槽管理属宿主/游戏侧 |

#### 2. 横版清版动作（双截龙2 / 恐龙时代 / 三国志）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 卷轴相机 | ✅ | `Camera` + 帧提取 + 视口；跟随/夹取逻辑游戏侧 |
| lane 移动 | ✅ | 位置坐标自由，伪深度是游戏侧语义 |
| lane + y-sort | ✅ | "前后遮挡"是清版动作核心表现：lane 是游戏侧语义，遮挡用 `YSort` 按脚底动态排序（已销账） |
| 近战判定 | ✅ | AABB/圆 + `SpatialHash` + 最小推出；击退/硬直/连段游戏侧 |
| 动画状态机 | 🟡 | `Animator` 帧动画 + `animation.frame/finished` 事件；状态图组织是游戏侧（可选便利件） |
| 刷怪编排 | ✅ | 游戏侧系统 + `SimRng` |

#### 3. 平台跳跃（马里奥）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 重力/可变跳高 | ✅ | `Velocity` + 游戏侧系统；确定性数学合同保证手感可调参可复现 |
| 瓦片碰撞 | ✅ | AABB-瓦片最小推出 ✅；单向移动平台/载人 ✅（游戏侧实证，见 `examples/games/Platformer/Systems.cs`）；斜坡 ❌（初代马里奥无斜坡） |
| 相机跟随 | 🟡 | 相机组件在，跟随/夹取游戏侧（可接受） |

#### 4. 剧情向队伍 RPG（Inotia）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 队伍/技能/装备/任务数据 | ✅ | 同"数据驱动内容"缺口——内容表模式已补（任意行形状 + id 引用）；任务/装备规则留游戏侧 |
| 对话树 | 🟡 | 游戏侧；中文文本 + UI 原语底座已补（`FontAtlas`/`TextLayout`、`NineSlice`/`UiLayout`/`UiInteraction`） |
| 触屏输入 | ✅ | 多点触控/触摸区域/滑动/指针/笔压全通道（真机挂账待设备） |
| 存档 | ✅ | 快照 |

#### 5. 视觉小说 / 文字冒险（Galgame）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 中文文本排版 | ✅ | `FontAtlas` 图集字形 + `TextLayout`（CJK 断行含避头尾、多行、左/中/右对齐、tofu）+ `TextFont` 组件；宿主 `fonts/` 装载，生成器 `tools/font-atlas.ps1`，样例图集 `fonts/cjk-sample` |
| 对话框/立绘/选项 | ✅/✅/✅ | 小样全链实证（`niantu.games.vn`）：`NineSlice` 对话框 + 纹理立绘 + `UiLayout`/`UiInteraction` 选项列；分支数据 = 游戏侧 `VnScript` |
| 回看（backlog） | ✅ | 小样实证：`VnHistory` 六格环（快照状态）+ 呈现投影，Tab/backlog 动作开合 |
| 存档点 | ✅ | 快照 + 小样钩子（节点 SavePoint 入场发 `savepoint` 事件并计数） |

#### 6. 刷宝 ARPG（暗黑2）

| 需求 | 状态 | 说明 |
| --- | --- | --- |
| 种子化程序生成 | ✅ | `SimRng` + 快照；地牢生成写在首 tick 游戏系统里即进快照（场景层不带生成器，设计如此） |
| 随机词缀物品 | ✅ | 游戏侧数据 + `SimRng` |
| 怪物群 | ✅ | `SpatialHash` 宽相 + 性能预算 check |
| 寻路 | ✅ | `GridPathfinder` 确定性网格 A*（4/8 连通、8 向禁拐角、平局全序、可选预算；`TilemapLayers` 复合可走掩码） |
| 掉落 | ✅ | 游戏侧 |
| 物品提示 UI | 🟡 | 原语已补（9-slice/布局/hit-test/focus）；tooltip 是游戏侧组合用例 |

### 验收记录（目标游戏小样）

验收口径：每类目标游戏用 Niantu **从零完整开发出可玩小样**（游戏本体 + 参考解 + 冻结哈希 + eval 题 +
真机可玩）即该类"底座"成立的实证——不是功能清单打勾，是把游戏真的做出来。
**小样只承担验收/实证职责，不承担缺口发现职责**——发现归需求拆解表
（[requirements-breakdown.md](requirements-breakdown.md)）。2026-12-25 口径修订：
作废旧口径"共性缺口清零，后续按目标游戏类型推进小样"（做小样顺便撞缺口）——采样有偏差、
为撞一个缺口先写一款游戏周期长、且易把游戏侧设计决策误判成引擎缺口。

| 样例 | 状态 | 实证 |
| --- | --- | --- |
| ③ 平台跳跃 | ✅ 小样完成（2026-12-23） | `niantu.games.platformer`（new-game 脚手架二次实战起手）：可变跳/瓦片碰撞/单向移动平台/巡逻怪/死亡因果链/宝石+终点旗。参考解 485 tick 速通全收集；冻结哈希 idle 600t `49f628000f397cde`、速通 500t `3b68128dd65bc276`；eval 题 5 个（物理 groundTruth/死亡链/电梯承载/写脚本/改关卡场景）；真机可玩（Space/Z 跳）。**已真搬迁**出 `src/Niantu.Games`（§8，先迁仓库外，2026-12-26 迁回 `examples/games/`），exe 自注册 |
| ⑤ 视觉小说 | ✅ 小样完成（2026-12-24） | `niantu.games.vn`「星夜灯塔」：打字机对话/说话人标签/立绘/两处选项分支/四结局/回看环/存档点，全部引擎原语组合（NineSlice 对话框 + TextFont 排版 + UiLayout 选项列 + UiInteraction 焦点）。参考解速通「朋友」结局；冻结哈希 idle `d68d2746eacf0c90`、速通 `a35d8d8f94f7bf72`；eval 题 6 个（点按语义问答/打字机行为/选项导航行为/观星路线行为/写脚本/改场景）；真机可玩（Enter 推进、方向键选选项、Tab 回看）。**已真搬迁**出 `src/Niantu.Games`（§8，先迁仓库外，2026-12-26 迁回 `examples/games/`），exe 自注册 |
| ⑥ 刷宝 ARPG | ✅ 小样完成（2026-12-26） | `niantu.games.arpg`「烬火地牢」（`niantu new-game --external` 起手）：种子化 100×100 地牢（9 房间 + 走廊）/ 80 怪怪潮 / `SimRng` + `Niantu.Content` 词缀掉落 / 比对换装 / 城镇↔地牢双图 / HUD 状态投影小地图；参考解 200 tick 刷宝闭环；冻结哈希 idle 600t `3e5d42efac200e00`、闭环 200t `0f9b374a00f44ea0`；eval 题 6 个（闭环/小地图投影/跨图状态/规模合同/回放/问答）；真机可玩（Space 攻击、Enter 拾取、Esc 回城、滚轮上怪潮）。**验收线 3/6**，真身在 `examples/games/Arpg/` |
| ④ 剧情向队伍 RPG | ✅ 小样完成（2026-12-26） | `niantu.games.party`「星痕同行」（`niantu new-game --external` 起手）：40×24 单章 / 3 人 12px 队形跟随 / `Niantu.Content` JSON 条件对话树 / 任务状态机（接任务→杀 3 守卫→门槛分支交任务）/ 半即时战斗 / 2 字/tick 打字机 + 6 行回看环；参考解 370 tick 叙事闭环；冻结哈希 idle 600t `3dc6c9ffc74fa4a6`、闭环 370t `7fed6183a342774f`；eval 题 6 个（闭环/回看/条件分支/队形冻结/问答/回放）；真机可玩。**验收线 4/6**，真身在 `examples/games/Party/`；#3/#4 上提终局结论入 `layering.md` |
| ① 生活模拟 | ✅ 小样完成（2026-12-26） | `niantu.games.lifesim`「晴坪农场」（`niantu new-game --external` 起手）：三张 40×24 地图（农场/镇/矿洞）/ 12 地块耕种闭环（开垦→播种→浇水→20tick 成熟→收获→镇上售卖买种）/ 120tick 日循环 + Esc 入睡 / 矿洞敲矿 / `SimRng` 品质；参考解 545 tick 全闭环；冻结哈希 idle 600t `42cb3fd0cf05bf42`、闭环 545t `bab2090a6260e6b9`；eval 题 6 个（闭环/三图状态保留/作物阶段/日循环/问答/回放）；真机可玩。**验收线 5/6**，真身在 `examples/games/LifeSim/`；#1 第三用户对账终局结论入 `layering.md` |
| ② 横版清版动作 | ✅ 小样完成（2026-12-26） | `niantu.games.brawler`「铁巷拳影」（`niantu new-game --external` 起手）：640×180 卷轴街道 / 3 lane 伪深度 + `YSort` 按脚底双向遮挡实证 / 3 段近战连段 + hitstop 冻结 + `SimRng` 三波 8 敌清版 / 前冲与长按防御；参考解 365 tick 全清；冻结哈希 idle 600t `584f40e461f8d4ea`、清版 365t `0066ecece97280bb`；eval 题 6 个（问答/三波闭环+合同线/连段+hitstop/lane 前后遮挡×2/回放）；真机可玩。**验收线 6/6**，真身在 `examples/games/Brawler/`；印证 §4 浅表判决「底座全备、无 ❗」，无新缺口 |

小样验收线已 **6/6 收口**（v3.0.0，`verify.ps1` 132/132）；六类目标游戏小样均不承担缺口发现职责，见 [requirements-breakdown.md](requirements-breakdown.md)。

小样工程教训（实证所得，后续游戏照此避坑）：碰撞解算用**最近面推出**（按速度方向推出会挤穿墙）；
移动平台必须**单向碰撞**（下方跳穿、顶面承载）且不得压住起跳窗口；上层平台不得完全罩住目标平台。

### 共性缺口汇总（按影响面排序）

| # | 缺口 | 影响几类 | 现状 → 需要 |
| --- | --- | --- | --- |
| 1 | **中文文本与排版** | 4/6 | ✅ 已销账（`FontAtlas`/`TextLayout`/`TextFont` + 宿主 `fonts/` 装载 + `tools/font-atlas.ps1` 生成器 + `fonts/cjk-sample` 样例图集） |
| 2 | **UI 框架** | 4/6 | ✅ 已销账（原语面：`NineSlice` 九宫拉伸、`UiLayout` 堆叠/网格/锚定、`UiInteraction` hit-test/焦点导航、`UiElement`/`UiFocus`；对话框/菜单/物品栏/tooltip 由游戏侧组合，例见 `examples/ui.scenario.json`） |
| 3 | **深度排序（y-sort）** | 4/6 | ✅ 已销账（`YSort` 组件，按 Y 或自定义 key 动态排序；见 Std2D） |
| 4 | **多层瓦片合成 + 逐瓦片碰撞语义** | 3/6 | ✅ 已销账（`TilemapLayers` 多层 + 逐层碰撞开关 + 复合 `AabbTilemap`；`TilemapRenderLayer` 一层一图集分层渲染；Tiled `ToTileLayers` 多层导入；"一层一 tileset" 判决见 design §9） |
| 5 | **寻路（确定性 A*）** | 3/6 | ✅ 已销账（`GridPathfinder` 整数 A*：4/8 连通、8 向禁拐角、平局全序（f → h → y → x → 入队序）、可选展开预算；与 `TilemapLayers` 复合对接；"同地图同起终点 → 同路径"入确定性合同） |
| 6 | **平台运动学原语** | 1/6 | ✅ 已销账（降级为可选惯例件落地：`OneWaySolid`/`AutoMover` 组件 + `PlatformerCollision.OneWayLand` 纯函数 + `MoverSystem` 巡航，住 `Niantu.Genres.Platformer` 类型通用件；垂直 mover 隐式载人 = 调度序合同，见 [kinematics-gaps-plan.md](kinematics-gaps-plan.md)）；斜坡/手感常量/水平载人留游戏侧 |
| 7 | **内容数据约定** | 3/6 | ✅ 已销账（游戏内容表模式落为能力扩展包 `Niantu.Content`：`{ "rows": [...] }` + 非空唯一 `"id"` + 响亮校验 + 状态按 id 引用；行形状游戏自定义，双类型样例证"类型通用"，见 [content-gaps-plan.md](content-gaps-plan.md)） |
| 8 | **音频格式面** | 2/6（次要） | ✅ 已销账（WAV/OGG/MP3 三格式：`AudioLoader` 内容嗅探 + `PcmAudio`/`IPcmStream` 统一 S16LE；BGM 流式解码 + 循环无缝重绕（`LoopingPcmStream`）；cue 解析定序 wav→ogg→mp3；NVorbis/NLayer 纯托管解码，见 [audio-gaps-plan.md](audio-gaps-plan.md)） |

### 明确不需要补充

- **调试/验证骨干**（快照、回放、watch、因果链、eval、MCP）——六类全红利，无一需新能力；
- **输入**——六类全覆盖；
- **渲染基础**（精灵/纹理/精灵表/旋转/翻转/补间/粒子/遮挡剔除/golden 回归）——通用部分已闭合；
- **存档**——快照机制已覆盖（存档槽 UI 用 UI 原语组合）；
- **斜坡碰撞**——目标清单无斜坡硬需求（初代马里奥、清版、俯视均不需要）；
- **玩法系统**（任务/对话/装备/连段/种植规则）——归游戏侧，不列引擎缺口。

### 排期含义

按"离目标游戏类型最近"排序：**①中文文本 ②UI 原语 ③y-sort ④多层瓦片 ⑤寻路 ⑧音频格式面 ⑥平台运动学惯例件 ⑦内容数据约定全部已补**
（`FontAtlas`/`TextLayout`、`NineSlice`/`UiLayout`/`UiInteraction`、`YSort`、`TilemapLayers`/
`TilemapRenderLayer`、`GridPathfinder`、`AudioLoader`、`OneWaySolid`/`AutoMover`/`PlatformerCollision.OneWayLand`/`MoverSystem`（`Niantu.Genres.Platformer` 类型通用件）、`Niantu.Content`，见 [engine-gaps-plan.md](engine-gaps-plan.md) /
[audio-gaps-plan.md](audio-gaps-plan.md) / [kinematics-gaps-plan.md](kinematics-gaps-plan.md) / [content-gaps-plan.md](content-gaps-plan.md)）；共性缺口清零，后续缺口发现走**需求拆解表**
（自顶向下把目标游戏类型拆到系统级逐项对账，
[requirements-breakdown.md](requirements-breakdown.md)），小样退居验收位。**
除此之外，六类游戏的骨架今天就能开写。

### 真机试玩教训（2026-12-24，内置三游戏真机实测；证据与发现详见 [device-checklist.md](device-checklist.md) §5）

1. **网格/解谜移动必须离散**：按下走一格 + 长按可选慢速连发；"按住每 tick 一格"的 60 格/秒
   连发是反面教材（Sokoban 真机反馈："按键过于敏感，不是一步一步的"）。
   （✅ 已落地 2026-12-25：引擎补 `InputState.Pressed` 按压边沿，Sokoban 改一格一步 + 长按
   每 15 tick 续走，见 design §9-20。）
2. **终局要有可见反馈 + 重开路径**：demo 死后全场景静止、Breakout 球冻在原点、Sokoban 死局
   无撤销——三连反面。终局 = 静止画面 + 无出口，是试玩最差结局。
3. **试玩入口要有开局容错**：demo 无输入 7 秒必死，真机试玩两次翻车在"手还没就位人已死"；
   新手窗口期（grace）或暂停待输入是底线。
