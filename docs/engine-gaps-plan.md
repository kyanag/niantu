# 引擎缺口实施计划（④ 多层瓦片 + ⑤ 确定性 A*）

> 状态：**全部完成**（2026-12-24，六切片同日收口）——④（§3 切片 1-4）、⑤（§4 切片 5-6）。
> 全家桶 0.1.0 → **0.2.0**（additive 面）；快照格式 v1 / 回放格式 v1 不变，`TilemapData`
> canonical JSON 逐字节不动，`behavior-hash-lock.json` 不动。范围 = [scope.md](scope.md)
> 附录「共性缺口汇总」第 4、5 条：**多层瓦片合成 + 逐瓦片碰撞语义**、**确定性 A\* 寻路**。
> 验收口径：引擎测试 + docs 用法示例（功能级口径）；真实游戏实证留给下一类小样（①②④⑥ 会用到）。

## 0. 为什么是这两个

scope.md「排期含义」：中文文本 / UI 原语 / y-sort 补齐后，"再补 ④多层瓦片 ⑤寻路（解锁俯视模拟/ARPG
完整体验）；⑥⑦⑧ 按需跟进"。④⑤ 各影响 3/6 类目标游戏（生活模拟、清版、剧情 RPG、ARPG 的共同
前置），且互不依赖——寻路只吃"哪些格子可走"，正好由 ④ 的逐层碰撞合成提供。

## 1. 已定决策

| 决策 | 内容 | 理由 |
| --- | --- | --- |
| 多 tileset 范围 | **方案 A：一层一 tileset**（层 = 网格 + 自己的图集）；一个 TMX 里允许声明多个 tileset，但**每层的格子必须来自同一个 tileset**，混刷导入报错提示拆层（自动拆层留作后补）（2026-12-24 与用户确认） | Tiled 常规画法即"一层一素材"；引擎侧格子保持 byte「local id + 1」语义零改动，图集查找保持 O(1)；B（格子级 tileset 引用）等真有混层刚需再上 |
| 多层数据形态 | **新增 `TilemapLayers` 资源类型**（多层 byte 网格 + 逐层碰撞开关 + 自己的 codec），`TilemapData` 单层语义与 canonical JSON **逐字节不动** | 快照格式 v1 冻结面零波及（新资源 codec 是增量）；旧游戏哈希基线不变；`behavior-hash-lock.json` 不动 |
| 碰撞语义 | 复合可碰撞 = 碰撞开启层的逐格 OR；`Collision.AabbTilemap` 增 `TilemapLayers` 重载，最小推出语义与单层完全一致 | "非 0 即实心"升级为"逐层碰撞开关"；1 层栈可完全复现单层行为 |
| 寻路形态 | Std2D 纯函数 `GridPathfinder`：整数网格 A*，4/8 连通（8 向禁拐角切割），整数代价 10/14，平局裁决全确定（f → h → y → x → 入队序），可选展开预算 | 无状态纯函数：同网格 → 同路径，天然进确定性合同；整数运算零浮点（与"模拟面无超越函数"纪律一致） |
| 快照纪律 | `TilemapLayers` 是快照资源（地图破坏/门等可变状态进快照，与 `TilemapData` 同语义）；寻路纯函数无状态、不进快照 | 确定性合同自动覆盖两者 |
| Tiled 面 | `TiledMap` 从"一图一 tileset"扩为 tileset 列表（按 firstgid 区间映射）；`Tileset` 保留为「第一个 tileset」兼容旧用法；导出面仍是 byte[] + tileset 归属（Assets 不引 Std2D 的层界纪律不动） | 解析器认多 tileset 是为了校验"一层一素材"；组装 `TilemapLayers` 归调用方 |
| 版本 | 全家桶 0.1.0 → **0.2.0**（additive 新增面 + `TiledMap` 小幅扩面）；快照格式 v1 / 回放格式 v1 **不变** | SemVer 0.x 演进实操；`GameScaffold.PackageVersion` 与 `Directory.Build.props` 联动，脚手架自动跟 |
| 验收形态 | 引擎测试 + docs 用法示例；真实游戏实证留给下一类小样 | 缺口表是功能级口径；小样验收口径见 scope.md「验收记录」 |

## 2. 不变式（任何切片不得破坏）

确定性合同（同 build + 同 seed/输入 → 同快照/哈希）、`tasks/behavior-hash-lock.json`、快照格式 v1、
回放格式 v1、渲染零入哈希、`TilemapData`/`TilemapCodec` 既有公开面（含 canonical JSON）。
既有内置游戏（Demo / Breakout / Sokoban）与外部两个小样的冻结哈希逐字节不变。

## 3. 切片拆解（缺口 ④：多层瓦片）

每个切片独立交付：构建全绿、测试全绿、`behavior-hash-lock.json` 不动。

### 切片 1：TilemapLayers 资源 + 复合碰撞

- **改什么**：Std2D 新增 `TilemapLayers`（Width/Height/TileSize + N 层 `TilemapData` + 逐层
  `Collision` 开关）与 `TilemapLayersCodec`（规范 JSON：`Width/Height/TileSize/Layers:[{Tiles,Collision}]`，
  键序固定）；查询/突变 API（`TileAt/SetTile(layer,x,y)`、`SolidAt(x,y)` 复合、`SolidAtWorld`、
  `SetCollision/UsesCollision(layer)`、`Layer(layer)` 取层）。`Collision.AabbTilemap` 增
  `TilemapLayers` 重载（只对碰撞开启层求最小推出）。
- **验收**：`TilemapLayersRules` 测试：构造校验、逐层读写、复合 `SolidAt`、碰撞开关改变复合结果、
  codec 规范 JSON + roundtrip、快照资源往返（`DeclareResource` + `ImportState`）、单层栈与
  `TilemapData` 行为逐项一致、`AabbTilemap` 复合最小推出（含"关掉碰撞层即穿过"）。
- **完成定义**：多层地图的模拟状态有确定的快照形态，碰撞合成语义有测试锁。

### 切片 2：多层渲染合成

- **改什么**：`FrameExtractor.Extract` 增多层入口：`TilemapRenderLayer[]`（网格 + 图集 +
  orientations + 颜色 + 渲染层），逐层按序提交、相机剔除与单层同语义、命名 `tile.<L>.<X>.<Y>`
  （单层旧命名 `tile.X.Y` 不动）；缺图集纯色回退沿用。旧单层入口保留，内部走同一提取路径。
- **验收**：多层提取测试：层序（后层盖前层 / 渲染层参数）、每层图集源矩形正确、命名、相机剔除
  只画可见格、缺图集纯色回退、单层路径回归不变。
- **完成定义**：一张多层地图一帧画完，每层各自的图集/颜色/层序有测试锁。

### 切片 3：Tiled 多层导入

- **改什么**：`TiledMap.Parse` 认多个 `<tileset>`（firstgid 区间映射）；层纯度校验：某层格子混用
  多 tileset 时 `ToTileBytes`/`ToTileLayers` 抛 `InvalidDataException`，信息含层名 + 两个 tileset
  名 + "拆层"指引；`ToTileLayers()` 导出全部层（`Name/Values/Tileset`）；`BuildAtlas`/
  `ToTileOrientations` 按层归属 tileset 出图集；`Tileset` 保留为第一个 tileset。
- **验收**：多层 TMX fixture（csv + base64 混编码、多 tileset、对象层）导入测试：层序、逐层字节、
  每层 tileset 归属、图集按层取几何、混刷报错信息可执行；旧单 tileset 用法回归不变。
- **完成定义**：Tiled 画的多层地图（一层一素材）一条导入链进 `TilemapLayers` + 每层图集。

### 切片 4：docs 示例 + 销账（④）

- **改什么**：README / design.md 补多层瓦片用法示例（游戏侧组装 `TilemapLayers` + 分层渲染的
  最小代码）；scope.md 缺口表第 4 条销账、design.md §8 记录；compatibility.md 注明新资源 codec
  为增量、快照格式 v1 不变。
- **完成定义**：④ 在 scope.md 缺口表销账，示例与测试同源可抄。

## 4. 切片拆解（缺口 ⑤：确定性 A*）

### 切片 5：GridPathfinder

- **改什么**：Std2D `GridPathfinder.FindPath`：bool 网格 / `TilemapLayers` 复合（碰撞开启层即墙）
  两个入口；4/8 邻接（8 向禁拐角切割：对角两侧正交都可走才可斜穿）；整数代价 10/14；启发式
  Manhattan（4 向）/ Octile（8 向）；平局裁决 f → h → y → x → 入队序（全确定）；路径含起终点；
  起点/终点不可走或无路 → false 且清空路径；`MaxExpansions` 可选预算（超限 false，防大图跑飞）。
- **验收**：寻路测试：直线、绕障最优、无路、起/终点不可走、8 向禁拐角（贴墙不斜穿）、
  同网格重复调用同路径（确定性）、平局稳定（对称迷宫走固定一边）、预算超限语义、
  与 `TilemapLayers` 碰撞合成一致（关掉碰撞层后路线变短）。
- **完成定义**：NPC 寻路有确定性标准件，"同地图同起终点 → 同路径"是合同。

### 切片 6：docs 示例 + 销账（⑤）

- **改什么**：README / design.md 补寻路用法示例（网格 + 路径跟随的最小系统）；scope.md 缺口表
  第 5 条销账 + 「排期含义」更新；design.md §9 补决策记录（一层一 tileset 判决 + 寻路合同）。
- **完成定义**：⑤ 销账；④⑤ 后 scope.md 总体判断更新（缺口收敛到 ⑦⑧）。

## 5. 顺序

**1 → 2 → 3 → 4 → 5 → 6**。⑤ 只依赖 1 的复合碰撞（可与 2/3 并行），但按 ④ → ⑤ 收口便于
scope.md 整线销账。每切片收口即提交，记录回本页（实施备注，风格同 migration-plan.md）。

## 6. 实施记录

（切片完成后逐条补记）

- **切片 1（2026-12-24）**：`TilemapLayers` + `TilemapLayersCodec` 落 Std2D（规范 JSON
  `{"Width","Height","TileSize","Layers":[{"Tiles","Collision"}]}`，键序固定）；`Collision.AabbTilemap`
  加栈重载——推出值对**碰撞开启层的并集**求最小推出（max-of-max 等价并集），单层行为逐项对拍；
  测试 `TilemapLayersRules`：构造校验、逐层读写、复合 `SolidAt`、碰撞开关、codec 规范 JSON + roundtrip、
  快照资源往返、拷贝构造（不别名 + 形状/旗标校验）、单层栈与 `TilemapData` 碰撞逐项一致、
  `AabbTilemap` 复合推出（平局走 X）。83/83 全绿，`behavior-hash-lock.json` 不动。
- **切片 2（2026-12-24）**：`TilemapRenderLayer`（网格 + 图集 + orientations + 颜色 + 渲染层，纯呈现
  不进快照）+ `FrameExtractor.Extract` 多层重载（必填 `tileLayers` 参数位避免与单层重载歧义）；
  内部统一 `ExtractAll(stacked)`：多层命名 `tile.<L>.<X>.<Y>`、`SortKey = 列表下标`（同 Layer 内
  后层盖前层，YSort 实体按脚底 SortKey 自然穿插），单层历史命名 `tile.X.Y` 与 SortKey 0 不动。
  遮挡剔除与多层的交互如实锁进测试：不透明顶格瓦片剔除同格下层瓦片（像素等价，报 `Occluded`）。
  测试 `TilemapLayerExtraction`：层序/命名/相机逐层剔除/每层图集源矩形/每层 orientations 与颜色/
  缺图集纯色回退/单层回归/空栈。84/84 全绿，`behavior-hash-lock.json` 不动。
- **切片 3（2026-12-24）**：`TiledMap` 从"一图一 tileset"扩为 `Tilesets` 列表（firstgid 区间归属 =
  "gid 落在 firstgid 最大的那个 tileset"）；`Tileset` 保留为第一个 tileset（旧单图用法零迁移）；
  `ToTileLayers()` 导出全部层（`TiledLayerExport{Name,Values,Tileset}`，层序保留；空层绑定第一个
  tileset）；`BuildAtlas(texture, layerName?)` 按层归属 tileset 出图集几何；**层纯度校验**：混刷
  tileset 的层导出时报错（含两个 tileset 名 + "拆层"指引），gid 低于所有 firstgid 也报错；
  Parse 认多 `<tileset>`（inline / 外部 .tsx 皆可），firstgid 重复拒绝。旧断言"多 tileset 拒绝"
  随新语义改为"firstgid 重复拒绝"。测试 `TiledMultiTilesetLayers`：双 tileset 层归属/逐层字节/
  空层绑定/每层图集几何/混刷报错信息含两素材名与修法/干净层不受牵连。85/85 全绿，
  `behavior-hash-lock.json` 不动。
- **切片 4（2026-12-24）**：docs 收口 ④——README（多层瓦片最小接线示例：Tiled 导入 →
  `TilemapLayers` 资源 → `AabbTilemap` 复合碰撞 → `TilemapRenderLayer` 分层渲染；库表与
  「已知限制」同步）；scope.md 生活模拟「多层瓦片」行 ✅ + 缺口表第 4 条销账；design.md §8.3
  记录；compatibility.md §2 补「资源值是增量面」（新 codec 不动 v1 信封与既有字节，
  锚点 `TilemapRules`/`TilemapLayersRules`）。
- **切片 5（2026-12-24）**：`GridPathfinder` + `GridPathOptions(AllowDiagonal, MaxExpansions)` 落
  Std2D——整数 A*（直行 10 / 斜行 14，Manhattan / Octile 启发式，全程零浮点，不踩 math-contract
  禁令）；开放集优先级 `PathPriority` 全序（f → h → y → x → 入队序），平局裁决与堆实现无关；
  8 向禁拐角（对角两侧正交必须可走）；路径含起终点，起终点不可走 / 无路 / 超预算 → false 且
  清空列表；bool 网格与 `TilemapLayers` 复合（= 碰撞开启层的可走掩码）两个入口。测试
  `GridPathfinding`：直线/绕障最优（8 步 9 点）/重复调用逐点一致/对称迷宫平局固定走左上
  （期望路径逐点断言）/无路清列表/不可走与越界端点/尺寸校验/8 向斜跳与禁拐角/Octile 最优/
  预算超限与够用/栈复合开关碰撞层路线变直。86/86 全绿，`behavior-hash-lock.json` 不动。
- **切片 6（2026-12-24）**：docs 收口 ⑤ + 版本收口——README（寻路最小示例：`FindPath` 栈/
  `bool[]` 两入口 + 路径跟随一句；库表加 `GridPathfinder`）；scope.md 缺口表第 5 条销账 +
  ARPG「寻路」行 ✅ + 生活模拟「NPC 对话与日程」底座已齐 + 总体判断/排期含义更新
  （缺口收敛到 ⑦，⑥⑧ 按需）；design.md §8.3 ⑤ 完成 + §9 第 17/18 条决策记录（一层一 tileset、
  寻路平局全序）；全家桶 `Version` 0.1.0 → **0.2.0**（SemVer 0.x additive，脚手架
  `PackageVersion` 随程序集自动跟；快照/回放格式 v1 不动）。测试 86/86 全绿。
  附带修正：脚手架测试曾硬编码断言 `Version="0.1.0"`，改为按引擎程序集版本取值
  （与 `GameScaffold.PackageVersion` 同式）——版本演进不再白改断言。
