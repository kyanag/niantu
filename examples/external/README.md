# examples/external — 仓库外游戏形态示例

`migration-plan.md` 切片 5 的正式外部验收项目：**独立 exe、不进 `Niantu.slnx`**，
按引擎仓库外游戏作者的形态构建（引合约层写游戏、游戏方拥有 `main()`）。它同时是
CI 的一步独立构建验证（`.github/workflows/ci.yml`：`External game example`）。

## 它示范什么

- **只引合约层写游戏**：`Game.cs` 对 `Niantu.GameApi`（`IGame`）+ `Niantu.Core` +
  `Niantu.Std2D` 编程，完全不需要认识内置游戏目录；`[Component]` 属性由
  `Niantu.CodeGen`（Analyzer 引用）生成 codec 到 `Niantu.Generated`。
- **游戏方拥有 `main()`**：`Program.cs` 显式注册自己的 `IGame` 给宿主入口——
  `CliHost.Run(args, game)` 拿全命令面，`debug-server` 子命令转 `DebugHost.Run`
  （JSON-RPC / stdio，MCP 21 工具面与 `niantu-debug` 一致）。
- **"做 / 修 / 查"全线可用**：`run`/`replay`/`describe`/`eval` 与
  `debug/start → continue → why-died → crash-bundle → replay` 在本 exe 上全部走通。

## 用法

```powershell
dotnet build examples\external\ExternalGame.csproj

# 做：跑 130 tick（tick 120 会死，留下 contact→damage→died 因果链）
dotnet run --project examples\external\ExternalGame.csproj --no-build -- run --ticks 130 --seed 42 --json

# 查：调试服务（stdio JSON-RPC；方法名 debug/*，MCP 侧 tools/list 21 工具）
dotnet run --project examples\external\ExternalGame.csproj --no-build -- debug-server

# 判分：tasks/behavior-external-game.json 即本示例的回归锁
dotnet run --project examples\external\ExternalGame.csproj --no-build -- eval examples\external\tasks
```

## 回归锁

`tasks/behavior-external-game.json` 用 `final-hash`（seed 42 / tick 130 =
`9a1d1a804f8ae96a`）+ `event-chain` + `events` 三检锁住确定性合同与死亡链语义；
CI 每次构建本项目后跑这份判分，哈希或事件语义漂移会直接红。

## 结构

| 文件 | 说明 |
| --- | --- |
| `Game.cs` | `MinimalGame : IGame`（id `example.minimal`）+ `Dot` 组件 + 两个系统（计数 / tick 120 死亡链） |
| `Program.cs` | 游戏自己的 `main()`：CLI 全命令面 + `debug-server` 子命令 |
| `ExternalGame.csproj` | 游戏作者视角的引用形态（合约层 + 宿主入口 + CodeGen Analyzer） |
| `tasks/behavior-external-game.json` | 回归锁（也是 `"game":"example.minimal"` 任务在外部 exe 判分的样例） |

背景与决策见 [docs/migration-plan.md](../../docs/migration-plan.md) 与
[docs/design.md](../../docs/design.md) §8.2。
