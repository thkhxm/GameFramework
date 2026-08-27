using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TGF.Game.Presentation.Input
{
    public sealed class PlayerPrefsInputBindingStore : IInputBindingStore
    {
        public const string DefaultKey = "tgf.input.binding-overrides.v1";

        private readonly string key;

        public PlayerPrefsInputBindingStore(string key = DefaultKey)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("输入绑定存储键不能为空。", nameof(key));
            }

            this.key = key;
        }

        public bool TryLoad(out string json)
        {
            if (!PlayerPrefs.HasKey(key))
            {
                json = string.Empty;
                return false;
            }

            json = PlayerPrefs.GetString(key, string.Empty);
            return !string.IsNullOrWhiteSpace(json);
        }

        public void Save(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                Clear();
                return;
            }

            PlayerPrefs.SetString(key, json);
            PlayerPrefs.Save();
        }

        public void Clear()
        {
            PlayerPrefs.DeleteKey(key);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// 管理交互重绑定及 JSON 覆盖持久化，任何结束路径都会恢复 Action Map 并释放操作。
    /// </summary>
    public sealed class InputRebindingService : IInputRebindingService
    {
        private readonly InputActionAsset actions;
        private readonly IInputBindingStore store;
        private InputActionRebindingExtensions.RebindingOperation activeOperation;
        private bool disposed;

        public InputRebindingService(InputActionAsset actions, IInputBindingStore store)
        {
            this.actions = actions != null ? actions : throw new ArgumentNullException(nameof(actions));
            this.store = store ?? throw new ArgumentNullException(nameof(store));
        }

        public BindingRestoreStatus RestoreSavedOverrides()
        {
            ThrowIfDisposed();
            if (!store.TryLoad(out string json))
            {
                return BindingRestoreStatus.NoSavedData;
            }

            try
            {
                actions.LoadBindingOverridesFromJson(json, true);
                return BindingRestoreStatus.Restored;
            }
            catch (Exception)
            {
                actions.RemoveAllBindingOverrides();
                store.Clear();
                return BindingRestoreStatus.InvalidDataReset;
            }
        }

        public void SaveOverrides()
        {
            ThrowIfDisposed();
            store.Save(actions.SaveBindingOverridesAsJson());
        }

        public void RestoreDefaults()
        {
            ThrowIfDisposed();
            CancelCurrent();
            actions.RemoveAllBindingOverrides();
            store.Clear();
        }

        public async UniTask<InputRebindResult> RebindAsync(
            InputRebindRequest request,
            CancellationToken token)
        {
            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            if (activeOperation != null)
            {
                throw new InvalidOperationException("已有交互重绑定正在进行。");
            }

            InputActionMap map = actions.FindActionMap(request.ActionMap, false)
                ?? throw new KeyNotFoundException($"未找到重绑定 Action Map：{request.ActionMap}。");
            InputAction action = map.FindAction(request.Action, false)
                ?? throw new KeyNotFoundException($"未找到重绑定 Action：{request.ActionMap}/{request.Action}。");
            if (request.BindingIndex < 0 || request.BindingIndex >= action.bindings.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"绑定索引 {request.BindingIndex} 超出 Action {request.Action} 的范围。");
            }

            bool mapWasEnabled = map.enabled;
            map.Disable();
            var completion = new UniTaskCompletionSource<InputRebindResult>();
            activeOperation = action.PerformInteractiveRebinding(request.BindingIndex)
                .WithActionEventNotificationsBeingSuppressed()
                .OnComplete(operation =>
                {
                    InputBinding binding = action.bindings[request.BindingIndex];
                    completion.TrySetResult(new InputRebindResult(
                        binding.effectivePath,
                        action.GetBindingDisplayString(request.BindingIndex)));
                })
                .OnCancel(operation =>
                {
                    if (token.IsCancellationRequested)
                    {
                        completion.TrySetCanceled(token);
                    }
                    else
                    {
                        completion.TrySetCanceled(CancellationToken.None);
                    }
                });

            if (!string.IsNullOrWhiteSpace(request.ExcludedControlPath))
            {
                activeOperation.WithControlsExcluding(request.ExcludedControlPath);
            }

            using (CancellationTokenRegistration registration =
                   token.RegisterWithoutCaptureExecutionContext(CancelCurrent))
            {
                try
                {
                    activeOperation.Start();
                    InputRebindResult result = await completion.Task;
                    SaveOverrides();
                    return result;
                }
                finally
                {
                    activeOperation?.Dispose();
                    activeOperation = null;
                    if (mapWasEnabled)
                    {
                        map.Enable();
                    }
                }
            }
        }

        public void CancelCurrent()
        {
            activeOperation?.Cancel();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            activeOperation?.Cancel();
            activeOperation?.Dispose();
            activeOperation = null;
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(InputRebindingService));
            }
        }
    }
}
