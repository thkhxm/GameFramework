using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// 串行化面板生命周期，统一负责注册、覆盖、返回、缓存、取消和资源释放。
    /// </summary>
    public sealed class UiService : IUIService
    {
        private readonly UiRoot root;
        private readonly IUiPanelFactory factory;
        private readonly Dictionary<UiPanelId, PanelRecord> records =
            new Dictionary<UiPanelId, PanelRecord>();
        private readonly List<PanelRecord> openHistory = new List<PanelRecord>();
        private readonly SemaphoreSlim operationGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private int openOrder;
        private bool disposed;
        private bool resourcesReleased;

        public UiService(UiRoot root, IUiPanelFactory factory)
        {
            this.root = root != null ? root : throw new ArgumentNullException(nameof(root));
            this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
            root.EnsureHierarchy();
        }

        public void Register(UiPanelRegistration registration)
        {
            ThrowIfDisposed();
            if (registration == null)
            {
                throw new ArgumentNullException(nameof(registration));
            }

            if (records.ContainsKey(registration.Id))
            {
                throw new InvalidOperationException($"面板已注册：{registration.Id}。");
            }

            records.Add(registration.Id, new PanelRecord(registration));
        }

        public bool IsRegistered(UiPanelId panelId)
        {
            ThrowIfDisposed();
            return records.ContainsKey(panelId);
        }

        public async UniTask<IUiPanel> OpenAsync(UiOpenContext context, CancellationToken token)
        {
            ThrowIfDisposed();
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            using (CancellationTokenSource linked =
                   CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token))
            {
                await operationGate.WaitAsync(linked.Token);
                try
                {
                    ThrowIfDisposed();
                    if (!records.TryGetValue(context.PanelId, out PanelRecord record))
                    {
                        throw new KeyNotFoundException($"面板未注册：{context.PanelId}。");
                    }

                    if (record.State == UiPanelState.Open || record.State == UiPanelState.Covered)
                    {
                        return record.Lease.Panel;
                    }

                    return await OpenRecordAsync(record, context, linked.Token);
                }
                finally
                {
                    operationGate.Release();
                }
            }
        }

        public async UniTask<bool> CloseAsync(UiPanelId panelId, CancellationToken token)
        {
            ThrowIfDisposed();
            using (CancellationTokenSource linked =
                   CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token))
            {
                await operationGate.WaitAsync(linked.Token);
                try
                {
                    if (!records.TryGetValue(panelId, out PanelRecord record)
                        || (record.State != UiPanelState.Open && record.State != UiPanelState.Covered))
                    {
                        return false;
                    }

                    await CloseRecordAsync(record, linked.Token);
                    return true;
                }
                finally
                {
                    operationGate.Release();
                }
            }
        }

        public async UniTask<bool> BackAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            using (CancellationTokenSource linked =
                   CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token))
            {
                await operationGate.WaitAsync(linked.Token);
                try
                {
                    for (int index = openHistory.Count - 1; index >= 0; index--)
                    {
                        PanelRecord record = openHistory[index];
                        if (record.Registration.ClosesOnBack
                            && (record.State == UiPanelState.Open || record.State == UiPanelState.Covered))
                        {
                            await CloseRecordAsync(record, linked.Token);
                            return true;
                        }
                    }

                    return false;
                }
                finally
                {
                    operationGate.Release();
                }
            }
        }

        public async UniTask CloseAllAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            using (CancellationTokenSource linked =
                   CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token))
            {
                await operationGate.WaitAsync(linked.Token);
                try
                {
                    while (openHistory.Count > 0)
                    {
                        PanelRecord record = openHistory[openHistory.Count - 1];
                        if (record.State == UiPanelState.Open || record.State == UiPanelState.Covered)
                        {
                            await CloseRecordAsync(record, linked.Token);
                        }
                        else
                        {
                            openHistory.RemoveAt(openHistory.Count - 1);
                        }
                    }
                }
                finally
                {
                    operationGate.Release();
                }
            }
        }

        public IReadOnlyList<UiPanelSnapshot> GetSnapshot()
        {
            ThrowIfDisposed();
            return records.Values
                .OrderBy(record => record.Registration.Layer)
                .ThenBy(record => record.OpenOrder)
                .Select(record => new UiPanelSnapshot(
                    record.Registration.Id,
                    record.Registration.Layer,
                    record.State,
                    record.OpenOrder))
                .ToArray();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            lifetime.Cancel();
            if (operationGate.Wait(0))
            {
                try
                {
                    ReleaseAllRecords();
                }
                finally
                {
                    operationGate.Release();
                }

                return;
            }

            ReleaseWhenIdleAsync().Forget(Debug.LogException);
        }

        private async UniTask ReleaseWhenIdleAsync()
        {
            await operationGate.WaitAsync();
            try
            {
                ReleaseAllRecords();
            }
            finally
            {
                operationGate.Release();
            }
        }

        private void ReleaseAllRecords()
        {
            if (resourcesReleased)
            {
                return;
            }

            resourcesReleased = true;
            foreach (PanelRecord record in records.Values)
            {
                ReleaseRecord(record);
            }

            openHistory.Clear();
            records.Clear();
        }

        private async UniTask<IUiPanel> OpenRecordAsync(
            PanelRecord record,
            UiOpenContext context,
            CancellationToken token)
        {
            bool createdNow = false;
            PanelRecord covered = null;
            try
            {
                if (record.Lease == null)
                {
                    CreateHost(record);
                    record.Lease = await factory.CreateAsync(
                        record.Registration,
                        record.PanelContainer,
                        token);
                    createdNow = true;
                    if (record.Lease == null || record.Lease.Panel == null)
                    {
                        throw new InvalidOperationException(
                            $"面板工厂未返回有效租约：{record.Registration.Id}。");
                    }

                    if (record.Lease.Panel.Id != record.Registration.Id)
                    {
                        throw new InvalidOperationException(
                            $"面板实例标识 {record.Lease.Panel.Id} 与注册标识 {record.Registration.Id} 不一致。");
                    }

                    await record.Lease.Panel.OnCreateAsync(context, token);
                }

                if (record.Host != null)
                {
                    record.Host.SetActive(true);
                    record.Host.transform.SetAsLastSibling();
                }

                if (record.Registration.CoversPrevious)
                {
                    covered = FindTopVisible(record);
                    if (covered != null)
                    {
                        await covered.Lease.Panel.OnCoverAsync(token);
                        covered.State = UiPanelState.Covered;
                    }
                }

                record.CoveredRecord = covered;
                record.State = UiPanelState.Opening;
                await record.Lease.Panel.OnOpenAsync(context, token);
                record.LastContext = context;
                record.State = UiPanelState.Open;
                record.OpenOrder = ++openOrder;
                openHistory.Remove(record);
                openHistory.Add(record);
                return record.Lease.Panel;
            }
            catch
            {
                if (covered != null && covered.State == UiPanelState.Covered)
                {
                    await TryRevealAfterFailureAsync(covered);
                }

                if (createdNow || record.Registration.CachePolicy == UiCachePolicy.DestroyOnClose)
                {
                    ReleaseRecord(record);
                    record.State = UiPanelState.Registered;
                }
                else
                {
                    record.Lease?.Panel.ResetForCache();
                    if (record.Host != null)
                    {
                        record.Host.SetActive(false);
                    }

                    record.State = UiPanelState.Cached;
                }

                record.CoveredRecord = null;
                throw;
            }
        }

        private async UniTask CloseRecordAsync(PanelRecord record, CancellationToken token)
        {
            UiPanelState previousState = record.State;
            record.State = UiPanelState.Closing;
            try
            {
                await record.Lease.Panel.OnCloseAsync(token);
            }
            catch
            {
                await TryRestoreAfterCloseFailureAsync(record, previousState);
                throw;
            }

            openHistory.Remove(record);
            PanelRecord covered = record.CoveredRecord;
            record.CoveredRecord = null;
            if (record.Registration.CachePolicy == UiCachePolicy.RetainInstance)
            {
                record.Lease.Panel.ResetForCache();
                if (record.Host != null)
                {
                    record.Host.SetActive(false);
                }

                record.State = UiPanelState.Cached;
            }
            else
            {
                ReleaseRecord(record);
                record.State = UiPanelState.Registered;
            }

            if (covered != null && covered.Lease != null && covered.State == UiPanelState.Covered)
            {
                try
                {
                    await covered.Lease.Panel.OnRevealAsync(token);
                    covered.State = UiPanelState.Open;
                }
                catch
                {
                    covered.State = UiPanelState.Faulted;
                    throw;
                }
            }
        }

        private static async UniTask TryRestoreAfterCloseFailureAsync(
            PanelRecord record,
            UiPanelState previousState)
        {
            record.State = previousState;
            try
            {
                if (previousState == UiPanelState.Open && record.LastContext != null)
                {
                    await record.Lease.Panel.OnOpenAsync(
                        record.LastContext,
                        CancellationToken.None);
                }
                else if (previousState == UiPanelState.Covered)
                {
                    await record.Lease.Panel.OnCoverAsync(CancellationToken.None);
                }
            }
            catch
            {
                record.State = UiPanelState.Faulted;
            }
        }

        private PanelRecord FindTopVisible(PanelRecord excluded)
        {
            for (int index = openHistory.Count - 1; index >= 0; index--)
            {
                PanelRecord candidate = openHistory[index];
                if (!ReferenceEquals(candidate, excluded) && candidate.State == UiPanelState.Open)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static async UniTask TryRevealAfterFailureAsync(PanelRecord record)
        {
            try
            {
                await record.Lease.Panel.OnRevealAsync(CancellationToken.None);
                record.State = UiPanelState.Open;
            }
            catch
            {
                record.State = UiPanelState.Faulted;
            }
        }

        private void CreateHost(PanelRecord record)
        {
            RectTransform layerRoot = root.GetLayer(record.Registration.Layer);
            var host = new GameObject(record.Registration.Id.Value + "Host", typeof(RectTransform));
            var hostRect = host.GetComponent<RectTransform>();
            hostRect.SetParent(layerRoot, false);
            Stretch(hostRect);

            if (record.Registration.UsesMask)
            {
                var mask = new GameObject("Mask", typeof(RectTransform), typeof(Image));
                var maskRect = mask.GetComponent<RectTransform>();
                maskRect.SetParent(hostRect, false);
                Stretch(maskRect);
                Image image = mask.GetComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0.55f);
                image.raycastTarget = true;
            }

            var panelContainer = new GameObject("Panel", typeof(RectTransform));
            var panelRect = panelContainer.GetComponent<RectTransform>();
            panelRect.SetParent(hostRect, false);
            Stretch(panelRect);
            record.Host = host;
            record.PanelContainer = panelRect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private static void ReleaseRecord(PanelRecord record)
        {
            record.Lease?.Dispose();
            record.Lease = null;
            if (record.Host != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(record.Host);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(record.Host);
                }
            }

            record.Host = null;
            record.PanelContainer = null;
            record.LastContext = null;
            record.CoveredRecord = null;
            record.OpenOrder = 0;
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(UiService));
            }
        }

        private sealed class PanelRecord
        {
            public PanelRecord(UiPanelRegistration registration)
            {
                Registration = registration;
                State = UiPanelState.Registered;
            }

            public UiPanelRegistration Registration { get; }

            public UiPanelState State { get; set; }

            public IUiPanelLease Lease { get; set; }

            public GameObject Host { get; set; }

            public RectTransform PanelContainer { get; set; }

            public UiOpenContext LastContext { get; set; }

            public PanelRecord CoveredRecord { get; set; }

            public int OpenOrder { get; set; }
        }
    }
}
