# 真机验证清单（设备到侧即销账）

引擎侧全部就绪，以下验证需要真设备（挂账见 design §7 / v2-plan §5）。每条一条命令、一个明确判据。

## 1. 输入设备（A2 挂账：模轴 / 多点触控 / 手写笔）

```
niantu-play --input-check
```

窗口里逐项触发设备，全部通道应依次点亮：

| 通道 | 动作 | 判据 |
| --- | --- | --- |
| 键盘 | 任意方向键 | 对应动作位亮起（按住持续、抬起归零） |
| 鼠标 | 移动 + 左/右键 | 指针坐标与按钮位实时跟随 |
| 手柄 | 摇杆推满 + 扳机半/全按 | 模轴值 0..255 连续变化（非 0/1 两态） |
| 多点触控 | 双指同时按屏 | 两个触点同时在位、抬起各自归零 |
| 手写笔 | 笔尖轻触/重压 | pressure 0..255 随压力连续变化 |

任何通道不亮或跳变，用 `niantu-play --input-check --record out\device.replay.json`
录一段并附到 issue（回放文件即证据，`niantu replay` 可复现）。

## 2. 音频（混音听感挂账）

```
niantu-play --audio-check
```

判据：BGM（循环）与 SFX（拾取/受击/胜利）双流同时可闻、SFX 打断不重启 BGM、
无爆音/无静音段。CI 无声卡环境跑同一路径只验命令追踪（Music/Played/Misses 计数），
**听感**只能真机确认。

## 3. 真机游玩（内置三游戏）

```
niantu-play --game niantu.demo.slimes
niantu-play --game niantu.games.breakout
niantu-play --game niantu.games.sokoban
```

平台跳跃与 VN「星夜灯塔」两个小样已迁出仓库（docs/migration-plan.md §8），用各自的 exe 真机验
（`F:\projects\niantu-games\{Platformer,Vn}\bin\Debug\net10.0\*.exe play`）。

判据：三个内置游戏均可玩（键鼠操作与设计一致）、`niantu-play --game <id> --ticks 10 --headless --json`
的 finalHash 与 CI 断言一致（同哈希合同延伸到真机窗口）。

键位（默认 `ActionMap`）：方向键/WASD 走、**Space/Z 跳**（手柄 A；平台跳跃小样实证）、手柄十字键与左摇杆移动。

## 4. 触控/笔真玩（可选加验）

`niantu-play` 支持 `--map` 自定义映射；触点/笔压经 `ctx.Input.Touches` 进模拟（M2 切片 C），
可在任意游戏上用触屏操作验证手感。
