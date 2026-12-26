# examples/games — 六款目标游戏小样（层 3，solution 外）

> 状态（2026-12-26，**v3.0.0，验收线 6/6**）：平台跳跃 / 星夜灯塔 VN 两个小样先从
> `src/Niantu.Games/` 真搬迁至仓库外 `F:\projects\niantu-games\`（四组基线哈希逐字节零漂移，
> 见引擎 `docs/migration-plan.md` §8），随后与 M14–M17 新增的四款一起于 2026-12-26
> 迁回引擎仓库 `examples/games/` 纳入版本管理与 CI 回归，**冻结哈希零漂移，verify.ps1 132/132**。
> 六款均为 solution 外独立项目，保留 `niantu new-game --external` 的显式注册 +
> 自有 `main()` + `ProjectReference` 形态（引擎出包后可换 `PackageReference`，七件套见引擎 README）；
> 不进 `Niantu.slnx`、不打包（`<IsPackable>false</IsPackable>`），由 `.github/workflows/ci.yml`
> 单独构建并跑 `verify.ps1`。
>
> M14（v2.4.0，3/6）`Arpg/`「烬火地牢」；M15（v2.5.0，4/6）`Party/`「星痕同行」+ #3/#4 终局评估；
> M16（v2.6.0，5/6）`LifeSim/`「晴坪农场」+ #1 第三用户对账；M17（v3.0.0，**6/6**）
> `Brawler/`「铁巷拳影」+ v3 收口。

## 结构

- `Platformer/`：`niantu.games.platformer` 平台跳跃（可变跳 + 单向移动平台 + 巡逻怪 + 死亡因果链）。
- `Vn/`：`niantu.games.vn`「星夜灯塔」视觉小说（打字机对话 / 选项分支 / 回看环 / 存档点 / 四结局），
  自带资产 `fonts/cjk-sample`（字库）+ `textures/`（vn-bg / vn-moon / ui-panel 场景贴图）——
  游戏资产随游戏走。
- `Arpg/`：`niantu.games.arpg`「烬火地牢」刷宝 ARPG（种子化地牢 / 刷怪词缀掉落 / 换装 / 城镇↔地牢 /
  小地图状态投影 / 怪潮规模对照），详见 [Arpg/README.md](Arpg/README.md)。
- `Party/`：`niantu.games.party`「星痕同行」剧情向队伍 RPG（队形跟随 / 条件对话树 / 任务状态机 /
  半即时战斗 / 打字机回看环 / #3/#4 上提比对），详见 [Party/README.md](Party/README.md)。
- `LifeSim/`：`niantu.games.lifesim`「晴坪农场」生活模拟（耕种闭环 / 日循环 / 农场-镇-矿洞三图 /
  逐图安全坐标 / SimRng 品质 / #1 第三用户对账），详见 [LifeSim/README.md](LifeSim/README.md)。
- `Brawler/`：`niantu.games.brawler`「铁巷拳影」横版清版动作（3 lane 伪深度 + YSort 遮挡 /
  3 段近战连段 + hitstop / 卷轴相机 / SimRng 三波刷怪），详见 [Brawler/README.md](Brawler/README.md)。
- 每个项目：`Program.cs`（游戏拥有 `main()`：`CliHost.Run(args, new XxxGame())` 显式注册 +
  `play` 转 `PlayHost.Run`（实机窗口）+ `debug-server` 转 `DebugHost.Run` + `selftest` 自检）+
  `SelfTest.cs`（游戏自检）+ csproj（七件套：`Niantu.GameApi` + Core/Std2D + 宿主库
  Cli/Debug/Play + CodeGen Analyzer；另按需引 `Niantu.Input` 供自检）+ `tasks/`
  （本游戏题库 + scenarios/ / fixtures/ / answers.sample.json）。
- `verify.ps1`：整线验收（selftest + 冻结基线 + 题库子集 + 回放校验 + debug 主线 + play 冒烟），
  详见脚本头注释。

## 如何运行

```powershell
dotnet build Platformer\Platformer.csproj
dotnet build Vn\Vn.csproj
dotnet build Arpg\Arpg.csproj
dotnet build Party\Party.csproj
dotnet build LifeSim\LifeSim.csproj
dotnet build Brawler\Brawler.csproj

# 实机游玩（SDL3 窗口；游戏 exe 本身就是宿主，动词自选；在 examples/games 下执行）
Platformer\bin\Debug\net10.0\Platformer.exe play
Vn\bin\Debug\net10.0\Vn.exe play
Arpg\bin\Debug\net10.0\Arpg.exe play
Party\bin\Debug\net10.0\Party.exe play
LifeSim\bin\Debug\net10.0\LifeSim.exe play
Brawler\bin\Debug\net10.0\Brawler.exe play
```

- 键位（默认 `ActionMap`）：平台跳跃——方向键/WASD 走、**Space/Z 跳**、R 重开；
  星夜灯塔——**Enter/Space 推进**、方向键选选项、**Tab 回看**、Esc 菜单；
  烬火地牢——WASD 走、**Space/Z 攻击**、**Enter/X 拾取换装**、Esc 回城、滚轮上怪潮；
  星痕同行——WASD 带队、**Space/Z 攻击**、**Enter/X 对话/推进/选分支**、Esc 关对话、Tab 回看；
  晴坪农场——WASD 走、**Space/Z 农具（开垦/播种/浇水/收获）**、**Enter/X 售卖/买种/敲矿**、Esc 入睡；
  铁巷拳影——WASD 走位换 lane、**Space/Z 3 段连段**、**Enter/X 前冲**、Esc 长按防御。手柄同义
  （A 确认/跳、十字键与左摇杆移动）。`play --map` 可看完整映射。
- **`play` 从 exe 旁挂资产**（textures/ + fonts/ 随构建复制到 bin）——任意工作目录、
  双击、快捷方式都能出画面。工具动词（run --shot 等）沿用引擎惯例：从**工作目录**挂资产，
  截图时请在项目目录（或 bin 目录）下执行。
- `play` 支持 `--seed` / `--ticks`（限时试玩）/ `--record out\x.replay.json`（录成回放）/
  `--headless --json`（无窗冒烟，出 `finalHash`）。

其余动词与 `niantu` CLI 完全一致（游戏 exe = 完整命令面）：

```powershell
# 无头跑 + 截图（在项目目录或 bin 目录下跑，fonts/ 就近加载）
Platformer\bin\Debug\net10.0\Platformer.exe run --ticks 600 --seed 0 --shot out\p.png --shot-scale 3 --json
Vn\bin\Debug\net10.0\Vn.exe run --ticks 300 --seed 0 --shot out\vn.png --shot-scale 3 --json

# 题库判分 / 回放校验 / 能力面 / 无头截图面 / 观察
Platformer\bin\Debug\net10.0\Platformer.exe eval tasks --answers tasks\answers.sample.json --json
Vn\bin\Debug\net10.0\Vn.exe describe --json

# 调试服务（stdio JSON-RPC，debug/start → continue → query）
Vn\bin\Debug\net10.0\Vn.exe debug-server

# 游戏自检（动作映射 + VN 字库）
Platformer\bin\Debug\net10.0\Platformer.exe selftest
```

## 验收线（2026-12-26，`verify.ps1` 132/132 全绿，验收线 6/6 → v3.0.0）

- **构建**：六个项目对引擎全仓引用重建 0 警告 0 错误——外部 API 面（注册 + Core/Std2D/Content +
  CodeGen + 宿主入口）由真实游戏全链跑通，缺陷为 0。
- **确定性（冻结基线回归锁）**：每个 case 的 `finalHash` 与冻结值逐字节相等；其中四个基线与引擎侧
  原 C# 测试原值**逐字节相同**（平台跳跃 idle 600/seed0 `49f628000f397cde`、速通 500/seed0
  `3b68128dd65bc276`；星夜灯塔 idle 300/seed0 `d68d2746eacf0c90`、速通 500/seed0
  `a35d8d8f94f7bf72`）——真搬迁零漂移的证明。冻结表自带陈旧项检测。
- **题库**：eval 子集 5/5（平台跳跃）+ 6/6（星夜灯塔，含新题 `behavior-vn-stargaze-route`
  观星路线 →「流星」结局 + 双存档点 + 回看环顺序）。
- **自检**：`selftest` 双绿——动作映射覆盖 declared actions；贴图覆盖每个 `TextureRef`
  （0 缺）；VN 字库覆盖每个可显示字符（0 缺字）。
- **题库与自检（M14 `Arpg/` / M15 `Party/` 各 6 题）**：ARPG eval 6/6（闭环 / #5 投影 / #1 跨图 /
  #2 规模 / 回放），selftest 动作映射 8/8 + 词缀表 + 投影槽；冻结 idle 600/seed0 `3e5d42efac200e00`、
  闭环 200/seed0 `0f9b374a00f44ea0`、idle 200/seed42 `59c62c589ff924db`。队伍 RPG eval 6/6
  （问答 / 叙事闭环 / #4 打字机回看 / #3 条件分支 / 队形冻结 / 回放），selftest 动作映射 8/8 +
  对话表 5 节点 + 队形；冻结 idle 600/seed0 `3dc6c9ffc74fa4a6`、闭环 370/seed0 `7fed6183a342774f`、
  idle 200/seed42 `4221107ffe800378`。#3/#4 层 2 评估结论见 [Party/README.md](Party/README.md)。
- **M16 `LifeSim/`**：eval 6/6（问答 / 耕种闭环+合同线 / 三图状态保留 / 作物阶段+SimRng /
  日循环 / 回放），selftest 动作映射 7/7 + 三图 + 地块/矿石/门/商店；冻结 idle 600/seed0
  `42cb3fd0cf05bf42`、闭环 545/seed0 `bab2090a6260e6b9`、idle 200/seed42 `9da8cb94b026697c`。
  #1 第三用户对账结论见 [LifeSim/README.md](LifeSim/README.md)。
- **M17 `Brawler/`**：eval 6/6（问答 / 三波清版闭环 + 合同线 / 连段与 hitstop 冻结 /
  YSort 前后 lane 遮挡 ×2 / 回放），selftest 动作映射 7/7 + 街道/lane/道具/规则/调度序；
  冻结 idle 600/seed0 `584f40e461f8d4ea`、清版 365/seed0 `0066ecece97280bb`、
  idle 200/seed42 `92d5463ec2c03637`；`frame-budget` 实测 1.59ms。② 底座实证无新缺口
  （`requirements-breakdown.md` §4 浅表判决「底座全备、无 ❗」印证）。
- **回放**：`hashMatches` × 6；**debug 主线**：`debug/start → continue → query` × 6
  （continue 哈希与 `run` 及冻结基线一致）；**play 冒烟**：`play --headless` × 6——
  实机窗口宿主与无头 `run` 同哈希（同哈希合同延伸到真机窗口）。

## 引擎侧对应变化（第 4 件事）

引擎仓库 `src/Niantu.Games/{Platformer,VisualNovel}` 已删，`Builtins.Games` 只剩
demo / Breakout / Sokoban；两游戏的 eval 题（10 道）随游戏迁出（本目录题库即真身）。
引擎侧 C# 行为测试（`PlatformerSolve` / `VnSolve`）由本验收线承接：行为断言进题库，
确定性断言进冻结基线，字库/可玩性进 selftest。

## 如何验收

```
dotnet build ..\..\Niantu.slnx                       # 引擎全仓（solution 外游戏不入）
dotnet build Platformer\Platformer.csproj             # 六个游戏
dotnet build Vn\Vn.csproj
dotnet build Arpg\Arpg.csproj
dotnet build Party\Party.csproj
dotnet build LifeSim\LifeSim.csproj
dotnet build Brawler\Brawler.csproj
powershell -File verify.ps1                           # 132 项检查，退出码 0 = 全绿
```
