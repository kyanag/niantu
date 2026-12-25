# examples/map-switch —— 多图世界约定验证（差距表 #1 的 spike）

> 一句话：验证"一个 World 装多张地图、各图状态跨切换保留"的游戏侧约定——**不做小样撞缺口**，
> 这是 [docs/requirements-breakdown.md](../../docs/requirements-breakdown.md) 差距表 #1 的验证工程。
> 结论（2026-12-25）：**游戏侧方案成立，#1 销账**；顺带逮住并修复一个引擎碰撞缺陷（见下）。

## 验证对象

农场（farm）+ 矿洞（mine）两张 `TilemapLayers` 地图共存于一个 `World`：
玩家走门切换地图、翻土改瓦片、敲碎矿石；作物与怪物巡逻**在另一张图时照常 tick**。

## 约定（现行 API 下的多图写法）

1. **map-local 坐标空间**：每张图都在 (0,0) 起的自己的坐标空间里，**不做世界偏移分区**——
   `TilemapData` 网格锚定世界原点（`FrameExtractor.ExtractTiles` 按 `tileX * tileSize - camera.X`
   算屏坐标），相机平移会把瓦片一起带走，空间分区对瓦片不成立；
2. **`MapId` 组件区分**：每个实体带 `MapId`；所有触碰实体的系统按当前图过滤（`door.switch`/
   `player.act`），防同坐标下打到隐形的另一图实体（漏碰）；
3. **`map.visibility` 可见性同步**（调度序最后）：`Sprite.Visible = MapId == 当前图`，
   换图当 tick 生效；`why-not-visible` 对他图实体报 `Invisible`、`what-at` 永不命中（漏画）；
4. **换图 = 换渲染层 + 传送**：`ExtractFrame` 只提交当前图的瓦片层；换图 = 翻 `map` 资源 +
   玩家传送到目标图入口（避开门口防乒乓）+ `map.entered` 事件；
5. **各图状态持续模拟**：`crop.grow`/`monster.patrol` 不过滤（状态保留 = 全程 tick + 全程进快照）。

图内滚动不受影响：单图内相机平移一切照常（瓦片与实体同系平移）。

## 发现（spike 的真正产出）

1. **瓦片网格无世界偏移**——需求拆解表假设的"空间分区多图"对瓦片不成立，约定改为
   map-local + MapId（上面 1–4）。若日后两类型以上游戏嫌过滤/同步样板烦，再按
   layering.md 第二用户规则评估 `Niantu.Std2D` 便利件（如 `TilemapRenderLayer` 偏移）。
2. **引擎缺陷（已修复）**：`TilemapData.OverlappingTiles` 用 `1e-6f` 做边缘排他，float32 在
   坐标 ≥ ~64 时 ULP 已大于该 epsilon（`176f - 1e-6f` 舍回 `176f`），**贴边被误判为碰撞**——
   自由移动在墙前"莫名提前停 4px"。修复为精确边界算术（`ceil(Right / tileSize) - 1`），
   与 `AabbAabb` 的半开区间语义严格一致；回归断言在 `tests/Niantu.Tests` 的
   `collision: overlap tests and minimal push vectors`。

## 回归线（`tasks/`，CI 守门）

| 任务 | 锁什么 |
| --- | --- |
| `behavior-mapswitch-roundtrip` | 跨图往返（farm→mine→farm + 翻土）：固定哈希 `32c4034320445ffe`；作物全程生长 130、翻土瓦片 `tile.2.16.5` 保留、`map.entered` 恰 2；sign/player/瓦片像素归属 + 他图 `Invisible` |
| `behavior-mapswitch-mine` | 单程进矿洞（敲碎 rock1 + 撞墙柱）：固定哈希 `e203531e0df4f344`；rock1/rock2 就近判定、作物离图仍生长；矿洞瓦片/墙柱/玩家像素归属 + 他图 `Invisible` |
| `replay-mapswitch` | 含切换序列的回放逐检查点同哈希（`fixtures/roundtrip.replay.json`，每 30 tick 一检查点） |

```powershell
dotnet build examples\map-switch\MapSwitch.csproj
dotnet examples\map-switch\bin\Debug\net10.0\MapSwitch.dll eval examples\map-switch\tasks --json
```

同一 exe 是完整 `niantu` CLI 面（`run`/`replay`/`describe`/`eval` + `debug-server`），
`run --shot out.png --what-at X,Y --why-not-visible <名>` 可直接看图问像素。
