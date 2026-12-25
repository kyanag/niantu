# 输入层差距计划（Godot 基准）

来源：2026-12-25 输入层盘点（以 Godot 为基准对表键盘/鼠标/手柄三通道）。
结论：通道铺得全（键鼠手柄触摸笔都通），但每个通道只有"够玩"的一半。
用户决定：A/B 两档都做，**A 档先行**。

## 1. 差距盘点

### A 档（主流标配）——本期

| # | 缺口 | 现状 | 做法 |
|---|---|---|---|
| 1 | 鼠标滚轮（上/下/横滚） | 完全没有 | `ActionMap.BindWheel` → 一 tick 动作脉冲（复用滑动脉冲管线） |
| 2 | 鼠标右/中/X1/X2 键 | 代码写死只收左键 | `ActionMap.BindMouseButton` → 动作（左键继续驱动指针通道） |
| 3 | 松开边沿 `Released` | 只有 Pressed | `InputState.Released`，与 Pressed 成对 |
| 4 | 手柄震动 | 完全没有 | `TickContext.Rumble` 瞬态命令 + `IHaptics` 端口（照音频队列模式） |
| 5 | 玩家槽（多手柄可分辨） | 所有手柄混进一条流 | 共享槽 0 = 键鼠触笔；手柄按插入取 1..7 最低空槽；每槽独立动作/模拟通道状态 |

### B 档（特定玩法才要）——下期

6. 双击标记；7. 修饰键 + 组合绑定（Shift+A）；8. 鼠标捕获 + 相对位移；
9. 动作强度（半推摇杆=半速）；10. 键盘文本输入（IME）；11. 按键 echo。

### C 档（维持不做）

陀螺仪/加速度计、笔倾斜角、双指缩放/平移手势、OS 光标管理。

## 2. 玩家槽设计（A 档 5 的核心决定）

- **槽 0 = 共享**：键盘/鼠标/触摸/笔 + 任何合成输入；**手柄按插入顺序取 1..7 最低空槽**，
  拔出释放（复用同槽）。真机单手柄行为不变：所有读法都走"并集"语义。
- 读法两层：`IsDown(action)` = **任意槽**（单人游戏零改动）；`IsDown(player, action)` =
  该槽（本地多人）。`Pressed/Released/GetAnalog` 同构。
- `GetAnalog(channel)` = 合并字典（沿用"最后写入者"语义，与今天逐字节一致）；
  `GetAnalog(player, channel)` = 该槽值。
- 回放/脚本：`InputEvent`/`InputAnalogEvent` 增加**可缺省** `player` 键（默认 0，
  `WhenWritingDefault` 不落字节——键盘/单手柄回放与今天逐字节一致）。符合回放映进规则
  "新增键必须可缺省"。
- 快照：新增**条件字段** `Players`（照 Pointer/Analogs/Touches 的"非默认才写"先例）：
  仅当存在槽 ≥ 1 的输入状态时写出（含槽 0 的完整逐槽状态，解决"同一动作多槽并持"的
  重建歧义），此时 `Version` = **2**；否则维持 v1 逐字节不变。读取方版本门：接受 1|2，
  其余 fail fast（compatibility.md §2 本就承诺"v2 引入时随附版本门"）。
- **状态哈希不受影响**：输入状态不进哈希（快照里的输入字段只为续玩服务）；
  冻结锚点零改动、无基线重冻结。

## 3. 切片

1. **Released 松开边沿**：InputState 边沿对补全 + 测试。
2. **鼠标键 → 动作**：BindMouseButton（默认右→`pointer.right`、中→`pointer.middle`）
   + SDL3 收全五键 + 测试。
3. **滚轮 → 脉冲**：BindWheel（默认 `wheel.up/down/left/right`）+ SDL3 滚轮事件 + 测试。
4. **玩家槽**：InputState 逐槽状态 + InputTransition.Player + 回放 `player` 键
   + 快照 `Players`/Version 2/版本门 + 合成输入带槽 + 双手柄测试。
5. **震动**：TickContext.Rumble/StopRumble + IHaptics（Null 有踪迹、SDL3 过真手柄）
   + PlayHost 消费 + input-check 按键震一下。
6. **收口**：文档（本文档记录、compatibility §2/§3、design §9、device-checklist §1
   修"左/右键"文案并补新通道）、包版本 0.3.0 → 0.4.0、全量测试 + eval。

## 4. 实施记录

（各片完成后填写。）
