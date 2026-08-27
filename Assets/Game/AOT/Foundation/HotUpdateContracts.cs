using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Foundation
{
    /// <summary>
    /// AOT 与热更新业务唯一共享的固定入口契约。
    /// </summary>
    public interface IHotUpdateEntry
    {
        UniTask InitializeAsync(IGameContext context, CancellationToken token);

        UniTask EnterGameAsync(CancellationToken token);

        void Tick(float deltaTime);

        void LateTick(float deltaTime);

        UniTask ShutdownAsync(CancellationToken token);
    }

    /// <summary>
    /// 集中保存 AOT 反射装载热更新入口所需的全部固定标识。
    /// </summary>
    public static class HotUpdateEntryDescriptor
    {
        public const string AssemblyName = "TGF.Game.HotUpdate.Entry";
        public const string TypeName = "TGF.Game.HotUpdate.Entry.FrameworkHotUpdateEntry";
        public const string CodePackageDescriptorAddress = "code:manifest/code-package";
        public const string DemoProbeMethodName = "GetCodeBehaviorVersion";

        public static AssetId CodePackageDescriptorAssetId =>
            new AssetId(CodePackageDescriptorAddress);
    }
}
