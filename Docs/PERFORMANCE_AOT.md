# AOT 性能基线、采样与验收

## 1. 文档目的

本文定义阶段 7 Jobs/Burst AOT 性能层的可复现采样流程、预算门禁和证据格式。实现设计与
程序集边界见 [STAGE7_PERFORMANCE.md](STAGE7_PERFORMANCE.md)，本文只负责“如何取得可信数据并据此
验收”。

编辑器基准用于快速发现退化，不能代替 Windows、Android、iOS 或 WebGL 的真实目标采样。没有真实
设备、浏览器、Profiler 原始数据、Profile Analyzer 数据和 Memory Profiler 快照时，目标平台结果
就是“未采样”，不得复制其他平台数字、估算数字或占位数字冒充通过。

## 2. 已锁定工具与官方依据

2026-08-27 依据 Unity 官方 Registry 与官方手册复核以下版本：

| 工具 | 锁定版本 | 官方 Registry 最低 Unity | 官方包 SHA-1 | 用途 |
|---|---:|---:|---|---|
| Burst | `1.8.30` | 由项目锁文件解析 | 以 `packages-lock.json` 为准 | Job AOT 编译与优化 |
| Collections | `6.5.0` | Unity 6.5 内置依赖 | 以 `packages-lock.json` 为准 | Native 容器 |
| Memory Profiler | `1.1.12` | `2022.3` | `485b5ba42ef51b74e0823bf3f28fb0d6e7beb5fa` | 内存快照与对比 |
| Profile Analyzer | `1.4.0` | `2021.3` | `2bb26871883cb458a0c6e6b4ca416e96786f8836` | 多帧统计与数据集比较 |

当前项目版本为 `6000.5.10f1`，满足两个分析包的最低版本要求。依赖入口已固定在
`Packages/manifest.json`；Unity 解析包后，验收还必须确认 `Packages/packages-lock.json` 中解析版本
严格等于上述版本，不能只检查清单声明。

官方来源：

- [Memory Profiler 官方 Registry](https://packages.unity.com/com.unity.memoryprofiler)
- [Memory Profiler 1.1 官方手册](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html)
- [Memory Profiler 快照采集与比较](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/snapshots.html)
- [Profile Analyzer 官方 Registry](https://packages.unity.com/com.unity.performance.profile-analyzer)
- [Profile Analyzer 1.4 官方手册](https://docs.unity3d.com/Packages/com.unity.performance.profile-analyzer@1.4/manual/index.html)
- [Profile Analyzer 1.4 窗口与数据集](https://docs.unity3d.com/Packages/com.unity.performance.profile-analyzer@1.4/manual/profile-analyzer-window.html)
- [Unity 目标平台性能采集](https://docs.unity3d.com/6000.0/Documentation/Manual/profiling-target-device.html)
- [Unity 6 Profiler 二进制日志 API](https://docs.unity3d.com/6000.0/ScriptReference/Profiling.Profiler-enableBinaryLog.html)

Memory Profiler 的 `@1.1` 文档地址是官方 Registry 为 `1.1.12` 返回的文档族地址；文档页面标题可能
显示该文档族最近一次生成时的补丁号。安装版本以 Registry 的 `dist-tags.latest`、清单和锁文件三者
一致为准。

## 3. AOT 性能边界

`JobsBurstPerformanceService`、原生容器、Job struct 和 Burst 编译代码只位于 AOT 程序集。
HotUpdate 只交换普通托管 DTO，不得引用 `Unity.Burst`、`Unity.Jobs`、`Unity.Collections`、
`Unity.Mathematics`、Native 容器或 `JobHandle`。

每次性能验收同时检查：

1. `BurstCompiler.IsEnabled` 为 `true`；
2. Burst Inspector 能找到阶段 7 Job 的已优化目标函数；
3. CPU Timeline 中 Job 位于 Worker Thread，主线程等待区间可解释；
4. 快照哈希与托管参考实现一致；
5. `Shutdown` 或 `Dispose` 后 Persistent Native 所有权回到零；
6. HotUpdate DLL 依赖扫描没有越过 AOT 边界。

Burst Inspector 和 Editor 基准只证明编译与退化门禁。IL2CPP Player 的真实性能仍必须在每个目标平台
独立采样。

## 4. 预算治理

### 4.1 两层门禁

阶段 7 有两种不同目的的门禁：

- 代码内宽松退化门禁：`Jobs 中位数 <= max(250 ms, 托管参考中位数 * 12)`。它只捕获明显异常，
  不是产品帧预算。
- 项目预算门禁：由脚本参数显式传入，对 Editor Jobs 中位数、Jobs/托管比值，以及目标平台主线程、
  渲染线程、Worker、GC Alloc、Native 峰值与退出后 Native 值分别设上限。

项目预算必须由目标帧率、最低支持设备、玩法规模和发布配置共同批准。不得把代码内的宽松退化门禁
直接写成所有平台的产品预算。

### 4.2 预算记录

每个平台在采样前记录下列决策，数值不在本文硬编码：

| 项目 | 必须记录的内容 |
|---|---|
| 目标帧率 | 平台发布目标与单帧总预算 |
| 主线程中位数上限 | `MaxMainThreadMedianMilliseconds` |
| 渲染线程中位数上限 | `MaxRenderThreadMedianMilliseconds` |
| Worker 中位数上限 | `MaxWorkerMedianMilliseconds` |
| 稳态每帧 GC Alloc 上限 | `MaxGcAllocBytesPerFrame` |
| Native 峰值上限 | `MaxNativePeakBytes` |
| 退出后 Native 上限 | `MaxNativeAfterShutdownBytes` |
| 样本规模 | 对象数、查询数、帧数、固定种子、关卡和操作脚本 |
| 设备范围 | 最低设备、典型设备、高端设备及操作系统版本 |

预算调整必须附带新的 Profile Analyzer 比较数据和 Memory Profiler 快照；不能为了让失败报告变绿而
只提高阈值。

## 5. 编辑器 Jobs/Burst 基准

### 5.1 工作负载

基准入口 `TGF.Game.Editor.Stage7.Stage7BenchmarkRunner.RunForCli` 使用固定种子 `20260827`、至少
`10000` 个对象、2 次预热和 7 次采样，并对 Jobs 与托管参考快照做 SHA-256 一致性校验。报告包含
每一轮原始耗时；验证脚本会重算中位数，不信任报告内的汇总字段。

### 5.2 执行

```powershell
pwsh -NoProfile -File Tools/Stage7/Invoke-Stage7EditorBenchmark.ps1 `
  -MaxJobsMedianMilliseconds <已批准的编辑器回归上限> `
  -MaxJobsToManagedRatio <已批准的相对回归上限>
```

脚本执行真实 Unity CLI 基准，要求 Unity CLI `1.0.0-beta.6`、干净 Git 工作区，并把报告绑定到
当前四十位 HEAD；它会拒绝本次运行未更新或源码修订不一致的旧报告。成功时
产生：

- `Logs/Stage7/benchmark-unity.log`
- `Logs/Stage7/benchmark-report.json`
- `Artifacts/Stage7/Editor/performance-evidence.json`

已有真实基准报告也可单独复核：

```powershell
pwsh -NoProfile -File Tools/Stage7/New-Stage7PerformanceEvidence.ps1 `
  -TargetPlatform Editor `
  -BenchmarkReportPath Logs/Stage7/benchmark-report.json `
  -MaxJobsMedianMilliseconds <已批准的编辑器回归上限> `
  -MaxJobsToManagedRatio <已批准的相对回归上限>
```

验证器要求报告版本、源码修订、Burst/Collections 版本、固定种子、采样数量、每轮有限数值、重算
中位数、快照哈希与内部 `passed` 标记全部有效。报告缺失、过期、字段缺失、占位、与目标 Player
修订不一致或预算失败都会返回非零退出码。

## 6. 目标平台统一采样流程

每个平台都执行同一玩法脚本、对象规模、相机路径、预热时间和连续采样帧数。最低要求 300 帧；为了
比较发布候选，推荐保留稳定区间以及可重复的峰值操作区间。

1. 使用对应平台的 Development Build，并启用 Autoconnect Profiler；常规基线关闭 Deep Profiling，
   避免其额外开销改变结论。
2. 在真实 Player 上完成预热，再记录稳定区间。Editor PlayMode 只能用于定位问题，不能填入目标平台
   结果。
3. 在 Profiler 保存原始 `.data` 或 `.raw` 文件。
4. 在 Profile Analyzer 对同一帧区间执行 Pull Data，保存 `.pdata`；记录主线程、渲染线程、Worker
   的中位数，以及 `GC.Alloc`。比较回归时保留两个数据集并使用 Compare 视图。
5. 在 Memory Profiler 至少保存两个 `.snap`：稳态前和负载峰值后。检查泄漏时应再保存执行
   `Shutdown/Dispose` 后的第三个快照；Windows 自动采集闭环强制要求三份快照同目录、固定顺序、
   路径与内容均唯一，并与最终 `captureId` 和序号 3 的完成进度一致。Memory Profiler 完成回调只登记
   结果；文件晋升与阶段转换必须至少延迟到下一个 PlayerLoop，版本 4 元数据和最终进度会共同证明
   三次回调、三次最终化及最后一次延迟。这一流程对齐异步完成回调的官方使用范式，不宣称修复 Unity
   原生快照实现本身。
6. 把精确读数、设备和构建身份写入目标指标 JSON，并将原始文件放到
   `Artifacts/Stage7/<平台>/raw/`。
7. 运行严格证据脚本。它校验文件类型、最小文件大小、二进制特征、Memory Profiler 头尾签名、
   SHA-256、构建身份、帧数、所有数值与预算，再生成最终证据。

Profile Analyzer 官方说明指出 `.pdata` 不替代 Profiler 原始数据，因此两者必须一起归档。Memory
Profiler 快照可能包含项目对象名或运行数据，上传共享存储前按项目安全规则审查访问权限。

### 6.1 目标指标 JSON 必填字段

| 字段 | 约束 |
|---|---|
| `schemaVersion` | 字符串 `1` |
| `platform` | 严格为 `Windows`、`Android`、`iOS` 或 `WebGL` |
| `unityVersion` | 严格等于项目版本 `6000.5.10f1` |
| `developmentBuild` | `true` |
| `autoconnectProfiler` | `true` |
| `deviceModel` | 真实设备或主机型号，拒绝占位文本 |
| `operatingSystem` | 真实操作系统及版本，拒绝占位文本 |
| `buildProfile` | 本次实际 Build Profile |
| `buildNumber` | 本次 BuildManifest 构建编号 |
| `sourceRevision` | 40 到 64 位小写十六进制源码修订号 |
| `sampleFrameCount` | 不少于脚本参数 `MinimumSampleFrameCount` |
| `captureStartedUtc`、`captureEndedUtc` | ISO 8601 UTC，结束时间晚于开始时间 |
| `mainThreadMedianMilliseconds` | Profile Analyzer 同一帧区间精确读数 |
| `renderThreadMedianMilliseconds` | Profile Analyzer 同一帧区间精确读数 |
| `workerMedianMilliseconds` | 阶段 7 Worker 标记精确读数 |
| `gcAllocBytesPerFrame` | 稳态帧区间精确读数 |
| `nativePeakBytes` | Memory Profiler 峰值快照精确读数 |
| `nativeAfterShutdownBytes` | Shutdown/Dispose 后快照精确读数 |

脚本不会从二进制文件猜测上述数字；数字必须从对应工具的同一采样区间精确转录。最终报告会保存
指标 JSON 和所有二进制证据的哈希，使评审者能够重新打开原始文件复核。

### 6.2 严格生成目标证据

以下命令中的尖括号必须替换成已批准预算或真实文件路径，不能原样执行：

```powershell
pwsh -NoProfile -File Tools/Stage7/New-Stage7PerformanceEvidence.ps1 `
  -TargetPlatform <Windows|Android|iOS|WebGL> `
  -BenchmarkReportPath Logs/Stage7/benchmark-report.json `
  -MetricsPath <目标指标.json> `
  -ProfilerDataPath <Profiler.data或Profiler.raw> `
  -ProfileAnalyzerDataPath <ProfileAnalyzer.pdata> `
  -MemorySnapshotPaths <稳态.snap>,<峰值.snap>,<退出后.snap> `
  -MaxJobsMedianMilliseconds <编辑器Jobs上限> `
  -MaxJobsToManagedRatio <Jobs与托管比值上限> `
  -MaxMainThreadMedianMilliseconds <主线程上限> `
  -MaxRenderThreadMedianMilliseconds <渲染线程上限> `
  -MaxWorkerMedianMilliseconds <Worker上限> `
  -MaxGcAllocBytesPerFrame <GC上限> `
  -MaxNativePeakBytes <Native峰值上限> `
  -MaxNativeAfterShutdownBytes <退出后Native上限>
```

只要一个文件缺失、二进制证据小于 1024 字节、扩展名错误、二进制特征或 Memory Profiler 签名
错误、字段是占位内容、数值不是有限非负数、版本不匹配或预算失败，命令就失败。预算失败时仍会
写出 `passed=false` 的完整证据，便于定位退化；这不代表验收通过。

## 7. 平台采样细则

### 7.1 Windows

1. 构建 `development-windows` IL2CPP Player，并确认 BuildManifest 的构建编号和源码修订号。
2. 在目标 Windows 主机运行 Player，Profiler 选择该 Player；不要使用 Editor PlayMode 数字替代。
3. 保持窗口前台、固定分辨率、电源计划、垂直同步和目标帧率，避免采样中改变设置。
4. 记录固定区间，保存原始 `.data`；用 Profile Analyzer 保存 `.pdata`。
5. 对稳态、峰值和退出后状态采集 Memory Profiler 快照，生成 Windows 证据。

### 7.2 Android

1. 使用真实最低支持 Android 设备，启用 USB 调试，确认设备在 `adb devices` 中状态为 `device`。
2. 构建并安装 `development-android` Development APK，启用 Autoconnect Profiler；优先使用 USB
   直连，网络连接时主机与设备保持同一局域网。
3. Profiler 明确选中本次 Android Player，再执行固定玩法脚本；采样期间关闭系统更新、充电动画、
   录屏和其他会改变温控的后台负载。
4. 同时记录设备型号、Android 版本、芯片、刷新率、温控状态和构建身份。
5. 保存原始 Profiler、Profile Analyzer 和 Memory Profiler 文件，生成 Android 证据。模拟器数据
   不能冒充真实设备验收。

### 7.3 iOS

1. 在 macOS 与受支持 Xcode 环境生成并签名 Development Player，安装到真实 iPhone/iPad。
2. 设备和 Mac 使用可通信网络，并以数据线连接；Build Profile 启用 Development Build 与
   Autoconnect Profiler。
3. 在设备启动 Player 后由 Mac 上的 Unity Profiler 采集固定区间，并记录设备型号、iOS 版本、芯片、
   刷新率和构建身份。
4. 保存 `.data`/`.raw`、`.pdata` 和至少两个 `.snap`，生成 iOS 证据。

Windows 主机只能验证 Unity 导出的 Xcode 工程结构，不能替代 macOS/Xcode 签名、真机启动和真机性能
采样。缺少 Mac 或 iOS 真机时，本平台保持未验收状态。

### 7.4 WebGL

1. 构建 `webgl-minigame` Development Player，并启用 Autoconnect Profiler。
2. 通过本地 HTTP 服务在目标浏览器中运行；固定浏览器版本、操作系统、硬件、窗口尺寸、缩放、标签页
   前台状态和是否启用线程。
3. Web 平台使用 WebSocket 与 Profiler 通信，必须在构建时启用 Autoconnect；不能依赖启动后由
   Editor 反向附加。浏览器后台标签页可能被节流，采样时保持标签页前台。
4. 保存 Profiler 与 Profile Analyzer 数据。若使用 Profiler 二进制日志，官方 API 会在 Web 的
   IndexedDB 文件系统产生 `.raw`，必须通过浏览器开发工具导出后归档。
5. 采集可用的 Memory Profiler 快照并生成 WebGL 证据。若浏览器或当前构建无法取得要求的快照，
   不得用 Windows 快照替代，WebGL 内存验收保持阻塞并记录原因。

WebGL 的线程、浏览器调度、垃圾回收和图形统计与本机 Player 不同，必须使用独立预算，不能复用
Windows 结论。

## 8. Memory Profiler 与 Profile Analyzer 判读

### 8.1 Memory Profiler

- 比较稳态前后快照，定位 Native、Managed、Graphics 与对象数量增长；
- 负载结束并执行 `Shutdown/Dispose` 后再取快照，确认 Persistent 容器和活动操作已释放；
- 快照对比必须使用相同场景、相同玩法步骤和相同目标设备；
- 快照大小不是内存用量。预算数字必须来自 Memory Profiler 分析结果，不能使用 `.snap` 文件字节数；
- 发现增长时先检查所有权和引用链，不以手工调用 GC 掩盖泄漏。

### 8.2 Profile Analyzer

- 对相同固定帧区间查看 Median、Upper Quartile 和 Max，不使用单个最快帧；
- Single 视图用于定位线程和标记，Compare 视图用于比较基线与候选构建；
- 重点检查 `ApplySimulationCommandsJob`、`CopyHashMapToStatesJob`、排序、主线程等待与 `GC.Alloc`；
- 比较数据集必须来自同平台、同设备、同构建类型和同一工作负载；
- 同时保留 `.data`/`.raw` 和 `.pdata`，以便重新选择帧区间和复核转录数字。

## 9. 可复现证据路径

| 证据 | 路径 |
|---|---|
| Unity 基准日志 | `Logs/Stage7/benchmark-unity.log` |
| 基准原始 JSON | `Logs/Stage7/benchmark-report.json` |
| Editor 严格证据 | `Artifacts/Stage7/Editor/performance-evidence.json` |
| 目标平台原始数据 | `Artifacts/Stage7/<平台>/raw/` |
| 目标平台指标 JSON | `Artifacts/Stage7/<平台>/raw/target-metrics.json` |
| 目标平台最终证据 | `Artifacts/Stage7/<平台>/performance-evidence.json` |
| 依赖声明 | `Packages/manifest.json` |
| 依赖解析锁 | `Packages/packages-lock.json` |
| Jobs/Burst 实现说明 | `Docs/STAGE7_PERFORMANCE.md` |

`performance-evidence.json` 保存输入文件路径、大小、修改时间、SHA-256、原始采样数组、重算中位数、
预算和逐项结论。原始二进制性能文件通常不适合提交 Git，CI 或发布验收必须把整个对应平台证据目录
作为受访问控制的构建产物归档。

## 10. 验收结论规则

一个平台只有同时满足以下条件才能写成“性能基线通过”：

1. Unity 包解析后 Memory Profiler 与 Profile Analyzer 锁定版本正确；
2. EditMode、PlayMode、阶段 7 静态门禁与 Jobs/Burst 基准通过；
3. 该平台真实 Development Player 已运行固定工作负载；
4. Profiler 原始数据、Profile Analyzer 数据和 Memory Profiler 快照完整；
5. 严格证据脚本输出 `passed=true`；
6. 证据目录已归档，评审者能按 SHA-256 复核原始文件；
7. Release IL2CPP 冒烟没有出现只在 AOT/Burst 路径触发的问题。

仓库当前不会预置任何伪造的目标设备性能数值。判断当前状态时以第 9 节证据文件是否存在、脚本
退出码和最终 JSON 的 `passed` 为准；缺少任一项就是未验收，不是默认通过。

## 11. 常见失败处理

| 失败 | 处理 |
|---|---|
| 找不到 Memory Profiler/Profile Analyzer | 先让 Unity 解析清单，核对锁文件与 Package Manager 错误 |
| Burst 报告为关闭 | 检查 Burst 菜单、编译错误和 `packages-lock.json`，不要记录关闭状态数字作为基线 |
| 编辑器报告时间早于本次运行 | 拒绝旧报告，重新执行 Unity CLI 基准 |
| Jobs 与托管快照哈希不同 | 先修复确定性或排序错误，不继续性能比较 |
| `.pdata` 存在但 `.data`/`.raw` 缺失 | 回到 Profiler 保存原始数据；不得只归档分析汇总 |
| 只有一个 `.snap` | 补采对照快照；单一快照不能证明增长或释放 |
| 目标指标 JSON 含占位文本 | 从实际 BuildManifest、设备和工具界面重新填写精确值 |
| 预算失败 | 保存失败证据，定位线程/标记/引用链，修复后用相同工作负载重采 |
| Android 只有模拟器 | 保持 Android 真机验收未完成 |
| iOS 只有 Windows 导出工程 | 保持 macOS/Xcode/真机验收未完成 |
| WebGL 标签页被后台节流 | 重新以前台固定环境采样，并废弃受污染数据 |
