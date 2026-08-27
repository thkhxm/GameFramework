using System;
using System.Collections.Generic;
using UnityEditor.Build.Pipeline;
using UnityEditor.Build.Pipeline.Interfaces;
using UnityEditor.Build.Pipeline.Tasks;
using YooAsset.Editor;
using UnityBuildTask = UnityEditor.Build.Pipeline.Interfaces.IBuildTask;
using YooBuildContext = YooAsset.Editor.BuildContext;
using YooBuildTask = YooAsset.Editor.IBuildTask;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 保持 YooAsset 2.3.19 的完整 SBP 流程，仅把 Unity 6.5 已废弃的内置着色器任务
    /// 替换为 SBP 2.6.1 的 CreateBuiltInBundle，避免改变资源包格式或退回 Builtin 管线。
    /// </summary>
    internal sealed class Unity65YooAssetSbpBuildPipeline : YooAsset.Editor.IBuildPipeline
    {
        public BuildResult Run(
            YooAsset.Editor.BuildParameters buildParameters,
            bool enableLog)
        {
            if (!(buildParameters is ScriptableBuildParameters))
            {
                throw new ArgumentException(
                    $"构建参数必须是 {nameof(ScriptableBuildParameters)}。",
                    nameof(buildParameters));
            }

            var builder = new AssetBundleBuilder();
            return builder.Run(buildParameters, CreatePipeline(), enableLog);
        }

        private static List<YooBuildTask> CreatePipeline()
        {
            return new List<YooBuildTask>
            {
                new TaskPrepare_SBP(),
                new TaskGetBuildMap_SBP(),
                new Unity65TaskBuildingSbp(),
                new TaskVerifyBuildResult_SBP(),
                new TaskEncryption_SBP(),
                new TaskUpdateBundleInfo_SBP(),
                new TaskCreateManifest_SBP(),
                new TaskCreateReport_SBP(),
                new TaskCreatePackage_SBP(),
                new TaskCopyBuildinFiles_SBP(),
                new TaskCreateCatalog_SBP(),
            };
        }
    }

    internal sealed class Unity65TaskBuildingSbp : YooBuildTask
    {
        public void Run(YooBuildContext context)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var parametersContext = context.GetContextObject<BuildParametersContext>();
            var buildMapContext = context.GetContextObject<BuildMapContext>();
            var parameters = parametersContext.Parameters as ScriptableBuildParameters
                ?? throw new InvalidOperationException("YooAsset SBP 构建参数类型不正确。");
            var bundleBuilds = buildMapContext.GetPipelineBuilds(
                parameters.ReplaceAssetPathWithAddress);
            var buildContent = new BundleBuildContent(bundleBuilds);
            var unityTasks = CreateUnityTasks(
                parameters.BuiltinShadersBundleName,
                parameters.MonoScriptsBundleName);
            var buildParameters = parameters.GetBundleBuildParameters();
            var exitCode = ContentPipeline.BuildAssetBundles(
                buildParameters,
                buildContent,
                out IBundleBuildResults buildResults,
                unityTasks);
            if (exitCode < ReturnCode.Success)
            {
                throw new InvalidOperationException(
                    $"Unity 6.5 SBP 资源构建失败，ReturnCode={exitCode}。");
            }

            RegisterOptionalBuiltInBundle(
                buildMapContext,
                buildResults,
                parameters.BuiltinShadersBundleName);
            RegisterOptionalBuiltInBundle(
                buildMapContext,
                buildResults,
                parameters.MonoScriptsBundleName);

            context.SetContextObject(new TaskBuilding_SBP.BuildResultContext
            {
                Results = buildResults,
                BuiltinShadersBundleName = parameters.BuiltinShadersBundleName,
                MonoScriptsBundleName = parameters.MonoScriptsBundleName,
            });
        }

        private static IList<UnityBuildTask> CreateUnityTasks(
            string builtInShaderBundleName,
            string monoScriptsBundleName)
        {
            var buildTasks = new List<UnityBuildTask>
            {
                new SwitchToBuildPlatform(),
                new RebuildSpriteAtlasCache(),
                new BuildPlayerScripts(),
                new PostScriptsCallback(),
                new CalculateSceneDependencyData(),
                new CalculateCustomDependencyData(),
                new CalculateAssetDependencyData(),
                new StripUnusedSpriteSources(),
            };
            if (!string.IsNullOrEmpty(builtInShaderBundleName))
            {
                buildTasks.Add(new CreateBuiltInBundle(builtInShaderBundleName));
            }

            if (!string.IsNullOrEmpty(monoScriptsBundleName))
            {
                buildTasks.Add(new CreateMonoScriptBundle(monoScriptsBundleName));
            }

            buildTasks.Add(new PostDependencyCallback());
            buildTasks.Add(new GenerateBundlePacking());
            if (!string.IsNullOrEmpty(builtInShaderBundleName)
                || !string.IsNullOrEmpty(monoScriptsBundleName))
            {
                buildTasks.Add(new UpdateBundleObjectLayout());
            }

            buildTasks.Add(new GenerateBundleCommands());
            buildTasks.Add(new GenerateSubAssetPathMaps());
            buildTasks.Add(new GenerateBundleMaps());
            buildTasks.Add(new PostPackingCallback());
            buildTasks.Add(new WriteSerializedFiles());
            buildTasks.Add(new ArchiveAndCompressBundles());
            buildTasks.Add(new AppendBundleHash());
            buildTasks.Add(new GenerateLinkXml());
            buildTasks.Add(new PostWritingCallback());
            return buildTasks;
        }

        private static void RegisterOptionalBuiltInBundle(
            BuildMapContext buildMapContext,
            IBundleBuildResults buildResults,
            string bundleName)
        {
            if (!string.IsNullOrEmpty(bundleName)
                && buildResults.BundleInfos.ContainsKey(bundleName))
            {
                buildMapContext.CreateEmptyBundleInfo(bundleName);
            }
        }
    }
}
