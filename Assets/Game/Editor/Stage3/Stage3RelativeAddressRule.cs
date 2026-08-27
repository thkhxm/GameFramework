using System;
using System.IO;
using YooAsset.Editor;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 使用包内容目录下的相对路径作为地址，确保生成地址可追溯且不发生裸文件名碰撞。
    /// </summary>
    [DisplayName("阶段三: 包内相对路径")]
    public sealed class Stage3RelativeAddressRule : IAddressRule
    {
        string IAddressRule.GetAssetAddress(AddressRuleData data)
        {
            var configuredRoot = string.IsNullOrWhiteSpace(data.UserData)
                ? data.CollectPath
                : data.UserData;
            var root = configuredRoot.Replace('\\', '/').TrimEnd('/');
            var assetPath = data.AssetPath.Replace('\\', '/');
            if (!assetPath.StartsWith(root + "/", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"资源不在收集目录内：{assetPath}。");
            }

            var relative = assetPath.Substring(root.Length + 1);
            var extension = Path.GetExtension(relative);
            if (!string.IsNullOrEmpty(extension))
            {
                relative = relative.Substring(0, relative.Length - extension.Length);
            }

            return relative;
        }
    }
}
