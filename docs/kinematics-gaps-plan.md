# 平台运动学惯例件实施计划（缺口 ⑥）

> 状态：**全部完成**（2026-12-25，三切片同日收口，见 §5 实施记录）。
>
> 范围 = [scope.md](scope.md) 附录「共性缺口汇总」第 6 条：**平台运动学原语**（one-way 碰撞 +
> 载人移动平台）。来源：2026-12-25 缺口⑧收口后按需跟进。
>
> 定位（2026-12-25 与用户确认）：游戏侧已实证可行（小样 `examples/games/Platformer` 的
> `Systems.cs`：one-way 碰撞 + 载人移动平台纯靠现有原语做出来了），引擎原语**降级为可选
> 惯例件**——把已验证的写法沉淀进 `Niantu.Std2D`，省得下个平台游戏重抄一遍，不是新底座。
> 组织方式：**组件标性质、纯函数管碰撞语义、系统管巡航推进；手感常量与玩法留游戏侧**。

## 1. 现状与缺口

| 项 | 现状 | 需要 |
|---|---|---|
| one-way 碰撞 | 游戏侧手写（`PlatformerPhysicsSystem`：`velocity.Y >= 0` 才触碰、最近面推出） | `Collision.OneWayLand` 纯函数（永不横向阻挡、永不阻挡上升者） |
| 单向平台标记 | 游戏侧 `PlatformerMover` 组件自带 | `OneWaySolid` 标记组件（可与移动组合、也可静止） |
| 移动平台 | 游戏侧 `PlatformerActorSystem` 手写（OriginY/Range/Direction 巡航折返） | `AutoMover` 组件 + `MoverSystem`（轴向巡航 + 折返，opt-in） |
| 载人 | 隐式成立（mover 是动态实体 + 重叠重解析把乘客顶上去），游戏侧已实证 | 同语义沉淀为文档化合同（垂直隐式载人 + 调度序要求） |

不动的面：确定性数学合同（M8 禁 transcendentals）、快照/回放格式（组件 codec 纯加性扩展）、
`behavior-hash-lock.json`、手感常量（JumpImpulse/Gravity/JumpHoldGravity/MaxJumpHold 留游戏侧）、
斜坡（初代马里奥无斜坡，明确不做）、敌人巡逻等玩法编排（游戏侧）。

## 2. 设计判决

| 问题 | 判决 | 理由 |
|---|---|---|
| one-way 判定 | `Collision.OneWayLand(rider, platform, riderVelocityY, out pushY)`：上升者（`velocityY < 0`）**整体放行**；重叠且下降/静止时按 Y 最近面判定——**向上出口 ≤ 向下出口才落顶**（平局落顶），否则放行（从下方/深处穿过） | 经典规则 = "永不横向阻挡、永不阻挡上升者"；加最近面护栏防"从下方深叠被瞬移上顶面"（纯游戏侧写法有此隐患），薄平台场景两者逐 tick 一致 |
| 推出语义 | `pushY` 沿用 `Collision` 合同：把**第一个**矩形移出第二个的最短位移（向上为负） | 与 `AabbAabb`/`AabbTilemap` 同格 |
| 单向标记 | `OneWaySolid` 零字段标记组件（`[Component]`，codec 走 CodeGen） | one-way 是**实体级**语义；瓦片语义保持 "0=空/非 0=实心" 二值不动（design §9-12），单向瓦片不进本期 |
| 移动平台 | `AutoMover { Origin, Range, Speed, Direction, Axis }`（Axis 0=X/1=Y）+ `MoverSystem`（名字 `movers`）：每 tick `pos += Speed * Direction`，到 `Origin ± Range` 端点**钳位 + 翻转** | 钳位不越界是游戏侧实证写法（越界反弹会穿模）；轴向泛化吃下水平巡逻块，字段照 `PlatformerMover` 提纯 |
| 载人语义 | **垂直隐式载人**：mover 先动、乘客解析后到，重叠重解析把乘客顶上顶面（游戏侧已实证）；合同要求 **`MoverSystem` 排在骑乘者解析之前** | 隐式载人无需 carry 状态；水平载人**不进惯例件**——"谁站在我身上"需要精确相等（浮点脆）或隐藏容差（纪律禁），游戏侧自管载人 delta 即可 |
| mover 速度 | 不限速，但文档注明：**每 tick 位移 ≤ 乘客每 tick 下落量**时贴合紧密，快升快降会留"漂浮追赶"间隙 | 1px/tick 是实证值；约束写明而非暗藏 |
| 载人方向 | 上升平台不得把乘客挤进墙、上层平台不得完全罩住目标平台——**关卡设计约束**，进 docs 示例注释 | scope.md 小样工程教训原文 |

## 3. 切片拆解

| # | 切片 | 改什么 | 完成定义 |
|---|---|---|---|
| 1 | 组件 + 纯函数 | `Components.cs`（`OneWaySolid` 标记 + `AutoMover`）；`Collision.OneWayLand`；测试（上升放行/落顶精确 pushY/深叠放行/平局落顶/无重叠、`AutoMover` codec JSON 往返） | 纯函数语义测试全绿；不动 SDL3/游戏侧 |
| 2 | 系统 | `Systems.cs`（`MoverSystem`：轴向巡航、端点钳位翻转、id 序遍历）；测试（巡航/折返/钳位/双实体 id 序确定性 + **垂直载人集成**：MoverSystem 在前、乘客解析在后，乘客随平台上行且脚底贴顶面） | 巡航与载人测试全绿；快照往返 `AutoMover` 状态 |
| 3 | docs 示例 + 销账 | README 最小接线示例（one-way + 移动平台 + 载人调度序）；design §8.3 ⑥ 记录 + §9-24 决策；scope.md 缺口⑥销账 + 尾注；本文档实施记录；包版本 0.6.0 → 0.7.0 | 全量测试 + eval 基线 33/36 不红；0 警告 0 错误 |

**顺序 1 → 2 → 3**（2 的载人集成测试依赖 1 的纯函数，3 收口）。

## 4. 合同与验收

- **冻结面不动**：确定性数学合同（M8）、快照/回放格式（新组件 codec 纯加性）、
  `behavior-hash-lock.json`、`Collision` 既有签名与平局规则。
- **验收形态**：引擎测试（纯函数语义 + 巡航行为 + 载人集成）+ docs 用法示例（功能级口径）。
  真实游戏实证留给下一类平台跳跃小样（与 ④⑤ 同口径）。
- **已知限制**：斜坡不做；单向**瓦片**不做（one-way 是实体级）；水平 mover 载人留游戏侧；
  mover 速度与乘客贴合度的约束文档化而非机械执法。

## 5. 实施记录

- **2026-12-25 切片 1**：`Components.cs` 新增 `OneWaySolid`（零字段标记）与 `AutoMover`
  （Origin/Range/Speed/Direction/Axis，codec 走 CodeGen 自动生成）；`Collision.OneWayLand`
  纯函数——上升者（`velocityY < 0`）整体放行；重叠时取 Y 最近面（向上出口 ≤ 向下出口才落顶，
  平局落顶），`pushY` 沿用"第一参数移出第二参数"合同；永不横向阻挡。测试：上升放行/落顶
  精确 pushY/静止可落/深叠放行/平局落顶/无重叠/单轴无重叠 + `AutoMover` 与 `OneWaySolid`
  codec JSON 往返。全量 **97/97**（95 + 2），0 警告 0 错误。
- **2026-12-25 切片 2**：`Systems.cs` 新增 `MoverSystem`（名字 `movers`）——`AutoMover` 轴向
  巡航，端点**钳位 + 翻转**（不越界反弹，照游戏侧实证写法），id 序遍历、纯浮点步进。测试：
  巡航到端点/钳位翻转/Range=0 钉住 + **垂直载人集成**（`MoverSystem` 在前、`RideResolveSystem`
  在后 = 文档化调度序，乘客脚底逐 tick 贴顶面随平台上行、落地速度清零）+ 同构世界15 tick
  逐步一致（确定性）。全量 **98/98**，0 警告 0 错误。
- **2026-12-25 切片 3**（本笔）：文档收口——README 编程模型段平台运动学示例（one-way +
  移动平台载人调度序）+ `Niantu.Std2D` 库表行；design §8.3 ⑥ 记录 + §9-24 决策（可选惯例件、
  垂直隐式载人 = 调度序合同、水平载人留游戏侧）；scope.md 缺口⑥销账 + 尾注更新；
  包版本 0.6.0 → **0.7.0**。全量测试 + eval 基线不红；快照/回放格式、确定性合同、
  行为哈希锁零改动（新组件纯加性扩展）。
- **2026-12-25 迁层**（分层纪律落地，design §9-26 / [layering.md](layering.md)）：四件从
  `Niantu.Std2D` 迁入层 2 `Niantu.Genres.Platformer`（namespace 同名）——`OneWaySolid` /
  `AutoMover` / `MoverSystem` 平移，`Collision.OneWayLand` 更名
  `PlatformerCollision.OneWayLand`（层 2 的碰撞语义不挂层 1 的 `Collision` 门面）。
  实现逐字节平移、语义与合同零改动（codec 标识/字段序/推送规则原样）；README 示例与库表行、
  测试调用点同步；包版本 → **0.9.0**。`examples/games` 两个小样用的是游戏侧自写实现，不受影响。
