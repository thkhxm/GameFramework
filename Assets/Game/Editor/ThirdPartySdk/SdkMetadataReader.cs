using System;
using System.Collections.Generic;
using System.IO;

namespace TGF.Game.Editor.ThirdPartySdk
{
    internal static class SdkMetadataReader
    {
        private static readonly HashSet<string> PhaseOneProviderIds =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "apple",
                "firebase",
                "google-mobile-ads",
                "play-games",
            };

        public static SdkLockModel ReadLock(string path)
        {
            var root = SdkStrictJson.ParseFile(path, true);
            var model = new SdkLockModel
            {
                SchemaVersion = root.RequireProperty("schemaVersion", "$")
                    .RequireInt32("$.schemaVersion"),
                ResolverVersion = ReadString(root, "resolverVersion", "$"),
                CatalogId = ReadString(root, "catalogId", "$"),
                CatalogSha256 = ReadSha(root, "catalogSha256", "$"),
                SelectionId = ReadString(root, "selectionId", "$"),
                SelectionSha256 = ReadSha(root, "selectionSha256", "$"),
                Target = ReadString(root, "target", "$"),
                SdkGraphSha256 = ReadSha(root, "sdkGraphSha256", "$"),
                Nodes = ReadLockNodes(root.RequireProperty("nodes", "$")),
                ManifestDependencies = ReadManifestDependencies(
                    root.RequireProperty("manifestDependencies", "$"),
                    "$.manifestDependencies"),
                Composition = ReadComposition(
                    root.RequireProperty("composition", "$"),
                    "$.composition"),
            };
            if (model.SchemaVersion != 1)
            {
                throw new InvalidDataException(
                    $"不支持 SDK lock schemaVersion：{model.SchemaVersion}。");
            }

            SdkProjectPaths.RequireStableId(model.CatalogId, "lock.catalogId");
            SdkProjectPaths.RequireStableId(model.SelectionId, "lock.selectionId");
            RequireTarget(model.Target, "lock.target");
            return model;
        }

        public static SdkCatalogModel ReadCatalog(string path)
        {
            var root = SdkStrictJson.ParseFile(path, true);
            var nodesValue = root.RequireProperty("nodes", "$catalog")
                .RequireArray("$catalog.nodes");
            var nodes = new SdkCatalogNodeModel[nodesValue.Count];
            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < nodes.Length; index++)
            {
                var pathPrefix = $"$catalog.nodes[{index}]";
                var value = nodesValue[index];
                var nodeType = ReadString(value, "nodeType", pathPrefix);
                var node = new SdkCatalogNodeModel
                {
                    Id = ReadString(value, "id", pathPrefix),
                    NodeType = nodeType,
                    Capability = ReadNullableString(value, "capability", pathPrefix),
                    ProviderId = ReadNullableString(value, "providerId", pathPrefix),
                    Version = ReadString(value, "version", pathPrefix),
                    ManifestDependency = ReadOptionalManifestDependency(
                        value.RequireProperty("manifestDependency", pathPrefix),
                        pathPrefix + ".manifestDependency"),
                    Composition = ReadOptionalComposition(
                        value.RequireProperty("composition", pathPrefix),
                        pathPrefix + ".composition"),
                };
                if (!nodeIds.Add(node.Id))
                {
                    throw new InvalidDataException(
                        $"catalog 包含重复节点：{node.Id}。");
                }

                if (string.Equals(nodeType, "provider", StringComparison.Ordinal))
                {
                    if (node.Composition == null
                        || !PhaseOneProviderIds.Contains(node.ProviderId))
                    {
                        throw new InvalidDataException(
                            $"catalog 包含一期未冻结的 provider：{node.Id}/{node.ProviderId}。");
                    }
                }

                nodes[index] = node;
            }

            var model = new SdkCatalogModel
            {
                CatalogId = ReadString(root, "catalogId", "$catalog"),
                ResolverVersion = ReadString(root, "resolverVersion", "$catalog"),
                ManagedPackagePrefixes = ReadStringArray(
                    root.RequireProperty("managedPackagePrefixes", "$catalog"),
                    "$catalog.managedPackagePrefixes",
                    false),
                Nodes = nodes,
            };
            SdkProjectPaths.RequireStableId(model.CatalogId, "catalog.catalogId");
            return model;
        }

        public static SdkSelectionModel ReadSelection(string path)
        {
            var root = SdkStrictJson.ParseFile(path, true);
            var selectionId = ReadString(root, "selectionId", "$selection");
            var target = ReadString(root, "target", "$selection");
            var selectedNodes = ReadStringArray(
                root.RequireProperty("selectedNodes", "$selection"),
                "$selection.selectedNodes",
                true);
            var configRoot = root.RequireProperty("configRefs", "$selection")
                .RequireObject("$selection.configRefs");
            var configRefs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in configRoot)
            {
                SdkProjectPaths.RequireStableId(pair.Key, "selection.configRefs key");
                configRefs.Add(
                    pair.Key,
                    pair.Value.RequireString($"$selection.configRefs.{pair.Key}"));
            }

            var selectedSet = new HashSet<string>(selectedNodes, StringComparer.Ordinal);
            foreach (var nodeId in selectedNodes)
            {
                if (!configRefs.ContainsKey(nodeId))
                {
                    throw new InvalidDataException(
                        $"非默认 selection 缺少 provider 配置引用：{nodeId}。");
                }
            }

            foreach (var nodeId in configRefs.Keys)
            {
                if (!selectedSet.Contains(nodeId))
                {
                    throw new InvalidDataException(
                        $"selection 配置引用指向未选择 provider：{nodeId}。");
                }
            }

            SdkProjectPaths.RequireStableId(selectionId, "selection.selectionId");
            RequireTarget(target, "selection.target");
            return new SdkSelectionModel
            {
                SelectionId = selectionId,
                Target = target,
                SelectedNodes = selectedNodes,
                ConfigurationReferences = configRefs,
            };
        }

        private static SdkLockNodeModel[] ReadLockNodes(SdkJsonValue value)
        {
            var values = value.RequireArray("$.nodes");
            var result = new SdkLockNodeModel[values.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Count; index++)
            {
                var path = $"$.nodes[{index}]";
                var node = new SdkLockNodeModel
                {
                    Id = ReadString(values[index], "id", path),
                    NodeType = ReadString(values[index], "nodeType", path),
                    Capability = ReadNullableString(values[index], "capability", path),
                    ProviderId = ReadNullableString(values[index], "providerId", path),
                    Version = ReadString(values[index], "version", path),
                    Platforms = ReadStringArray(
                        values[index].RequireProperty("platforms", path),
                        path + ".platforms",
                        false),
                    Dependencies = ReadStringArray(
                        values[index].RequireProperty("dependencies", path),
                        path + ".dependencies",
                        true),
                    RequiredBy = ReadStringArray(
                        values[index].RequireProperty("requiredBy", path),
                        path + ".requiredBy",
                        false),
                    Claims = ReadClaims(
                        values[index].RequireProperty("claims", path),
                        path + ".claims"),
                };
                if (!ids.Add(node.Id))
                {
                    throw new InvalidDataException($"SDK lock 包含重复节点：{node.Id}。");
                }

                result[index] = node;
            }

            return result;
        }

        private static SdkClaimModel[] ReadClaims(SdkJsonValue value, string jsonPath)
        {
            var values = value.RequireArray(jsonPath);
            var result = new SdkClaimModel[values.Count];
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Count; index++)
            {
                var path = $"{jsonPath}[{index}]";
                var claim = new SdkClaimModel
                {
                    Id = ReadString(values[index], "id", path),
                    Kind = ReadString(values[index], "kind", path),
                    Version = ReadString(values[index], "version", path),
                    Source = ReadString(values[index], "source", path),
                    Sha256 = ReadNullableSha(values[index], "sha256", path),
                };
                if (!keys.Add(claim.Kind + "\0" + claim.Id))
                {
                    throw new InvalidDataException(
                        $"SDK lock 节点包含重复 claim：{claim.Kind}/{claim.Id}。");
                }

                result[index] = claim;
            }

            return result;
        }

        private static SdkManifestDependencyModel[] ReadManifestDependencies(
            SdkJsonValue value,
            string jsonPath)
        {
            var values = value.RequireArray(jsonPath);
            var result = new SdkManifestDependencyModel[values.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Count; index++)
            {
                var path = $"{jsonPath}[{index}]";
                var dependency = ReadManifestDependency(values[index], path);
                if (!ids.Add(dependency.PackageId))
                {
                    throw new InvalidDataException(
                        $"SDK lock 包含重复 manifest 包：{dependency.PackageId}。");
                }

                result[index] = dependency;
            }

            return result;
        }

        private static SdkManifestDependencyModel ReadManifestDependency(
            SdkJsonValue value,
            string jsonPath)
        {
            return new SdkManifestDependencyModel
            {
                PackageId = ReadString(value, "packageId", jsonPath),
                Value = ReadString(value, "value", jsonPath),
                RequiredBy = value.TryGetProperty("requiredBy", out var requiredBy)
                    ? ReadStringArray(requiredBy, jsonPath + ".requiredBy", false)
                    : Array.Empty<string>(),
            };
        }

        private static SdkManifestDependencyModel ReadOptionalManifestDependency(
            SdkJsonValue value,
            string jsonPath)
        {
            return value.Kind == SdkJsonKind.Null
                ? null
                : ReadManifestDependency(value, jsonPath);
        }

        private static SdkCompositionEntryModel[] ReadComposition(
            SdkJsonValue value,
            string jsonPath)
        {
            var values = value.RequireArray(jsonPath);
            var result = new SdkCompositionEntryModel[values.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Count; index++)
            {
                var entry = ReadCompositionEntry(
                    values[index],
                    $"{jsonPath}[{index}]");
                if (!ids.Add(entry.NodeId))
                {
                    throw new InvalidDataException(
                        $"SDK lock 包含重复 Composition 节点：{entry.NodeId}。");
                }

                if (!PhaseOneProviderIds.Contains(entry.ProviderId))
                {
                    throw new InvalidDataException(
                        $"SDK lock 包含一期未冻结的 provider：{entry.ProviderId}。");
                }

                result[index] = entry;
            }

            return result;
        }

        private static SdkCompositionEntryModel ReadOptionalComposition(
            SdkJsonValue value,
            string jsonPath)
        {
            return value.Kind == SdkJsonKind.Null
                ? null
                : ReadCompositionEntry(value, jsonPath);
        }

        private static SdkCompositionEntryModel ReadCompositionEntry(
            SdkJsonValue value,
            string jsonPath)
        {
            return new SdkCompositionEntryModel
            {
                NodeId = value.TryGetProperty("nodeId", out var nodeId)
                    ? nodeId.RequireString(jsonPath + ".nodeId")
                    : null,
                Capability = ReadString(value, "capability", jsonPath),
                ProviderId = ReadString(value, "providerId", jsonPath),
                AdapterAssembly = ReadString(value, "adapterAssembly", jsonPath),
                FactoryType = ReadString(value, "factoryType", jsonPath),
            };
        }

        private static string[] ReadStringArray(
            SdkJsonValue value,
            string jsonPath,
            bool allowEmpty)
        {
            var values = value.RequireArray(jsonPath);
            if (!allowEmpty && values.Count == 0)
            {
                throw new InvalidDataException($"{jsonPath} 不得为空。");
            }

            var result = new string[values.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Count; index++)
            {
                result[index] = values[index].RequireString($"{jsonPath}[{index}]");
                if (!seen.Add(result[index]))
                {
                    throw new InvalidDataException(
                        $"{jsonPath} 包含重复值：{result[index]}。");
                }
            }

            return result;
        }

        private static string ReadString(
            SdkJsonValue parent,
            string name,
            string jsonPath)
        {
            return parent.RequireProperty(name, jsonPath)
                .RequireString(jsonPath + "." + name);
        }

        private static string ReadNullableString(
            SdkJsonValue parent,
            string name,
            string jsonPath)
        {
            return parent.RequireProperty(name, jsonPath)
                .ReadNullableString(jsonPath + "." + name);
        }

        private static string ReadSha(
            SdkJsonValue parent,
            string name,
            string jsonPath)
        {
            return SdkProjectPaths.RequireSha256(
                ReadString(parent, name, jsonPath),
                jsonPath + "." + name);
        }

        private static string ReadNullableSha(
            SdkJsonValue parent,
            string name,
            string jsonPath)
        {
            var value = parent.RequireProperty(name, jsonPath)
                .ReadNullableString(jsonPath + "." + name);
            return value == null
                ? null
                : SdkProjectPaths.RequireSha256(value, jsonPath + "." + name);
        }

        private static void RequireTarget(string target, string field)
        {
            switch (target)
            {
                case "any":
                case "android":
                case "ios":
                case "windows":
                case "macos":
                case "linux":
                case "webgl":
                    return;
                default:
                    throw new InvalidDataException(
                        $"{field} 包含未知平台：{target}。");
            }
        }
    }
}
