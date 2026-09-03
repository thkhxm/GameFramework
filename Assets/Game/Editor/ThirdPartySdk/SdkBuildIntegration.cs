using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 供现有正式构建编排调用的 SDK 门禁；本类型不创建菜单或平行构建入口。
    /// </summary>
    public static class SdkBuildIntegration
    {
        public const string PreBuildReadyMarker = "[TGF_SDK_PREBUILD_READY]";
        public const string AuditReadyMarker = "[TGF_SDK_AUDIT_READY]";

        public static SdkWorkspaceSnapshot ValidateBeforeBuild(BuildTarget buildTarget)
        {
            var snapshot = SdkWorkspaceValidator.ValidateFromEnvironment(buildTarget);
            Debug.Log(
                $"{PreBuildReadyMarker} selection={snapshot.SelectionId} " +
                $"graph={snapshot.SdkGraphSha256} lock={snapshot.LockSha256}。");
            return snapshot;
        }

        public static string WriteAuditAfterBuild(BuildReport report)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            var snapshot = SdkWorkspaceValidator.ValidateFromEnvironment(
                report.summary.platform);
            var path = SdkBuildAuditWriter.Write(report, snapshot);
            Debug.Log(
                $"{AuditReadyMarker} selection={snapshot.SelectionId} " +
                $"graph={snapshot.SdkGraphSha256} path={path}。");
            return path;
        }
    }

    /// <summary>
    /// 所有 BuildPipeline 调用共用的构建前门禁，不构成新的 Player 构建入口。
    /// </summary>
    internal sealed class SdkBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => -900;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            SdkBuildIntegration.ValidateBeforeBuild(report.summary.platform);
        }
    }

    /// <summary>
    /// 所有成功 Player 构建共用的最终 SDK 产物审计。
    /// </summary>
    internal sealed class SdkBuildPostprocessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => int.MaxValue;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            if (report.summary.result == BuildResult.Failed
                || report.summary.result == BuildResult.Cancelled)
            {
                return;
            }

            SdkBuildIntegration.WriteAuditAfterBuild(report);
        }
    }
}
