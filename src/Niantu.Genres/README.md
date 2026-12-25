# Niantu.Genres —— 第 2 层：游戏类型通用件

本项目是三层结构（[docs/layering.md](../../docs/layering.md)）中的**第 2 层**：
某个游戏类型的**业内通用做法**的参数化抽象。

## 契约（不可破坏）

- **只放"做法"，不放"内容"**：机制与结构可以进来；数值、关卡、剧情、专属规则
  （某个游戏的设计决策）一律属于第 3 层，只能住在 `examples/` 或仓库外的游戏项目里。
- **按类型分子命名空间**：`Niantu.Genres.Platformer` / `.BeatEmUp` / `.Vn` / `.Arpg` /
  `.LifeSim` / `.Rpg`（类型名以 docs/scope.md 的六类为准）。
- **依赖方向**：可引用第 1 层（Abstractions / Core / Std2D），禁止引用任何游戏工程；
  第 1 层任何工程不得引用本项目。
- **上提门槛（第二用户规则）**：从一款游戏里长出来的代码先按第 3 层对待，
  等第二个真实用例出现、或确证是业内标准做法，才上提进本项目。

当前已落件（2026-12-25，包版本 0.9.0）：

- `Niantu.Genres.Platformer`（[Platformer/](Platformer/)）：`OneWaySolid` 单向平台标记 +
  `AutoMover` 巡航组件 + `MoverSystem`（端点钳位翻转、id 序确定性）+
  `PlatformerCollision.OneWayLand`（经典 one-way 落地规则 + Y 最近面护栏）；
  垂直 mover 隐式载人 = 调度序合同（movers 先动、乘客解析后到），水平载人与手感常量留游戏侧。
