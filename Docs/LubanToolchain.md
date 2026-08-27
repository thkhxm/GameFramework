# Luban 4.11.0 确定性工具链

## 1. 目标与边界

本工具链把 Luban 固定为项目唯一的结构化游戏配置生成入口，负责：

- 从 `Tools/Luban/Schema` 与 `Tools/Luban/Data` 读取结构和原始数据。
- 在生成阶段执行唯一键、外键、范围等校验。
- 生成 `cs-bin` 强类型 C# 代码和 `bin` 二进制数据。
- 生成包含结构版本、数据版本、最低客户端版本、逐文件 SHA-256 与总内容哈希的配置包清单。
- 在 CI 中验证连续两次生成完全一致，并在无效数据未被拒绝时失败。

运行目录、下载缓存、验证工作区和默认输出均为可再生内容，不纳入 Git。正式接入 Unity 时，应通过参数把代码输出指向受版本控制的 `HotUpdate.ConfigGenerated` 目录，把二进制输出指向 YooAsset `ConfigPackage` 的源目录；生成文件禁止手工修改。

## 2. 固定版本与官方来源

| 项目 | 固定值 | 官方来源 |
|---|---|---|
| Luban | `4.11.0`，提交 `c9f282c853502946852052cd1e145b1ea4825997` | [v4.11.0 Release](https://github.com/focus-creative-games/luban/releases/tag/v4.11.0) |
| Luban 发布包 | `1,628,476` 字节，SHA-256 `899703281bcca3e22d78c44045fb08ac05a72abb29428650a149eca612779892` | [Luban.7z](https://github.com/focus-creative-games/luban/releases/download/v4.11.0/Luban.7z) |
| Luban 主程序 | `18,432` 字节，SHA-256 `5e00d547390dd12542b03531c14d814325845285e14e7a18fe57bc67ed034188` | 由上述固定发布包解压后复核 |
| 7-Zip | `26.02` | [7-Zip 26.02 Release](https://github.com/ip7z/7zip/releases/tag/26.02) |
| Windows `7zr.exe` | `602,112` 字节，SHA-256 `56b8cc9f4971cef253644fafe54063ed7fdca551d4dee0f8c6baa81b855acd72` | [7zr.exe](https://github.com/ip7z/7zip/releases/download/26.02/7zr.exe) |

Linux 的 x64、x86、ARM64、ARM 和 macOS 发布物 URL、大小、GitHub 官方 SHA-256 均记录在 `Tools/Luban/Config/toolchain.env`，启动脚本按操作系统和进程架构选择，不使用浮动下载地址。

官方 4.x 文档要求 .NET SDK 8.0 或更高版本，并给出 `dotnet Luban.dll --conf ... -t ... -c ... -d ...` 的运行形态，参见 [安装与获取工具](https://www.datable.cn/docs/guide/install)。v4.11.0 发布物的 `runtimeconfig.json` 目标为 `Microsoft.NETCore.App 8.0.0`。本机只有 .NET 10 运行时，默认不会跨主版本滚动；脚本只在调用 Luban 的进程范围内、且用户没有自行设置策略时，设置 `DOTNET_ROLL_FORWARD=Major`，调用结束后恢复原环境。

Windows 11 自带的 `bsdtar 3.5.2` 已实测无法解压该发布包，返回 `LZMA codec is unsupported`。因此 Windows 固定下载官方 `7zr.exe`；macOS/Linux 固定下载官方 `7zz` 压缩包，再由系统 `tar` 解开 `tar.xz`。工具不会安装系统级软件，也不会把第三方二进制提交进仓库。

7-Zip 的许可与使用信息见 [7-Zip 官方站点](https://www.7-zip.org/)。

## 3. 目录说明

```text
Tools/Luban/
├── Config/
│   ├── luban.conf          生成目标、分组、schema 和数据路径
│   ├── package.json        配置包结构版本、数据版本和最低客户端版本
│   └── toolchain.env       所有外部发布物的固定 URL、大小和 SHA-256
├── Data/
│   ├── items/              真实 JSON 道具样例
│   ├── package_metadata.json
│   └── starter_loadout.json
├── Schema/
│   └── game.xml            枚举、版本元数据、道具表和带外键的初始配置
└── Scripts/
    ├── Get-Luban.ps1
    ├── Invoke-Luban.ps1
    ├── Test-LubanDeterminism.ps1
    ├── Test-LubanValidation.ps1
    └── generate.sh
```

样例配置包含以下真实生成期约束：

- 道具表以 `id` 为稳定唯一键。
- `maxStack` 和初始数量限定在 `[1, 999]`。
- 初始道具标识外键引用 `Game.TbItemConfig`。
- 业务显示文本仅保存 localization key。
- 配置包版本元数据同时保存在受控包配置和 Luban 表中，生成前检查两者一致。

## 4. 使用方法

环境要求：

- Windows、macOS 或 Linux。
- PowerShell 7 的 `pwsh` 命令。
- .NET SDK 8.0 或更高版本。
- macOS/Linux 需要支持 `tar.xz` 的系统 `tar`。

首次获取或复核工具：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Get-Luban.ps1
```

默认生成到忽略目录 `Tools/Luban/Output`：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Invoke-Luban.ps1
```

macOS/Linux 也可运行：

```sh
sh Tools/Luban/Scripts/generate.sh
```

指定正式输出目录：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Invoke-Luban.ps1 `
  -OutputCodeDirectory <HotUpdate.ConfigGenerated目录> `
  -OutputDataDirectory <YooAsset-ConfigPackage源目录> `
  -ManifestPath <ConfigPackageManifest.json路径>
```

生成脚本始终传入 `--validationFailAsError`。为防止 schema 删除后遗留旧文件，每次生成前都会清空指定的代码与数据输出目录；脚本验证目标位于当前项目内，并拒绝项目根、`Assets` 根、`Packages`、`ProjectSettings` 和 Luban 输入目录等宽泛或受保护路径。若缓存、发布包或主程序的大小或哈希不匹配，默认立即失败；只有人工检查后显式使用 `Get-Luban.ps1 -Force` 才会重建本地缓存或运行目录。

## 5. CI 质量门

先验证无效数据会被拒绝：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Test-LubanValidation.ps1
```

该测试在隔离目录中把外键改为不存在的 `999999`，同时把范围值改为 `0`，必须观察到两个校验错误且 Luban 返回退出码 `1`。

再验证确定性：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Test-LubanDeterminism.ps1
```

该测试从同一 schema 与数据连续生成两次，对所有 C#、二进制与配置包清单逐文件比较相对路径、字节数和 SHA-256。任何差异都会令任务失败。

正式 CI 顺序：

1. 获取并校验固定 Luban 工具。
2. 运行无效数据校验测试。
3. 运行双生成确定性测试。
4. 生成到受版本控制的正式目录。
5. 检查 Git 工作区；生成物存在差异时失败。
6. 把 `ConfigPackageManifest.json` 与二进制数据一起交给 YooAsset `ConfigPackage` 构建。

## 6. 本机验证证据

验证日期：`2026-08-27`。

- 空缓存临时目录完成官方 Luban 与 7-Zip 下载、大小校验、SHA-256 校验和解压。
- `--help` 输出版本为 `Luban 4.11.0+c9f282c853502946852052cd1e145b1ea4825997`。
- 最小真实配置成功生成 8 个 C# 文件、3 个 `.bytes` 文件和 1 个配置包清单。
- 配置数据内容哈希为 `0d60097c6ec7117644aea1b9426f45fbc2bd3afa6b0e5747ea7f21a269c1fe66`。
- 连续两次生成的 12 个文件完全一致；生成头已确定性中文化并清除行尾空白，完整输出指纹为 `87ec12ba127c3eb3ced24ffc23cd2ddf3111a2382eba5d5a116ba2b3b988c79a`。
- 无效外键与越界数量均被识别，`--validationFailAsError` 返回退出码 `1`。

Windows 已完成完整实跑。macOS/Linux 的发布物和哈希已经官方接口核验并写入清单，但当前 Windows 主机无法替代相应系统的实际执行证据；跨平台 CI 必须分别运行上述质量门。
