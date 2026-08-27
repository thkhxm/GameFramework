using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 为启动前配置提供复制所有权的内存实现，后续由 Luban 配置包适配器替换。
    /// </summary>
    public sealed class MemoryConfigService : IConfigService
    {
        private readonly Dictionary<ConfigId, ConfigSnapshot> snapshots =
            new Dictionary<ConfigId, ConfigSnapshot>();

        public MemoryConfigService(string dataVersion)
        {
            DataVersion = dataVersion ?? string.Empty;
        }

        public string DataVersion { get; }

        public bool IsInitialized { get; private set; }

        public void Register(ConfigSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            if (!snapshot.Id.IsValid)
            {
                throw new FrameworkOperationException(
                    "Config.Register",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Validation,
                        FrameworkErrorCode.InvalidArgument,
                        "配置标识不能为空。"));
            }

            if (IsInitialized)
            {
                throw new FrameworkOperationException(
                    "Config.Register",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.AlreadyInitialized,
                        "配置快照必须在服务初始化前注册。"));
            }

            snapshots[snapshot.Id] = new ConfigSnapshot(
                snapshot.Id,
                snapshot.Version,
                snapshot.CopyData());
        }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            if (!id.IsValid)
            {
                throw new FrameworkOperationException(
                    "Config.Get",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Validation,
                        FrameworkErrorCode.InvalidArgument,
                        "配置标识不能为空。"));
            }

            if (!snapshots.TryGetValue(id, out var snapshot))
            {
                throw new FrameworkOperationException(
                    "Config.Get",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Configuration,
                        FrameworkErrorCode.ConfigNotFound,
                        $"配置不存在：{id}。"));
            }

            return UniTask.FromResult(new ConfigSnapshot(
                snapshot.Id,
                snapshot.Version,
                snapshot.CopyData()));
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private void EnsureInitialized()
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    "Config.Get",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "配置服务尚未初始化。"));
            }
        }
    }
}
