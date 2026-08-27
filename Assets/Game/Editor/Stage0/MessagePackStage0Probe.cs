using System;
using MessagePack;
using MessagePack.Resolvers;
using MessagePack.Unity;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.Stage0
{
    /// <summary>
    /// 用于验证 MessagePack 源生成器、AOT 解析器和 Unity 类型扩展的样例数据。
    /// </summary>
    [MessagePackObject]
    public sealed class MessagePackStage0Dto
    {
        [Key(0)]
        public int SchemaVersion { get; set; }

        [Key(1)]
        public string DisplayName { get; set; } = string.Empty;
    }

    /// <summary>
    /// 仅收录当前程序集显式标记类型的源生成解析器。
    /// </summary>
    [GeneratedMessagePackResolver]
    public partial class Stage0GeneratedMessagePackResolver
    {
    }

    /// <summary>
    /// 提供阶段零 MessagePack 实际序列化验证入口。
    /// </summary>
    public static class MessagePackStage0Probe
    {
        /// <summary>
        /// 执行源生成格式化器与 Unity 类型扩展的往返验证。
        /// </summary>
        [MenuItem("TGF/Game Framework/阶段 0/验证 MessagePack")]
        public static void Run()
        {
            var generatedResolver = Stage0GeneratedMessagePackResolver.Instance;
            if (generatedResolver.GetFormatter<MessagePackStage0Dto>() == null)
            {
                throw new InvalidOperationException("MessagePack 源生成解析器未包含阶段零样例数据格式化器。");
            }

            var generatedOptions = MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(generatedResolver, StandardResolver.Instance))
                .WithSecurity(MessagePackSecurity.UntrustedData);
            var source = new MessagePackStage0Dto
            {
                SchemaVersion = 1,
                DisplayName = "阶段零",
            };
            var bytes = MessagePackSerializer.Serialize(source, generatedOptions);
            var restored = MessagePackSerializer.Deserialize<MessagePackStage0Dto>(bytes, generatedOptions);

            if (restored.SchemaVersion != source.SchemaVersion || !string.Equals(restored.DisplayName, source.DisplayName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("MessagePack 源生成格式化器往返结果不一致。");
            }

            var vectorSource = new Vector3(1.25f, -2.5f, 8.75f);
            var unityOptions = MessagePackSerializerOptions.Standard
                .WithResolver(UnityResolver.InstanceWithStandardResolver)
                .WithSecurity(MessagePackSecurity.UntrustedData);
            var vectorBytes = MessagePackSerializer.Serialize(vectorSource, unityOptions);
            var vectorRestored = MessagePackSerializer.Deserialize<Vector3>(vectorBytes, unityOptions);
            if (vectorRestored != vectorSource)
            {
                throw new InvalidOperationException("MessagePack Unity 类型扩展往返结果不一致。");
            }

            Debug.Log($"[FRAMEWORK_MESSAGEPACK_READY] DTO 字节数={bytes.Length}，Vector3 字节数={vectorBytes.Length}。");
        }
    }
}
