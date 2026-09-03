# 第三方声明

本文件记录随项目源代码或 Player 资产分发的第三方内容。软件包的精确版本、提交与哈希另见 `Docs/VERSION_MATRIX.md`。

## Noto Sans CJK

- 项目：Noto Sans CJK
- 上游：https://github.com/notofonts/noto-cjk
- 固定标签：`Sans2.004`
- 固定提交：`523d033d6cb47f4a80c58a35753646f5c3608a78`
- 使用文件：`Sans/SubsetOTF/SC/NotoSansSC-Regular.otf`，分别作为 Bootstrap 默认字体与独立语言包字体
- 许可证：SIL Open Font License, Version 1.1
- 许可证原文：`Assets/Game/Content/LocalizationPackage/Tables/Shared/Fonts/OFL-1.1.txt`

Noto Sans CJK 的版权和保留字体名称以随附许可证原文为准。本项目未把该字体或其名称声明为自有资产。

## 可选 Google SDK

以下依赖不会出现在默认 `sdk-none` 工作区或 Player；只有对应 selection 明确选择后，才由锁文件中的官方
HTTPS 来源恢复或由精确提交解析：

- Google Play Games plugin for Unity `2.2.1`；
- Google Mobile Ads Unity plugin `11.4.0`；
- Firebase Unity SDK App + Analytics `13.16.0`；
- External Dependency Manager for Unity `1.2.189`。

上述开源仓库使用各自随发行物提供的许可证与声明，集成和分发时必须保留上游许可文件。精确来源、提交、
工件长度和 SHA-256 见 `ThirdPartySdk/catalog/sdk-catalog.json` 与 `ThirdPartySdk/README.md`。Google 服务
本身及其数据处理还受相应产品条款约束，开源代码许可证不替代服务条款。

## Apple AuthenticationServices

Sign in with Apple 通过 iOS 系统 `AuthenticationServices.framework` 调用，不在仓库中重新分发 Apple SDK
二进制。应用仍必须遵守 Apple Developer Program、App Store、隐私和 Sign in with Apple 的适用条款。
