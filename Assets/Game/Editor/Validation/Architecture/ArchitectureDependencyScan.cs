using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TGF.Game.Editor.Validation.Architecture
{
    public static class ArchitectureDependencyScan
    {
        public const string ReadyMarker = "[FRAMEWORK_ARCHITECTURE_SCAN_READY]";

        [MenuItem("TGF/验证/架构依赖扫描")]
        public static void RunFromMenu()
        {
            var diagnostics = ScanProject();
            if (diagnostics.Count == 0)
            {
                Debug.Log($"{ReadyMarker} 架构依赖扫描通过：ARCH001-ARCH008 均未发现违规。");
                return;
            }

            throw CreateBuildFailure(diagnostics);
        }

        public static void RunBatch()
        {
            var diagnostics = ScanProject();
            if (diagnostics.Count > 0)
            {
                throw CreateBuildFailure(diagnostics);
            }

            Debug.Log($"{ReadyMarker} 架构依赖扫描通过：ARCH001-ARCH008 均未发现违规。");
        }

        public static IReadOnlyList<ArchitectureDiagnostic> ScanProject()
        {
            if (EditorApplication.isCompiling)
            {
                return new[]
                {
                    new ArchitectureDiagnostic(
                        ArchitectureDiagnosticCodes.AssemblyDependencyCannotBeResolved,
                        "Unity 编译管线",
                        "脚本仍在编译，无法取得稳定的 Player 程序集快照"),
                };
            }

            return ArchitectureDependencyRules.Evaluate(UnityArchitectureSnapshotCollector.Collect());
        }

        private static BuildFailedException CreateBuildFailure(IReadOnlyList<ArchitectureDiagnostic> diagnostics)
        {
            var details = string.Join(Environment.NewLine, diagnostics.Select(item => item.ToString()));
            return new BuildFailedException($"架构依赖扫描失败，共 {diagnostics.Count} 项：{Environment.NewLine}{details}");
        }
    }

    public sealed class ArchitectureDependencyBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder => -10000;

        public void OnPreprocessBuild(BuildReport report)
        {
            var diagnostics = ArchitectureDependencyScan.ScanProject();
            if (diagnostics.Count == 0)
            {
                return;
            }

            var details = string.Join(Environment.NewLine, diagnostics.Select(item => item.ToString()));
            throw new BuildFailedException($"构建已被架构依赖门禁阻止，共 {diagnostics.Count} 项：{Environment.NewLine}{details}");
        }
    }
}
