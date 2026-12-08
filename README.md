# OTOffset

量一张 TJA 谱面的 `OFFSET` 离音频差多少。给它整首歌的 PCM 和谱面的音符时刻，它回答「音符应该整体再晚／早多少毫秒」，以及这个数可不可信。

原理与 [TeamMajdata/MajOffset](https://github.com/TeamMajdata/MajOffset)（Simai 谱面）相同，按太鼓谱面重写：

```
score(Δ) = 所有音符处「起音强度曲线」的平均值，音符时刻 + Δ
```

在 ±（音符间隔中位数 ÷ 2，夹在 50～100 ms）内每 1 ms 试一个 Δ，最高分就是答案。BPM 完全不读：音符已经写明了每一击该在哪，唯一的未知数是整体平移；BPM 或 `#BPMCHANGE`、`#DELAY` 写错会让音符对不上任何单一平移，于是报 `Unreliable`，而不是硬给一个数。原理详解见 [Documentation~/HowItWorks.md](Documentation~/HowItWorks.md)。

## 来源与许可

OTOffset 参考 TeamMajdata/MajOffset（© Team Majdata，GPL-3.0）编写。没有拷贝它的代码，但不是净室实现：作者写之前读过它的全部源码，以下内容来自它——

- 算法设计：16 kHz 单声道、16 ms Hann 窗 4 ms 跳步的频谱通量起音曲线，在音符间隔中位数一半的半径内逐毫秒给整体平移打分，抛物线细化；
- 可信度的指标与阈值：对比度（1.10／1.25）、散射（1.4826 × MAD，20／8 ms）、四段漂移（25／12 ms）、对手得分 95 %，以及 High／Medium／Unreliable 三级；
- 结果对象的组织（偏移、对比度、散射、漂移、半径、贴边、候选、可信度）；
- `Documentation~/HowItWorks.md` 的章节结构。

因此本项目与 MajOffset 一样以 **GPL-3.0-only** 发布（见 `LICENSE`）。

## 与 MajOffset 的不同

- **一首歌只算一次起音曲线**（`OnsetEnvelope`），每个难度、或全部难度合起来，都拿它来量。TJA 的 `OFFSET` 是整首歌共用的头部，所以默认把所有难度的音符放在一起量（`TjaNoteTimes.OfSong`），比单个难度更稳。
- **对数压缩**的频谱通量：轻的段落的起音和响的段落几乎一样算数，不让最响的那一分钟决定答案。
- **三次插值**读曲线；MajOffset 的线性插值会让分数在 4 ms 帧格上变成折线，音符相位一致时会偏约 1 ms。
- **检测器延迟按理想脉冲标定**：`OffsetAnalyzer.DetectorLatencyMs = −2.7 ms`，是检测方法对一个理想起音的响应，在噪声（到 0 dB 信噪比）、铺底、干扰鼓点、混响、低通、Vorbis 下都不变。起音越慢读数越晚（底鼓 −2.6、太鼓 ka −1.1、don 0.0、3 ms 斜坡 +1.2、6 ms 斜坡 +2.5 ms），这是被量的声音的性质，不是系统误差。ESE 的原始读数中位正好是 −2.7 ms，所以另一项 `OffsetOptions.MusicCalibrationMs` 默认为 0，留作对照别的参照谱面时用。
- **几乎同分时取离 0 最近的平移**：稀疏的难度（Easy 全是四分）平移一个八分也一样整齐，作者的偏差通常很小，所以取小的，另一个作为对手报出来（结果降为 `Medium`）。
- 四段漂移以 Δ 为中心各自扫描（MajOffset 以 0 为中心，Δ 较大时漂移会被截断）；可信度阈值真正读 `OffsetOptions`。

## 用法

```csharp
using OurTaiko.Offset;

// pcm：16 kHz 单声道 float（BASS 的 mixer 或 ffmpeg 在解码时重采样）
var envelope = OnsetEnvelope.Build(pcm);
// 音符的音频时刻（ChartNote.Time，OFFSET 已计入），全部难度合在一起
var result = OffsetAnalyzer.Measure(envelope, TjaNoteTimes.OfSong(tjaText));

Console.WriteLine(result);                       // Δ=-4.2 ms High contrast=1.71 scatter=1.9 drift=0.7 ...
double fixedOffset = result.TjaOffset(info.Offset); // 应写回的 OFFSET
```

| 成员 | 含义 |
|---|---|
| `DeltaMs` | 音符应整体移动的毫秒数（正 = 更晚）；`OFFSET` 应减去它，`TjaOffset(current)` 直接给出新值 |
| `Confidence` | `High`、`Medium`、`Unreliable`；`Reason` 写明不是 High 的原因 |
| `Contrast` | 最高分 ÷ 中位分；< 1.10 说明没有哪个平移突出 |
| `ScatterMs` | 每个音符到最近起音距离的稳健离散（1.4826 × MAD）；> 20 ms 说明音符对不上同一个平移 |
| `DriftMs` | 前后四段各自量出的 Δ 相差多少；> 25 ms 说明谱面前后矛盾（BPM 或变速位置错） |
| `WindowMs`、`BeyondWindow` | 搜索半径；最优值贴在边上说明真实偏差可能更大 |
| `Candidates` | 得分较高的几个平移，第一个是答案 |

## 命令行

```bash
cd dotnet~ && dotnet build otoffset -c Release
dotnet otoffset/bin/Release/net10.0/otoffset.dll song.tja [--audio song.ogg] [--per-course]
```

音频默认取 TJA 的 `WAVE`，用 ffmpeg 解码。游戏用 BASS 解码；没有无缝信息的 MP3 两者可能差一个解码器延迟，所以游戏内的测量应走 BASS。

## 实测（2026-12-07）

**ESE（3063 个 TJA，全是 ogg）**，8 路并行约 4 分钟。最终默认值（延迟 −2.7 ms、半径上限 100 ms）下：High 2307、Medium 587、Unreliable 95，High 的 Δ 中位 −0.1 ms，|Δ| > 50 ms 0 首。以下是校正之前的观察：

- 2989 首量出结果（74 个是 `COURSE:Dan`／`Tower` 或同一难度写了两次，解析器不收）：High 77 %、Medium 20 %、Unreliable 3 %（古典 27 %：现场录音、速度不固定）；
- 只扣 −1.0 ms（旧的噪声爆发标定）时，High 的 Δ 中位 −1.8 ms，各分类 −1.1～−2.2 ms，南梦宫原创 −1.6 ms，即原始读数 −2.7 ms，与脉冲响应一致。官方 ★10 谱面（Emma、Marteau en fer 等）现在读 0；
- |Δ| > 20 ms 的 32 首里，多数各难度一致到 1 ms 以内（Subtitle +48、Shin Garyoutensei −29 等），像是谱面或音频本身的偏差；
- 搜索半径上限 200 ms 时稀疏难度会整拍跳到约 ±190 ms；上限 100 ms 时整首合量无一变差、3 首跳拍回到 0 附近，所以默认上限是 100 ms（`OffsetOptions.MaxWindowMs`）。

**合成基准（2026-12-07）**：15 种波形 × 11 种干扰 × 3 种子共 495 条音轨，44.1 kHz 精确放置后重采样。OTOffset 原始读数只随起音形状变化（见上），干扰的影响约 ±1 ms；MajOffset 同样随波形变化（−2.0～+7.0 ms，中位 +2.4，平均比 OTOffset 晚 3.6 ms），并在「底鼓 + 全部干扰」下报出 +90 ms 的 High，OTOffset 判为 Unreliable。

**游戏缓存的 18 首 Fanmade 谱面 + 1 首本地谱面**：每首约 0.4 秒（含 ffmpeg 解码），1 首 `Unreliable`（漂移 48.8 ms）。

## 目录

```
package.json                 UPM 包清单（org.ourtaiko.otoffset）
Runtime/                     纯 C#，无引擎引用：OnsetEnvelope、OffsetAnalyzer、OffsetResult、Fft
Runtime/Tja/                 TjaNoteTimes：从 TJAParser 的谱面取音符时刻（程序集 OurTaiko.Offset.Tja，引用 OurTaiko.TjaParser）
Documentation~/HowItWorks.md 原理（中文，写给不熟悉信号处理的读者）
dotnet~/                     dotnet 工程：库、测试（合成鼓点）、命令行 otoffset；TJAParser 取同级目录 ../TJAParser
```

测试：`cd dotnet~ && dotnet test OurTaiko.Offset.Tests`。
