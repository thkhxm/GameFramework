using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;

namespace TGF.Game.SDK.Analytics.Firebase.Editor
{
    /// <summary>
    /// 在最终 SDK audit 之前把 iOS 原生自动采集固定为关闭，运行时只有获得许可后才能显式开启。
    /// </summary>
    internal sealed class FirebaseAnalyticsIosPostprocessor : IPostprocessBuildWithReport
    {
        private const string CollectionEnabledKey =
            "FIREBASE_ANALYTICS_COLLECTION_ENABLED";

        public int callbackOrder => 1200;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report == null)
            {
                throw new BuildFailedException("Firebase Analytics 未收到 iOS 构建报告。");
            }

            if (report.summary.platform != BuildTarget.iOS)
            {
                return;
            }

            var plistPath = Path.Combine(report.summary.outputPath, "Info.plist");
            if (!File.Exists(plistPath))
            {
                throw new BuildFailedException(
                    "Firebase Analytics 找不到导出的 Info.plist，拒绝生成可能自动采集的应用。");
            }

            var document = new PlistDocument();
            document.ReadFromFile(plistPath);
            document.root.SetBoolean(CollectionEnabledKey, false);
            File.WriteAllText(plistPath, document.WriteToString());

            var verified = new PlistDocument();
            verified.ReadFromFile(plistPath);
            if (!verified.root.values.TryGetValue(CollectionEnabledKey, out var value)
                || value.AsBoolean())
            {
                throw new BuildFailedException(
                    "Firebase Analytics 未能在原生启动前关闭自动采集。");
            }
        }
    }
}
