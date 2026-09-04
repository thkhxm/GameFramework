# 阶段 5：存档与本地化

本文档说明版本化存档、Unity Localization 语言表、YooAsset 语言分组和伪本地化门禁。正式验证证据由 Unity CLI 生成，任何未执行的目标平台结果都不得写成已通过。

## 1. 版本化存档

正式实现为 `VersionedFileSaveService`，默认由 Bootstrap 装配到 `Application.persistentDataPath/TGF/Saves`。每个槽位使用以下三个文件：

```text
<slot>.sav       当前存档
<slot>.sav.bak   上一份可校验存档
<slot>.sav.tmp   写入中的临时文件
```

写入顺序固定为：构造 MessagePack 信封、写入临时文件、强制刷新、回读并验证 schema/时间/CRC32、原子替换当前文件、保留上一份备份。平台不支持 `File.Replace` 时使用可恢复的重命名流程；替换失败会尝试恢复原文件。

存档信封只使用显式 `[Key(index)]`：

```text
0  SchemaVersion
1  SavedAtUnixMs
2  Payload
3  Checksum
```

序列化选项固定使用 MessagePack `3.1.7` 的源生成 resolver 与 `MessagePackSecurity.UntrustedData`。正式路径不使用 Contractless、Typeless、BinaryFormatter 或运行时动态发射。CRC32 用于发现损坏，不被描述为防篡改或加密方案。

schema 只能逐版本迁移。每个 `ISaveMigration` 必须连接 `vN → vN+1`，缺失迁移器会返回稳定错误 `SaveMigrationMissing`。读到损坏主文件时会验证备份、恢复主文件并记录结构化告警；主文件与备份均损坏时返回 `SaveCorrupted`。

## 2. Localization 与 YooAsset

Unity Localization `1.5.12` 管理共享键和 `StringTable`，运行时只经 `IResourceService` 的 YooAsset 租约加载表，不直接调用 Addressables。当前内置语言如下：

| 语言代码 | 数据源 | 用途 |
| --- | --- | --- |
| `zh-CN` | 中文表 | 默认语言，随 Player 提供 |
| `en` | 英文表 | 可按语言标签更新 |
| `qps-ploc` | 英文表 | 重音扩展伪本地化 |
| `qps-plocm` | 英文表 | RTL 包裹伪本地化 |

YooAsset 地址集中定义在 `FrameworkLocalizationCatalog`。包内目录和标签约定为：

```text
LocalizationPackage/
└── Tables/
    ├── Shared/   locale.shared，并附加所有语言标签
    ├── zh-CN/    locale.zh-CN，默认随包
    └── en/       locale.en，可独立下载
```

默认内置标签为 `locale.shared;locale.zh-CN`。下载某个语言标签时会同时取得 Shared 表依赖；业务代码不得散落目录字符串或绕过 `ResourceDownloadPlan`。

## 3. 字体与许可证

语言包携带 Noto Sans SC Regular，来源为官方 `notofonts/noto-cjk` 仓库的 `Sans2.004` 标签：

- 标签提交：`523d033d6cb47f4a80c58a35753646f5c3608a78`
- Git blob：`fc0fda9394367c16c1af7555a2ae4d5e2e6a6f02`
- 文件大小：`8331336` 字节
- SHA-256：`faa6c9df652116dde789d351359f3d7e5d2285a2b2a1f04a2d7244df706d5ea9`
- 许可证：SIL Open Font License 1.1；许可证原文随字体放入语言包

语言包保留独立的 Noto Sans SC 源文件与 `NotoSansSC-Regular SDF.asset` 动态多图集字体，供按语言加载；生成器同时把相同、经过哈希验证的源字体同步到 BootstrapPackage，并生成一份独立的默认 TMP 字体。TMP Settings 只引用 Bootstrap 默认字体，业务 Prefab 不直接序列化引用 LocalizationPackage 字体。静态门禁会校验两份字体的 SHA-256、包归属、动态 SDFAA 参数、材质/图集/源字体引用、TMP 默认链和 ContentPackage 跨包依赖，再逐字符检查中文、英文和重音扩展伪本地化文本。任一环节缺失都会让阶段 5 验证失败。

业务文案源放在 `Assets/Game/LocalizationSources/**/*.json`，每条记录必须同时提供稳定 `key`、
`zhCN` 和 `en`。`Stage5LocalizationAssetGenerator` 会把框架内建记录与所有业务源按路径和 key
确定性合并，重复键、空翻译或缺失 `records` 直接失败；生成的 Shared、`zh-CN` 与 `en` 表禁止手改。

## 4. 生成与验证

在 Unity 批处理模式执行：

```powershell
& 'E:\unity\Editor\6000.5.10f1\Editor\Unity.exe' `
  -batchmode -quit -disable-assembly-updater `
  -projectPath . `
  -executeMethod TGF.Game.Editor.Stage5.Stage5LocalizationAssetGenerator.GenerateForCli `
  -logFile Logs/Stage5Validation/asset-generation.log

& 'E:\unity\Editor\6000.5.10f1\Editor\Unity.exe' `
  -batchmode -quit -disable-assembly-updater `
  -projectPath . `
  -executeMethod TGF.Game.Editor.Stage5.Stage5StaticValidator.ValidateForCli `
  -logFile Logs/Stage5Validation/static-validation.log
```

阶段 5 EditMode 至少覆盖：

- MessagePack 源生成路径和 CRC32 标准向量。
- 存档写入、所有权复制、原子替换、备份恢复与删除。
- 连续迁移、缺失迁移、双份损坏、槽位路径校验和取消。
- 中文/英文切换、旧租约释放、失败切换回滚和缺失键诊断。
- 重音扩展、RTL 标记、标签与格式占位符保持。
- SharedTableData 键集合、翻译非空、格式令牌一致和字体缺字扫描。

阶段 5 PlayMode 的 `Stage5SaveLocalizationPlayModeTests` 是可运行样例：它在真实
PlayerLoop 中创建版本化文件存档，完成写入、读取、删除和中文到英文的语言切换，
并验证临时文件与 YooAsset 风格资源租约全部释放。正式运行时样例则由
`BootstrapCompositionRoot.CreateDefault()` 装配相同的 `VersionedFileSaveService` 与
`YooStringTableLocalizationService`，随 Bootstrap → Launcher 启动链路执行。

## 5. 故障排查

- `SaveCorrupted`：保留 `.sav` 与 `.bak` 的副本用于诊断，不直接覆盖；确认 payload 的 schema 与 CRC32。
- `SaveMigrationMissing`：补齐每个相邻版本迁移器和旧版本夹具，不跨版本跳迁。
- `LocaleUnavailable`：确认语言代码在 `FrameworkLocalizationCatalog` 中，且对应 YooAsset 标签已下载并激活。
- 字体哈希不匹配：不要忽略门禁；从官方固定标签重新取得文件并核对 Git blob 与 SHA-256。
- 表键或占位符不一致：修正源语言记录并重新运行阶段 5 资产生成器，禁止手工只改某一个 `.asset`。

## 6. 发布红线

- 不把 CRC32 描述成签名、加密或防作弊。
- 不在仓库内硬编码平台密钥。
- 不用 Addressables 直接加载正式语言表。
- 不跳过旧 schema 迁移夹具。
- 不在缺字、伪本地化或格式令牌门禁失败时发布。
