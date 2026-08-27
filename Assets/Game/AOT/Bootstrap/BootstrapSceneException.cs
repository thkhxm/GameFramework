using System;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 标识启动场景链路中可由构建或项目配置修复的失败类型。
    /// </summary>
    public enum BootstrapSceneFailure
    {
        StartupSceneMismatch = 1,
        LauncherSceneUnavailable = 2,
        SceneLoadRequestRejected = 3,
    }

    /// <summary>
    /// 启动场景链路的分类异常，避免依赖异常文本判断失败原因。
    /// </summary>
    public sealed class BootstrapSceneException : InvalidOperationException
    {
        public BootstrapSceneException(BootstrapSceneFailure failure, string sceneName, string message)
            : base(message)
        {
            Failure = failure;
            SceneName = sceneName ?? string.Empty;
        }

        public BootstrapSceneFailure Failure { get; }

        public string SceneName { get; }
    }
}
