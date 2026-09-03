# 第三方 SDK 选择与锁定

本目录是一期开启第三方认证、广告和产品埋点时的包图事实源。仓库默认选择为
`sdk-none`；非默认选择只应在隔离工作区通过受控同步激活。

## 文件

- `catalog/sdk-catalog.json`：能力基数、节点、依赖、平台、冲突身份、官方工件和
  Unity 根依赖。
- `selections/*.json`：目标平台、直接选择的 provider 和不含秘密的配置引用。
- `locks/*.sdk-lock.json`：解析后的传递闭包、`requiredBy`、manifest 根、官方工件、
  Composition 片段来源和 `sdkGraphSha256`。

所有 lock 均为字段排序后的 UTF-8 无 BOM、LF、单一末尾换行 JSON。解析器拒绝
未知字段、重复 ID、循环、平台不相容、能力基数错误，以及相同 UPM 包、程序集、
Maven 坐标、Pod 或系统框架的版本、来源、摘要冲突。

## 官方来源基线

| 工件 | 版本 / commit | 长度 | SHA-256 | 正式用途 |
| --- | --- | ---: | --- | --- |
| EDM4U tgz | `1.2.189` / `1a9384872d6b8b954a8c0115fdcdf146c995062a` | 428727 | `67087dbbb5f26746f5e2456159558de35ac14162a4ece7632d3ed3bdc0bfc175` | 恢复后作为本地 tarball 根 |
| Firebase App tgz | `13.16.0` / `7df5dfd91754dc3d35de40c388c03a432ecd554b` | 61721869 | `691f7ef26d080de43a011ce7846567fa72ceede5bdf4917edc0dc7a715c38dd4` | 恢复后作为本地 tarball 根 |
| Firebase Analytics tgz | `13.16.0` / `7df5dfd91754dc3d35de40c388c03a432ecd554b` | 727816 | `ddb619c929ed75a2f15c49c373abcb97a7640f29553cbfdfeca984183cab9afc` | 恢复后作为本地 tarball 根 |
| Google Mobile Ads unitypackage | `11.4.0` / `fa80d8ef9dd9eca506aa39fff19e28a2d926929c` | 2274136 | `5eef2630231560b194fe5231606dec5b5c8c09f8643b0a60b7cdfb3c928796f1` | 上游发布收据；UPM 根锁定同 tag commit 的官方包目录 |
| Google Play Games unitypackage | `2.2.1` / `050198623594baf4d333ab99095ae41244f64335` | 3419805 | `09c350e28c6dcab994bde47e9e3d14d77e826b0bdbb179bb6f20851bb09cc817` | 上游发布收据；UPM 根锁定同 tag commit 的官方包目录 |

精确下载 URL 保存在 catalog，不依赖重定向后的临时 URL。`upstream-receipt` 工件
只证明官方发布字节，不作为 Unity manifest 的本地 tarball；对应 manifest 根使用
同一官方 tag 的精确 40 位 commit。Firebase App `13.16.0` 上游声明 EDM4U
`1.2.186`，Mobile Ads UPM 清单声明 `1.2.187`，PGS 声明 `1.2.182`；一期统一根锁
选择 `1.2.189`。`sdk-google-android` 与 `sdk-apple-google-ios` 已完成 Unity Package Manager
合并 Resolve 和根闭包复核；Android Maven、iOS CocoaPods、目标 IL2CPP 与设备运行仍须在真实产品配置下
完成，不得仅凭 Resolve 标记为完整验证。

## 工具入口

```powershell
pwsh -NoProfile -File Tools/SDK/Resolve-SdkSelection.ps1 `
  -SelectionPath ThirdPartySdk/selections/sdk-google-android.json

pwsh -NoProfile -File Tools/SDK/Restore-SdkArtifacts.ps1 `
  -LockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json

pwsh -NoProfile -File Tools/SDK/Sync-SdkManifest.ps1 `
  -LockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json
```

`Sync-SdkManifest.ps1` 默认只输出 Plan。Apply 必须同时传入 `-Apply` 和 Plan 返回的
`-ExpectedManifestSha256`；摘要变化时不写入。同步器只原子替换指定 manifest，绝不
生成或修改 `packages-lock.json`，并可分别输出规范化 manifest 与 Composition JSON
片段供 Unity Editor 集成层消费。Plan 会读取当前 `packages-lock.json` 并报告 SDK 根集合
是已匹配、缺失还是需要 Resolve，但不会伪造解析结果。UPM Resolve、编译、Domain Reload 后验证和事务状态
提交由 Unity 集成层负责。

定向测试：

```powershell
pwsh -NoProfile -File Tools/SDK/Test-SdkTooling.ps1
```

需要重新核对 PGS/GMA 官方下载、重定向、长度和 SHA 时，可额外传入
`-VerifyOfficialNetwork`；默认测试不依赖网络。
