using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Bootstrap
{
    public interface IBootstrapStep
    {
        string Name { get; }

        float Weight { get; }

        UniTask ExecuteAsync(BootstrapContext context, CancellationToken token);
    }

    public sealed class BootstrapContext
    {
        public BootstrapContext(IGameContext game, ITelemetryService telemetry)
        {
            Game = game ?? throw new ArgumentNullException(nameof(game));
            Telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
        }

        public IGameContext Game { get; }

        public ITelemetryService Telemetry { get; }
    }

    public sealed class BootstrapRunResult
    {
        private BootstrapRunResult(
            bool succeeded,
            string failedStep,
            float completedProgress,
            FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            FailedStep = failedStep ?? string.Empty;
            CompletedProgress = completedProgress;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public string FailedStep { get; }

        public float CompletedProgress { get; }

        public FrameworkFailure? Failure { get; }

        public static BootstrapRunResult Success()
        {
            return new BootstrapRunResult(true, string.Empty, 1f, null);
        }

        public static BootstrapRunResult Failed(
            string step,
            float completedProgress,
            FrameworkFailure failure)
        {
            return new BootstrapRunResult(false, step, completedProgress, failure);
        }
    }

    /// <summary>
    /// 按固定顺序执行加权启动步骤，并返回可分类失败。
    /// </summary>
    public sealed class BootstrapPipeline
    {
        private readonly IReadOnlyList<IBootstrapStep> steps;
        private readonly ILogService log;

        public BootstrapPipeline(IReadOnlyList<IBootstrapStep> steps, ILogService log)
        {
            this.steps = steps ?? throw new ArgumentNullException(nameof(steps));
            this.log = log ?? throw new ArgumentNullException(nameof(log));

            for (var index = 0; index < steps.Count; index++)
            {
                if (steps[index] == null)
                {
                    throw new ArgumentException("启动步骤不能包含空项。", nameof(steps));
                }

                if (steps[index].Weight <= 0f)
                {
                    throw new ArgumentOutOfRangeException(nameof(steps), "启动步骤权重必须大于零。");
                }
            }
        }

        public async UniTask<BootstrapRunResult> ExecuteAsync(
            BootstrapContext context,
            IProgress<float> progress,
            CancellationToken token)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var totalWeight = 0f;
            for (var index = 0; index < steps.Count; index++)
            {
                totalWeight += steps[index].Weight;
            }

            var completedWeight = 0f;
            for (var index = 0; index < steps.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var step = steps[index];
                log.Information("Bootstrap", step.Name, "启动步骤开始。");

                try
                {
                    await step.ExecuteAsync(context, token);
                    completedWeight += step.Weight;
                    progress?.Report(totalWeight <= 0f ? 1f : completedWeight / totalWeight);
                    log.Information("Bootstrap", step.Name, "启动步骤完成。");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (FrameworkOperationException exception)
                {
                    log.Error(exception, "Bootstrap", step.Name);
                    return BootstrapRunResult.Failed(
                        step.Name,
                        totalWeight <= 0f ? 0f : completedWeight / totalWeight,
                        exception.Failure);
                }
                catch (Exception exception)
                {
                    log.Error(exception, "Bootstrap", step.Name);
                    return BootstrapRunResult.Failed(
                        step.Name,
                        totalWeight <= 0f ? 0f : completedWeight / totalWeight,
                        new FrameworkFailure(
                            FrameworkErrorCategory.Internal,
                            FrameworkErrorCode.OperationFailed,
                            $"启动步骤 {step.Name} 执行失败。"));
                }
            }

            progress?.Report(1f);
            return BootstrapRunResult.Success();
        }
    }

    public sealed class DelegateBootstrapStep : IBootstrapStep
    {
        private readonly Func<BootstrapContext, CancellationToken, UniTask> execute;

        public DelegateBootstrapStep(
            string name,
            float weight,
            Func<BootstrapContext, CancellationToken, UniTask> execute)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("启动步骤名称不能为空。", nameof(name));
            }

            if (weight <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(weight));
            }

            Name = name;
            Weight = weight;
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
        }

        public string Name { get; }

        public float Weight { get; }

        public UniTask ExecuteAsync(BootstrapContext context, CancellationToken token)
        {
            return execute(context, token);
        }
    }
}
