using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Presentation.Effects;
using UnityEngine;

namespace TGF.Game.Presentation.UI
{
    public readonly struct UiPanelId : IEquatable<UiPanelId>
    {
        public UiPanelId(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(UiPanelId other) =>
            string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is UiPanelId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value ?? string.Empty;

        public static bool operator ==(UiPanelId left, UiPanelId right) => left.Equals(right);

        public static bool operator !=(UiPanelId left, UiPanelId right) => !left.Equals(right);
    }

    /// <summary>
    /// 固定八层 UI，排序值由底到顶保持稳定。
    /// </summary>
    public enum UiLayer
    {
        Background = 0,
        Normal = 1,
        Fixed = 2,
        Popup = 3,
        Alert = 4,
        Loading = 5,
        Toast = 6,
        Debug = 7,
    }

    public enum UiCachePolicy
    {
        DestroyOnClose = 0,
        RetainInstance = 1,
    }

    public enum UiPanelState
    {
        Registered = 0,
        Opening = 1,
        Open = 2,
        Covered = 3,
        Closing = 4,
        Cached = 5,
        Faulted = 6,
    }

    /// <summary>
    /// 打开参数在构造时复制，避免生命周期中被外部修改。
    /// </summary>
    public sealed class UiOpenContext
    {
        private readonly IReadOnlyDictionary<string, string> arguments;

        public UiOpenContext(
            UiPanelId panelId,
            IReadOnlyDictionary<string, string> arguments = null,
            object payload = null)
        {
            if (!panelId.IsValid)
            {
                throw new ArgumentException("面板标识不能为空。", nameof(panelId));
            }

            PanelId = panelId;
            Payload = payload;
            var copy = new Dictionary<string, string>(StringComparer.Ordinal);
            if (arguments != null)
            {
                foreach (KeyValuePair<string, string> pair in arguments)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                    {
                        throw new ArgumentException("面板参数键不能为空。", nameof(arguments));
                    }

                    copy.Add(pair.Key, pair.Value ?? string.Empty);
                }
            }

            this.arguments = copy;
        }

        public UiPanelId PanelId { get; }

        public IReadOnlyDictionary<string, string> Arguments => arguments;

        /// <summary>
        /// Payload 只用于同进程短生命周期数据，不得作为存档或网络状态。
        /// </summary>
        public object Payload { get; }

        public bool TryGetArgument(string key, out string value) => arguments.TryGetValue(key, out value);
    }

    public sealed class UiPanelRegistration
    {
        public UiPanelRegistration(
            UiPanelId id,
            AssetId prefabAssetId,
            UiLayer layer,
            UiCachePolicy cachePolicy,
            bool closesOnBack,
            bool coversPrevious,
            bool usesMask)
        {
            if (!id.IsValid)
            {
                throw new ArgumentException("面板标识不能为空。", nameof(id));
            }

            if (!prefabAssetId.IsValid)
            {
                throw new ArgumentException("面板资源标识不能为空。", nameof(prefabAssetId));
            }

            Id = id;
            PrefabAssetId = prefabAssetId;
            Layer = layer;
            CachePolicy = cachePolicy;
            ClosesOnBack = closesOnBack;
            CoversPrevious = coversPrevious;
            UsesMask = usesMask;
        }

        public UiPanelId Id { get; }

        public AssetId PrefabAssetId { get; }

        public UiLayer Layer { get; }

        public UiCachePolicy CachePolicy { get; }

        public bool ClosesOnBack { get; }

        public bool CoversPrevious { get; }

        public bool UsesMask { get; }
    }

    public readonly struct UiPanelSnapshot
    {
        public UiPanelSnapshot(UiPanelId id, UiLayer layer, UiPanelState state, int openOrder)
        {
            Id = id;
            Layer = layer;
            State = state;
            OpenOrder = openOrder;
        }

        public UiPanelId Id { get; }

        public UiLayer Layer { get; }

        public UiPanelState State { get; }

        public int OpenOrder { get; }
    }

    public interface IUiPanel
    {
        UiPanelId Id { get; }

        RectTransform Root { get; }

        bool IsCreated { get; }

        UniTask OnCreateAsync(UiOpenContext context, CancellationToken token);

        UniTask OnOpenAsync(UiOpenContext context, CancellationToken token);

        UniTask OnCoverAsync(CancellationToken token);

        UniTask OnRevealAsync(CancellationToken token);

        UniTask OnCloseAsync(CancellationToken token);

        void ResetForCache();

        void Release();
    }

    /// <summary>
    /// 由工厂在发布面板前完成一次性运行时绑定。
    /// </summary>
    public interface IUiPanelBinding
    {
        void Bind(UiPanelId panelId);
    }

    public interface IUiPanelTransitionBinding
    {
        void BindTransitions(IViewTransitionService transitionService);
    }

    public interface IUiPanelLease : IDisposable
    {
        IUiPanel Panel { get; }

        GameObject Instance { get; }

        bool IsReleased { get; }
    }

    public interface IUiPanelFactory
    {
        UniTask<IUiPanelLease> CreateAsync(
            UiPanelRegistration registration,
            Transform parent,
            CancellationToken token);
    }

    public interface IUIService : IDisposable
    {
        void Register(UiPanelRegistration registration);

        bool IsRegistered(UiPanelId panelId);

        UniTask<IUiPanel> OpenAsync(UiOpenContext context, CancellationToken token);

        UniTask<bool> CloseAsync(UiPanelId panelId, CancellationToken token);

        UniTask<bool> BackAsync(CancellationToken token);

        UniTask CloseAllAsync(CancellationToken token);

        IReadOnlyList<UiPanelSnapshot> GetSnapshot();
    }
}
