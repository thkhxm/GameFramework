using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using TGF.Game.Foundation;

namespace TGF.Game.Resource
{
    public enum CodePackageFileKind
    {
        HotUpdateAssembly = 0,
        Symbols = 1,
        AotMetadata = 2,
    }

    [Serializable]
    public sealed class CodePackageFileDescriptor
    {
        public string address = string.Empty;
        public string relativePath = string.Empty;
        public string sha256 = string.Empty;
        public long size;
        public CodePackageFileKind kind;
    }

    [Serializable]
    public sealed class HotUpdateAssemblyDescriptor
    {
        public string assemblyName = string.Empty;
        public string dllAddress = string.Empty;
        public string pdbAddress = string.Empty;
        public string[] dependencies = Array.Empty<string>();
    }

    [Serializable]
    public sealed class CodePackageDescriptor
    {
        public int schemaVersion = 2;
        public string appVersion = string.Empty;
        public string codeVersion = string.Empty;
        public string target = string.Empty;
        public string unityVersion = string.Empty;
        public string hybridClrVersion = string.Empty;
        public string aotMetadataFingerprintSha256 = string.Empty;
        public string entryAssembly = HotUpdateEntryDescriptor.AssemblyName;
        public string entryType = HotUpdateEntryDescriptor.TypeName;
        public CodePackageFileDescriptor[] files = Array.Empty<CodePackageFileDescriptor>();
        public HotUpdateAssemblyDescriptor[] assemblies = Array.Empty<HotUpdateAssemblyDescriptor>();
        public string[] metadataAddresses = Array.Empty<string>();
    }

    public static class CodePackageDescriptorSerializer
    {
        public static string Serialize(CodePackageDescriptor descriptor, bool prettyPrint = true)
        {
            CodePackageValidator.ValidateShape(descriptor);
            return JsonUtility.ToJson(descriptor, prettyPrint) + Environment.NewLine;
        }

        public static CodePackageDescriptor Deserialize(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidDataException("代码包版本描述为空。");
            }

            var descriptor = JsonUtility.FromJson<CodePackageDescriptor>(json);
            CodePackageValidator.ValidateShape(descriptor);
            return descriptor;
        }
    }

    public static class Sha256Utility
    {
        public static string Compute(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            using (var algorithm = SHA256.Create())
            {
                return ToHex(algorithm.ComputeHash(bytes));
            }
        }

        public static string ComputeFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("待校验文件路径不能为空。", nameof(path));
            }

            using (var stream = File.OpenRead(path))
            using (var algorithm = SHA256.Create())
            {
                return ToHex(algorithm.ComputeHash(stream));
            }
        }

        public static bool IsValidHex(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (!((character >= '0' && character <= '9')
                    || (character >= 'a' && character <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }

        private static string ToHex(byte[] bytes)
        {
            var characters = new char[bytes.Length * 2];
            const string alphabet = "0123456789abcdef";
            for (var index = 0; index < bytes.Length; index++)
            {
                characters[index * 2] = alphabet[bytes[index] >> 4];
                characters[(index * 2) + 1] = alphabet[bytes[index] & 0x0f];
            }

            return new string(characters);
        }
    }

    public static class CodePackageValidator
    {
        private static readonly string[] LocalOnlyAotMetadataAssemblyPrefixes =
        {
            "DOTween",
            "DemiLib",
        };

        private static readonly string[] LocalOnlyAotMetadataAssemblyNames =
        {
            "Assembly-CSharp-firstpass",
            "TGF.Game.Presentation.AOT",
            "UniTask.DOTween",
        };

        public static void ValidateShape(CodePackageDescriptor descriptor)
        {
            if (descriptor == null)
            {
                throw new InvalidDataException("代码包版本描述不存在。");
            }

            if (descriptor.schemaVersion != 2)
            {
                throw new InvalidDataException($"不支持的代码包描述版本：{descriptor.schemaVersion}。");
            }

            if (string.IsNullOrWhiteSpace(descriptor.appVersion)
                || string.IsNullOrWhiteSpace(descriptor.codeVersion)
                || string.IsNullOrWhiteSpace(descriptor.target)
                || string.IsNullOrWhiteSpace(descriptor.unityVersion)
                || string.IsNullOrWhiteSpace(descriptor.hybridClrVersion)
                || !Sha256Utility.IsValidHex(descriptor.aotMetadataFingerprintSha256))
            {
                throw new InvalidDataException(
                    "代码包必须声明应用、代码、平台、Unity、HybridCLR 与 AOT 指纹。");
            }

            if (!string.Equals(
                    descriptor.entryAssembly,
                    HotUpdateEntryDescriptor.AssemblyName,
                    StringComparison.Ordinal)
                || !string.Equals(
                    descriptor.entryType,
                    HotUpdateEntryDescriptor.TypeName,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("代码包入口与 AOT 固定入口描述不一致。");
            }

            if (descriptor.files == null || descriptor.assemblies == null
                || descriptor.metadataAddresses == null)
            {
                throw new InvalidDataException("代码包文件、程序集或补充元数据清单不能为空引用。");
            }

            var fileAddresses = new HashSet<string>(StringComparer.Ordinal);
            var filesByAddress = new Dictionary<string, CodePackageFileDescriptor>(
                StringComparer.Ordinal);
            for (var index = 0; index < descriptor.files.Length; index++)
            {
                var file = descriptor.files[index];
                if (file == null
                    || string.IsNullOrWhiteSpace(file.address)
                    || string.IsNullOrWhiteSpace(file.relativePath)
                    || !IsSafeRelativeValue(file.address)
                    || !IsSafeRelativeValue(file.relativePath)
                    || file.size <= 0
                    || !Sha256Utility.IsValidHex(file.sha256))
                {
                    throw new InvalidDataException($"代码包文件描述无效，索引：{index}。");
                }

                if (file.kind == CodePackageFileKind.AotMetadata
                    && IsLocalOnlyAotMetadataPath(file.relativePath))
                {
                    throw new InvalidDataException(
                        $"代码包不得分发本机授权或表现实现的 AOT 元数据：{file.relativePath}。");
                }

                if (!fileAddresses.Add(file.address))
                {
                    throw new InvalidDataException($"代码包包含重复地址：{file.address}。");
                }

                filesByAddress.Add(file.address, file);
            }

            var assemblyNames = new HashSet<string>(StringComparer.Ordinal);
            var entryFound = false;
            for (var index = 0; index < descriptor.assemblies.Length; index++)
            {
                var assembly = descriptor.assemblies[index];
                if (assembly == null
                    || string.IsNullOrWhiteSpace(assembly.assemblyName)
                    || string.IsNullOrWhiteSpace(assembly.dllAddress)
                    || assembly.dependencies == null)
                {
                    throw new InvalidDataException($"热更新程序集描述无效，索引：{index}。");
                }

                if (!assemblyNames.Add(assembly.assemblyName))
                {
                    throw new InvalidDataException($"热更新程序集名称重复：{assembly.assemblyName}。");
                }

                if (!fileAddresses.Contains(assembly.dllAddress)
                    || (!string.IsNullOrWhiteSpace(assembly.pdbAddress)
                        && !fileAddresses.Contains(assembly.pdbAddress)))
                {
                    throw new InvalidDataException(
                        $"程序集 {assembly.assemblyName} 引用了未声明文件。");
                }

                if (filesByAddress[assembly.dllAddress].kind
                    != CodePackageFileKind.HotUpdateAssembly)
                {
                    throw new InvalidDataException(
                        $"程序集 {assembly.assemblyName} 的 DLL 文件类型无效。");
                }

                if (!string.IsNullOrWhiteSpace(assembly.pdbAddress)
                    && filesByAddress[assembly.pdbAddress].kind != CodePackageFileKind.Symbols)
                {
                    throw new InvalidDataException(
                        $"程序集 {assembly.assemblyName} 的符号文件类型无效。");
                }

                entryFound |= string.Equals(
                    assembly.assemblyName,
                    descriptor.entryAssembly,
                    StringComparison.Ordinal);
            }

            if (!entryFound)
            {
                throw new InvalidDataException("代码包未包含固定入口程序集。");
            }

            var metadataAddresses = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < descriptor.metadataAddresses.Length; index++)
            {
                var metadataAddress = descriptor.metadataAddresses[index];
                if (!fileAddresses.Contains(metadataAddress))
                {
                    throw new InvalidDataException(
                        $"补充元数据引用了未声明文件：{metadataAddress}。");
                }

                if (!metadataAddresses.Add(metadataAddress)
                    || filesByAddress[metadataAddress].kind != CodePackageFileKind.AotMetadata)
                {
                    throw new InvalidDataException(
                        $"补充元数据地址重复或文件类型无效：{metadataAddress}。");
                }
            }

            foreach (var file in descriptor.files)
            {
                if (file.kind == CodePackageFileKind.AotMetadata
                    && !metadataAddresses.Contains(file.address))
                {
                    throw new InvalidDataException(
                        $"AOT 补充元数据文件未进入装载清单：{file.address}。");
                }
            }

            var actualAotFingerprint = ComputeAotMetadataFingerprint(descriptor.files);
            if (!string.Equals(
                    actualAotFingerprint,
                    descriptor.aotMetadataFingerprintSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException("代码包 AOT 补充元数据指纹不匹配。");
            }

            TopologicalSort(descriptor.assemblies);
        }

        public static bool IsLocalOnlyAotMetadataAssembly(string assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                return false;
            }

            if (LocalOnlyAotMetadataAssemblyNames.Contains(
                    assemblyName,
                    StringComparer.Ordinal))
            {
                return true;
            }

            return LocalOnlyAotMetadataAssemblyPrefixes.Any(prefix =>
                assemblyName.StartsWith(prefix, StringComparison.Ordinal));
        }

        private static bool IsLocalOnlyAotMetadataPath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)
                || !relativePath.StartsWith("metadata/", StringComparison.Ordinal)
                || !relativePath.EndsWith(".dll.bytes", StringComparison.Ordinal))
            {
                return false;
            }

            const string prefix = "metadata/";
            const string suffix = ".dll.bytes";
            string assemblyName = relativePath.Substring(
                prefix.Length,
                relativePath.Length - prefix.Length - suffix.Length);
            return IsLocalOnlyAotMetadataAssembly(assemblyName);
        }

        public static string ComputeAotMetadataFingerprint(
            IReadOnlyList<CodePackageFileDescriptor> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            var canonical = new StringBuilder();
            foreach (var file in files
                         .Where(value => value != null
                             && value.kind == CodePackageFileKind.AotMetadata)
                         .OrderBy(value => value.address, StringComparer.Ordinal))
            {
                canonical.Append(file.address)
                    .Append('\0')
                    .Append(file.size)
                    .Append('\0')
                    .Append(file.sha256)
                    .Append('\n');
            }

            return Sha256Utility.Compute(Encoding.UTF8.GetBytes(canonical.ToString()));
        }

        public static void ValidateContent(
            CodePackageDescriptor descriptor,
            IReadOnlyDictionary<string, byte[]> files)
        {
            ValidateShape(descriptor);
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            for (var index = 0; index < descriptor.files.Length; index++)
            {
                var expected = descriptor.files[index];
                if (!files.TryGetValue(expected.address, out var bytes) || bytes == null)
                {
                    throw new InvalidDataException($"代码包缺少文件：{expected.address}。");
                }

                if (bytes.LongLength != expected.size
                    || !string.Equals(
                        Sha256Utility.Compute(bytes),
                        expected.sha256,
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"代码包文件哈希或长度不匹配：{expected.address}。");
                }
            }
        }

        public static IReadOnlyList<HotUpdateAssemblyDescriptor> TopologicalSort(
            IReadOnlyList<HotUpdateAssemblyDescriptor> assemblies)
        {
            if (assemblies == null)
            {
                throw new ArgumentNullException(nameof(assemblies));
            }

            var byName = new Dictionary<string, HotUpdateAssemblyDescriptor>(StringComparer.Ordinal);
            var indegrees = new Dictionary<string, int>(StringComparer.Ordinal);
            var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (var index = 0; index < assemblies.Count; index++)
            {
                var assembly = assemblies[index]
                    ?? throw new InvalidDataException($"热更新程序集描述为空，索引：{index}。");
                if (string.IsNullOrWhiteSpace(assembly.assemblyName)
                    || !byName.TryAdd(assembly.assemblyName, assembly))
                {
                    throw new InvalidDataException($"热更新程序集名称为空或重复：{assembly.assemblyName}。");
                }

                indegrees[assembly.assemblyName] = 0;
                dependents[assembly.assemblyName] = new List<string>();
            }

            foreach (var pair in byName)
            {
                var dependencies = pair.Value.dependencies ?? Array.Empty<string>();
                var uniqueDependencies = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; index < dependencies.Length; index++)
                {
                    var dependency = dependencies[index];
                    if (!byName.ContainsKey(dependency))
                    {
                        throw new InvalidDataException(
                            $"程序集 {pair.Key} 引用了代码包之外的拓扑依赖：{dependency}。");
                    }

                    if (!uniqueDependencies.Add(dependency))
                    {
                        throw new InvalidDataException(
                            $"程序集 {pair.Key} 重复声明依赖：{dependency}。");
                    }

                    indegrees[pair.Key]++;
                    dependents[dependency].Add(pair.Key);
                }
            }

            var ready = new List<string>();
            foreach (var pair in indegrees)
            {
                if (pair.Value == 0)
                {
                    InsertSorted(ready, pair.Key);
                }
            }

            var result = new List<HotUpdateAssemblyDescriptor>(assemblies.Count);
            while (ready.Count > 0)
            {
                var name = ready[0];
                ready.RemoveAt(0);
                result.Add(byName[name]);
                var children = dependents[name];
                children.Sort(StringComparer.Ordinal);
                for (var index = 0; index < children.Count; index++)
                {
                    var child = children[index];
                    indegrees[child]--;
                    if (indegrees[child] == 0)
                    {
                        InsertSorted(ready, child);
                    }
                }
            }

            if (result.Count != assemblies.Count)
            {
                throw new InvalidDataException("热更新程序集依赖拓扑包含循环。");
            }

            return result;
        }

        private static void InsertSorted(List<string> values, string value)
        {
            var index = values.BinarySearch(value, StringComparer.Ordinal);
            values.Insert(index < 0 ? ~index : index, value);
        }

        private static bool IsSafeRelativeValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.IndexOf('\\') >= 0
                || value.IndexOf(':') >= 0
                || value.StartsWith("/", StringComparison.Ordinal))
            {
                return false;
            }

            var segments = value.Split('/');
            for (var index = 0; index < segments.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(segments[index])
                    || string.Equals(segments[index], ".", StringComparison.Ordinal)
                    || string.Equals(segments[index], "..", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
