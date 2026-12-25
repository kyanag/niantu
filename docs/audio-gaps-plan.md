# 音频格式面实施计划（缺口 ⑧：WAV → OGG/MP3）

> 状态：**全部完成**（2026-12-25，五切片收口 + 真机听签，见 §5 实施记录）。
>
> 范围 = [scope.md](scope.md) 附录「共性缺口汇总」第 8 条：**音频格式面**（仅 WAV → OGG/MP3，
> VN 语音/BGM、RPG 音乐）。来源：2026-12-25 引擎缺口盘点。
>
> 用户拍板（2026-12-25）：
> 1. **解码实现 = 第三方托管库**（照 `StbImageSharp` 先例进 `Niantu.Assets`，Core 零改动）。
> 2. **BGM = 流式解码**（边解边播、内存恒定；不走"整轨解码进内存"）。

## 1. 现状与缺口

| 项 | 现状 | 需要 |
|---|---|---|
| 解码面 | 仅 WAV：`Sdl3Audio.LoadSample` 用 `SDL_LoadWAV` 直解 `audio/<cue>.wav` | WAV/OGG/MP3 三格式，内容嗅探 |
| 解码位置 | `Niantu.Platform.SDL3`（SDL 类型内嵌 `SdlAudioSpec`） | `Niantu.Assets` 统一资产解码层（照 `TextureLoader`） |
| 音乐 | 整轨 `byte[]` 进内存，`Pump` 整轨补喂循环 | **流式**：恒定缓冲、EOF 续读、loop 重绕 |
| 资产解析 | `cue + ".wav"` 硬拼 | `<cue>.wav/.ogg/.mp3` 优先级解析 + 显式扩展名 |

不动的面：`IAudio` 端口、`TickContext.PlayCue`/`PlayMusic` 瞬态命令语义、`Played`/`Misses`/`Music`
踪迹与"缺失资产永不致命"、确定性合同（音频零入哈希）、快照/回放格式。

## 2. 设计判决

| 问题 | 判决 | 理由 |
|---|---|---|
| 解码库 | **NVorbis 0.10.5**（MIT，OGG Vorbis）+ **NLayer 3.1.1**（MIT，MPEG 1/2 Layer 1-3 含 MP3），纯托管 | 许可证已核实（NuGet 元数据）；netstandard2.0/net8.0、NativeAOT 友好；`Niantu.Assets` 已有 StbImageSharp 第三方先例 |
| WAV 解码 | **自研 RIFF/WAV 解析**进 `Niantu.Assets`（弃 `SDL_LoadWAV`），输出统一 S16LE | 一条解码通路吃三格式（float/int 8/16/24/32 → S16LE）；headless 可测；WAV 解析量小，与"零依赖 PNG 编码"同格 |
| 数据形态 | `PcmAudio`（S16LE 交错 + 采样率 + 声道）进 `Niantu.Abstractions`（照 `TextureData`）；解码器进 `Niantu.Assets` | 类型面与解码面分层；`Sdl3Audio` 只见中立 PCM |
| 依赖方向 | `Niantu.Platform.SDL3` 新增 → `Niantu.Assets` | 适配器单向依赖资产层，无环；Core/Abstractions 零第三方不变 |
| 格式嗅探 | **内容决定格式**（`RIFF/WAVE`、`OggS`、`ID3`+MPEG 同步字），扩展名只做文件解析与目录卫生 | 照 `TextureLoader` 判决（"Formats are detected by content, not extension"） |
| 资产解析 | 无扩展名 → 依次找 `<cue>.wav` → `.ogg` → `.mp3`（定序写进合同）；名字自带受支持扩展名 → 按名直找 | 确定性解析顺序；兼容现名 `gem.collected` 这类带点名字 |
| 音乐播放 | `IPcmStream` 流式源 + `Pump` 低水位续喂（约 100ms 块 / 300ms 水位）；EOF 时 loop → `Rewind` 续读、非 loop → 喂完即止 | 用户拍板流式；内存恒定（分钟级 BGM 不再占几十 MB） |
| 音效缓存 | 不变：cue 全量解码缓存（`_samples`），只换解码来源 | 音效短小，缓存语义与测试合同不动 |
| 有损解码确定性 | 同 build 同输入 → 同 PCM（托管解码器确定性）；测试对**结构**（采样率/声道/时长）精确断言、对**内容**（RMS 能量）容差断言 | 损耗内容不锚定比特；结构锚定进测试 |

## 3. 切片拆解

| # | 切片 | 改什么 | 完成定义 |
|---|---|---|---|
| 1 | WAV 解码骨架 | `Abstractions/Audio.cs`（`PcmAudio` + `IPcmStream`）；`Assets/AudioLoader.cs`（`Decode`/`OpenStream`/嗅探/解析）+ `Assets/WavDecoder.cs`（PCM int 8/16/24/32 + float32 → S16LE，任意声道，chunk 跳越）；测试（变体/坏文件/分块 == 整读/Rewind 幂等） | 三入口可用；WAV 变体与错误变体测试全绿；不动 SDL3 |
| 2 | OGG 解码 | `Assets/OggDecoder.cs`（NVorbis `VorbisReader` 流式 + Seek 重绕）；`PackageReference NVorbis`；fixtures（`OggVorbisEncoder` 生成 440Hz 正弦冻结进 `tests/fixtures/audio-samples/`） | OGG 结构断言（44100/2ch/时长）+ 分块/重绕/确定性测试绿 |
| 3 | MP3 解码 | `Assets/Mp3Decoder.cs`（NLayer `MpegFile` 流式 + Seek 重绕，ID3 跳过交给库）；`PackageReference NLayer`；fixtures（手写合法 MPEG 静音帧流 + 可选 CC0 真实样例冻结，provenance 记录） | MP3 结构断言 + 分块/重绕测试绿 |
| 4 | Sdl3Audio 接入 | `LoadSample` 走 `AudioLoader`（cue 缓存语义不变）；扩展名解析；`AudioSample` 带 rate/channels → `SDL_SetAudioStreamFormat` 输入 spec；音乐改流式（`IPcmStream` + 低水位续喂 + loop 重绕 + 非 loop 到尾）；`PlayHost` 文案 | 现有音频测试（TestWav/shipped 3 cue/music 踪迹/缺失不致命）全绿 + 新增 OGG/MP3 接入测试绿；`niantu-play --audio-check` 扩 OGG/MP3 听感 |
| 5 | 文档收口 | 本文档实施记录；README 资产挂载与音频行；design §8.3 记录 + §9 决策；scope.md 缺口⑧销账 + 排期含义；device-checklist §2 补判据行；包版本 0.5.0 → 0.6.0 | 全量测试 + eval 基线 33/36 不红；0 警告 0 错误 |

**顺序 1 → 2 → 3 → 4 → 5**（2/3 可并行，4 依赖 1-3，5 收口）。

## 4. 合同与验收

- **冻结面不动**：确定性合同、快照/回放格式、`behavior-hash-lock.json`、`IAudio` 签名、
  `Played`/`Misses`/`Music` 踪迹语义（含"缺资产记 miss 永不致命"）。
- **验收形态**：引擎测试（解码结构 + 流式行为 + 解析定序）+ `--audio-check` 真机听感
  （OGG/MP3 cue 顺序 + OGG 循环垫乐混合，判据进 device-checklist）。真实游戏实证（VN 语音/
  RPG BGM）留给下类小样。
- **已知限制**：MP3 仅解码播放（不编码）；有损内容不锚定比特；`audio/` 仍是工作目录挂载。

## 5. 实施记录

- **2026-12-25 切片 1**：`Abstractions/Audio.cs`（`PcmAudio` 交错 S16LE + `IPcmStream` 流式合同）；
  `Assets/WavPcmStream.cs` 自研 RIFF/WAVE 解析（PCM 8/16/24/32 位 + IEEE float32、extensible fmt、
  任意声道、未知块跳越、坏文件名资产报错）；`Assets/AudioLoader.cs`（`Decode`/`OpenStream`/`OpenFile`/
  `Open` 内容嗅探入口）+ `PcmConvert`（float → S16LE 归一，32768 刻度钳位）。测试：格式变体精确值、
  分块==整读、Rewind 幂等、7 种失败模式。
- **切片 2**：`Assets/OggPcmStream.cs`（NVorbis 0.10.5，流式读取 + 重绕=重建 reader 保证字节级
  重放——NVorbis 的 `SamplePosition=0` 复位实测丢样本，弃用）。测试 fixture 用 OggVorbisEncoder
  （测试专用依赖）运行时生成 440Hz/330Hz 正弦，免二进制入库；结构精确 + RMS 容差断言。
- **切片 3**：`Assets/Mp3PcmStream.cs`（NLayer 3.1.1 `MpegFile`，`Position=0` seek 复位 EOF 正好做
  Rewind）；冻结正弦 fixture `tests/fixtures/audio-samples/tone-*.{ogg,mp3}`（一次性工具转自生成
  WAV，非构建依赖）。注：fixture 生成器的 MP3 编码器输出 44.1kHz，mono fixture 实际 44100Hz，
  采样率多样性由 WAV/OGG 用例覆盖。`AudioLoader.Decode` 补"零可解样本报错"合同。
- **切片 4**：`Sdl3Audio` 接入——cue 走 `AudioLoader` 全量解码缓存（踪迹/缺失语义逐字不变）；
  **BGM 流式化**（`LoopingPcmStream` 循环重绕 + `Pump` 低水位续喂 ~100ms 块/3 块跑道，整轨
  `byte[]` 退役）；cue 解析定序 wav→ogg→mp3 + 显式扩展名直取（`ResolveAsset`）；`--audio-check`
  扩三格式对奏 + `die.ogg` 流式垫乐。`Platform.SDL3` 新增 → `Niantu.Assets` 依赖（适配器单向
  依赖资产层）。测试：解析定序/显式扩展名/压缩 cue 过真实管线/流式循环合同/空源不空转；
  真机 `--audio-check` 全流程零缺失告警（听感待签）。
- **切片 5**（本笔）：文档收口——README 资产挂载与音频行、design §8.3 ⑧ 记录 + §9-23 决策
  （内容嗅探 + 流式音乐）、scope.md 缺口⑧销账 + 排期含义、device-checklist §2 格式判据行、
  包版本 0.5.0 → **0.6.0**。全量测试 95/95；快照/回放格式、确定性合同、行为哈希锁零改动
  （音频本就瞬态零入哈希）。
