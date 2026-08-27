using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Save
{
    /// <summary>
    /// 会话期存档实现，保证数据复制所有权；阶段五将替换为版本化原子文件存档。
    /// </summary>
    public sealed class MemorySaveService : ISaveService
    {
        private readonly object syncRoot = new object();
        private readonly Dictionary<SaveSlotId, byte[]> slots = new Dictionary<SaveSlotId, byte[]>();

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public UniTask<bool> ExistsAsync(SaveSlotId slotId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Validate(slotId, "Save.Exists");
            lock (syncRoot)
            {
                return UniTask.FromResult(slots.ContainsKey(slotId));
            }
        }

        public UniTask<byte[]> ReadAsync(SaveSlotId slotId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Validate(slotId, "Save.Read");
            lock (syncRoot)
            {
                if (!slots.TryGetValue(slotId, out var data))
                {
                    throw new FrameworkOperationException(
                        "Save.Read",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Storage,
                            FrameworkErrorCode.SaveSlotNotFound,
                            $"存档槽位不存在：{slotId}。"));
                }

                return UniTask.FromResult((byte[])data.Clone());
            }
        }

        public UniTask WriteAsync(SaveSlotId slotId, byte[] data, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Validate(slotId, "Save.Write");
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            lock (syncRoot)
            {
                slots[slotId] = (byte[])data.Clone();
            }

            return UniTask.CompletedTask;
        }

        public UniTask DeleteAsync(SaveSlotId slotId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Validate(slotId, "Save.Delete");
            lock (syncRoot)
            {
                slots.Remove(slotId);
            }

            return UniTask.CompletedTask;
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            lock (syncRoot)
            {
                slots.Clear();
                IsInitialized = false;
            }

            return UniTask.CompletedTask;
        }

        private void Validate(SaveSlotId slotId, string operation)
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "存档服务尚未初始化。"));
            }

            if (!slotId.IsValid)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Validation,
                        FrameworkErrorCode.InvalidArgument,
                        "存档槽位标识不能为空。"));
            }
        }
    }
}
