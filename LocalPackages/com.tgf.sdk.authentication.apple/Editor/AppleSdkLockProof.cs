using System;
using System.IO;
using UnityEditor.Build;
using UnityEngine;

namespace TGF.Game.SDK.Authentication.Apple.Editor
{
    /// <summary>
    /// Apple 包只接受由受控 SDK 同步器生成的锁证明，不根据 define 或包名猜测选择状态。
    /// </summary>
    public sealed class AppleSdkLockProof
    {
        public const string LockPathEnvironmentVariable = "TGF_SDK_LOCK_PATH";
        public const string SelectionIdEnvironmentVariable = "TGF_SDK_SELECTION_ID";
        public const string GraphSha256EnvironmentVariable = "TGF_SDK_GRAPH_SHA256";
        public const string AppleNodeId = "sdk.authentication.apple";

        private const long MaximumLockFileBytes = 1024 * 1024;

        private AppleSdkLockProof(string selectionId, string sdkGraphSha256)
        {
            SelectionId = selectionId;
            SdkGraphSha256 = sdkGraphSha256;
        }

        public string SelectionId { get; }

        public string SdkGraphSha256 { get; }

        public static AppleSdkLockProof RequireSelectedFromEnvironment()
        {
            var lockPath = Environment.GetEnvironmentVariable(LockPathEnvironmentVariable);
            var selectionId = Environment.GetEnvironmentVariable(SelectionIdEnvironmentVariable);
            var graphSha256 = Environment.GetEnvironmentVariable(GraphSha256EnvironmentVariable);
            if (string.IsNullOrWhiteSpace(lockPath)
                || string.IsNullOrWhiteSpace(selectionId)
                || string.IsNullOrWhiteSpace(graphSha256))
            {
                throw new BuildFailedException(
                    "Apple SDK 构建缺少锁证明、选择 ID 或依赖图摘要，已拒绝导出。"
                );
            }

            string contents;
            try
            {
                var resolvedPath = Path.GetFullPath(lockPath);
                var fileInfo = new FileInfo(resolvedPath);
                if (!fileInfo.Exists || fileInfo.Length <= 0 || fileInfo.Length > MaximumLockFileBytes)
                {
                    throw new BuildFailedException("Apple SDK 锁证明不存在或长度无效，已拒绝导出。");
                }

                contents = File.ReadAllText(resolvedPath);
            }
            catch (BuildFailedException)
            {
                throw;
            }
            catch (Exception)
            {
                throw new BuildFailedException("Apple SDK 锁证明不可读取，已拒绝导出。");
            }

            if (!TryCreate(contents, selectionId, graphSha256, out var proof, out var error))
            {
                throw new BuildFailedException(error);
            }

            return proof;
        }

        public static bool TryCreate(
            string lockJson,
            string expectedSelectionId,
            string expectedGraphSha256,
            out AppleSdkLockProof proof,
            out string error)
        {
            proof = null;
            error = string.Empty;
            if (!IsSafeOpaqueIdentifier(expectedSelectionId)
                || !IsLowerSha256(expectedGraphSha256)
                || string.IsNullOrWhiteSpace(lockJson))
            {
                error = "Apple SDK 锁证明环境值格式无效，已拒绝导出。";
                return false;
            }

            SdkLockDocument document;
            try
            {
                document = JsonUtility.FromJson<SdkLockDocument>(lockJson);
            }
            catch (Exception)
            {
                error = "Apple SDK 锁证明不是有效 JSON，已拒绝导出。";
                return false;
            }

            if (document == null
                || !string.Equals(
                    document.selectionId,
                    expectedSelectionId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    document.sdkGraphSha256,
                    expectedGraphSha256,
                    StringComparison.Ordinal)
                || !string.Equals(document.target, "ios", StringComparison.Ordinal)
                || document.nodes == null)
            {
                error = "Apple SDK 锁证明与当前选择、图摘要或 iOS 目标不一致，已拒绝导出。";
                return false;
            }

            var appleNodeCount = 0;
            for (var index = 0; index < document.nodes.Length; index++)
            {
                var node = document.nodes[index];
                if (node != null && string.Equals(node.id, AppleNodeId, StringComparison.Ordinal))
                {
                    appleNodeCount++;
                }
            }

            if (appleNodeCount != 1)
            {
                error = "Apple SDK 锁证明未唯一声明认证节点，已拒绝导出。";
                return false;
            }

            proof = new AppleSdkLockProof(document.selectionId, document.sdkGraphSha256);
            return true;
        }

        private static bool IsSafeOpaqueIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256)
            {
                return false;
            }

            return value.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;
        }

        private static bool IsLowerSha256(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if ((character < '0' || character > '9')
                    && (character < 'a' || character > 'f'))
                {
                    return false;
                }
            }

            return true;
        }

        [Serializable]
        private sealed class SdkLockDocument
        {
            public string selectionId;
            public string sdkGraphSha256;
            public string target;
            public SdkLockNode[] nodes;
        }

        [Serializable]
        private sealed class SdkLockNode
        {
            public string id;
        }
    }
}
