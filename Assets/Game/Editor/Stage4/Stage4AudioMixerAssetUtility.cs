using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TGF.Game.Audio;
using TGF.Game.Contracts;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace TGF.Game.Editor.Stage4
{
    /// <summary>
    /// 通过 Unity 6.5 编辑器内建控制器创建并核验 AudioMixer 子资产。
    /// 反射只存在于编辑器生成边界，运行时代码不依赖内部编辑器类型。
    /// </summary>
    internal static class Stage4AudioMixerAssetUtility
    {
        private const string ControllerTypeName = "UnityEditor.Audio.AudioMixerController";
        private const string GroupParameterPathTypeName =
            "UnityEditor.Audio.AudioGroupParameterPath";
        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static AudioMixer EnsureConfigured(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                throw new ArgumentException("AudioMixer 资产路径不能为空。", nameof(assetPath));
            }

            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(assetPath);
            if (mixer == null)
            {
                EnsureAssetFolder(System.IO.Path.GetDirectoryName(assetPath)?.Replace('\\', '/'));
                Type controllerType = RequireEditorType(ControllerTypeName);
                MethodInfo createMethod = RequireMethod(
                    controllerType,
                    "CreateMixerControllerAtPath",
                    StaticFlags,
                    typeof(string));
                mixer = Invoke(createMethod, null, assetPath) as AudioMixer
                    ?? throw new InvalidOperationException($"Unity 未能创建 AudioMixer：{assetPath}。");
            }

            object controller = RequireController(mixer);
            bool changed = EnsureGroups(controller);
            changed |= EnsureExposedParameters(controller);
            if (changed)
            {
                EditorUtility.SetDirty(mixer);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(
                    assetPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }

            ValidateOrThrow(mixer);
            return mixer;
        }

        public static void ValidateOrThrow(AudioMixer mixer)
        {
            object controller = RequireController(mixer);
            IReadOnlyDictionary<string, object> groups = GetGroupsByName(controller);
            string[] expectedGroupNames = GetExpectedGroupNames();
            if (groups.Count != expectedGroupNames.Length
                || expectedGroupNames.Any(name => !groups.ContainsKey(name)))
            {
                throw new InvalidOperationException(
                    "AudioMixer 必须且只能包含 Master/Music/SFX/Voice/UI 五总线。");
            }

            object master = GetProperty(controller, "masterGroup");
            if (!ReferenceEquals(master, groups[FrameworkAudioMixerContract.MasterGroupName]))
            {
                throw new InvalidOperationException("AudioMixer 的 Master 总线引用不唯一。");
            }

            object[] children = GetObjectArray(GetProperty(master, "children"));
            string[] childNames = children.Select(GetObjectName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] expectedChildren = expectedGroupNames
                .Where(name => !string.Equals(
                    name,
                    FrameworkAudioMixerContract.MasterGroupName,
                    StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!childNames.SequenceEqual(expectedChildren, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    "Music/SFX/Voice/UI 必须是 Master 的唯一直属子总线。");
            }

            foreach (string childName in expectedChildren)
            {
                if (GetObjectArray(GetProperty(groups[childName], "children")).Length != 0)
                {
                    throw new InvalidOperationException($"AudioMixer 子总线不得继续嵌套：{childName}。");
                }
            }

            ValidateAttenuationEffects(groups);
            ValidateSnapshots(controller);
            ValidateExposedParameters(controller, groups);
        }

        private static bool EnsureGroups(object controller)
        {
            IReadOnlyDictionary<string, object> groups = GetGroupsByName(controller);
            string[] expected = GetExpectedGroupNames();
            string[] unexpected = groups.Keys
                .Where(name => !expected.Contains(name, StringComparer.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpected.Length > 0)
            {
                throw new InvalidOperationException(
                    $"AudioMixer 包含未授权总线：{string.Join(",", unexpected)}。");
            }

            if (!groups.TryGetValue(FrameworkAudioMixerContract.MasterGroupName, out object master))
            {
                throw new InvalidOperationException("Unity 创建的 AudioMixer 缺少 Master 总线。");
            }

            bool changed = false;
            Type controllerType = controller.GetType();
            MethodInfo createGroup = RequireMethod(
                controllerType,
                "CreateNewGroup",
                InstanceFlags,
                typeof(string),
                typeof(bool));
            MethodInfo addChild = controllerType.GetMethod("AddChildToParent", InstanceFlags)
                ?? throw new MissingMethodException(controllerType.FullName, "AddChildToParent");
            MethodInfo addToView = controllerType.GetMethod("AddGroupToCurrentView", InstanceFlags);
            foreach (string groupName in expected)
            {
                if (string.Equals(
                    groupName,
                    FrameworkAudioMixerContract.MasterGroupName,
                    StringComparison.Ordinal)
                    || groups.ContainsKey(groupName))
                {
                    continue;
                }

                object child = Invoke(createGroup, controller, groupName, false)
                    ?? throw new InvalidOperationException($"无法创建 AudioMixer 总线：{groupName}。");
                Invoke(addChild, controller, child, master);
                TryAddGroupToCurrentView(controller, child, addToView);
                EditorUtility.SetDirty(child as UnityEngine.Object);
                changed = true;
            }

            return changed;
        }

        private static bool EnsureExposedParameters(object controller)
        {
            IReadOnlyDictionary<string, object> groups = GetGroupsByName(controller);
            Type controllerType = controller.GetType();
            PropertyInfo exposedProperty = controllerType.GetProperty("exposedParameters", InstanceFlags)
                ?? throw new MissingMemberException(controllerType.FullName, "exposedParameters");
            MethodInfo addExposed = controllerType.GetMethod("AddExposedParameter", InstanceFlags)
                ?? throw new MissingMethodException(controllerType.FullName, "AddExposedParameter");
            Type parameterPathType = RequireEditorType(GroupParameterPathTypeName);
            bool changed = false;

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                object group = groups[FrameworkAudioMixerContract.GetGroupName(bus)];
                object volumeGuid = Invoke(
                    RequireMethod(group.GetType(), "GetGUIDForVolume", InstanceFlags),
                    group);
                Array exposed = exposedProperty.GetValue(controller) as Array
                    ?? throw new InvalidOperationException("AudioMixer 暴露参数数组不可用。");
                int existingIndex = FindExposedParameterIndex(exposed, volumeGuid);
                if (existingIndex < 0)
                {
                    ConstructorInfo constructor = parameterPathType.GetConstructor(
                        InstanceFlags,
                        null,
                        new[] { group.GetType(), volumeGuid.GetType() },
                        null)
                        ?? throw new MissingMethodException(
                            parameterPathType.FullName,
                            ".ctor(AudioMixerGroupController, GUID)");
                    object parameterPath = constructor.Invoke(new[] { group, volumeGuid })
                        ?? throw new InvalidOperationException("无法创建 AudioGroupParameterPath。");
                    Invoke(addExposed, controller, parameterPath);
                    exposed = exposedProperty.GetValue(controller) as Array
                        ?? throw new InvalidOperationException("AudioMixer 暴露参数创建后不可用。");
                    existingIndex = FindExposedParameterIndex(exposed, volumeGuid);
                    if (existingIndex < 0)
                    {
                        throw new InvalidOperationException(
                            $"AudioMixer 未能暴露总线音量：{FrameworkAudioMixerContract.GetGroupName(bus)}。");
                    }

                    changed = true;
                }

                string expectedName = FrameworkAudioMixerContract.GetVolumeParameter(bus);
                object boxed = exposed.GetValue(existingIndex);
                FieldInfo nameField = boxed.GetType().GetField("name", InstanceFlags)
                    ?? throw new MissingFieldException(boxed.GetType().FullName, "name");
                string currentName = nameField.GetValue(boxed) as string;
                if (!string.Equals(currentName, expectedName, StringComparison.Ordinal))
                {
                    if (FindExposedParameterByName(exposed, expectedName) >= 0)
                    {
                        throw new InvalidOperationException(
                            $"AudioMixer 暴露参数名已被其他 GUID 占用：{expectedName}。");
                    }

                    nameField.SetValue(boxed, expectedName);
                    exposed.SetValue(boxed, existingIndex);
                    exposedProperty.SetValue(controller, exposed);
                    changed = true;
                }
            }

            return changed;
        }

        private static void ValidateExposedParameters(
            object controller,
            IReadOnlyDictionary<string, object> groups)
        {
            Array exposed = GetProperty(controller, "exposedParameters") as Array
                ?? throw new InvalidOperationException("AudioMixer 暴露参数数组不可用。");
            if (exposed.Length != 5)
            {
                throw new InvalidOperationException(
                    $"AudioMixer 必须且只能暴露五个音量参数，实际为 {exposed.Length} 个。");
            }

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                object group = groups[FrameworkAudioMixerContract.GetGroupName(bus)];
                object guid = Invoke(
                    RequireMethod(group.GetType(), "GetGUIDForVolume", InstanceFlags),
                    group);
                int index = FindExposedParameterIndex(exposed, guid);
                if (index < 0)
                {
                    throw new InvalidOperationException(
                        $"AudioMixer 未暴露总线音量：{FrameworkAudioMixerContract.GetGroupName(bus)}。");
                }

                object parameter = exposed.GetValue(index);
                string actualName = parameter.GetType().GetField("name", InstanceFlags)
                    ?.GetValue(parameter) as string;
                string expectedName = FrameworkAudioMixerContract.GetVolumeParameter(bus);
                if (!string.Equals(actualName, expectedName, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"AudioMixer 暴露参数名称不匹配：期望 {expectedName}，实际 {actualName}。");
                }
            }
        }

        private static void ValidateAttenuationEffects(IReadOnlyDictionary<string, object> groups)
        {
            foreach (KeyValuePair<string, object> pair in groups)
            {
                object[] effects = GetObjectArray(GetProperty(pair.Value, "effects"));
                if (effects.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"AudioMixer 总线 {pair.Key} 必须且只能包含内建 Attenuation 效果。");
                }

                string effectName = GetProperty(effects[0], "effectName") as string;
                if (!string.Equals(effectName, "Attenuation", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"AudioMixer 总线 {pair.Key} 缺少内建 Attenuation 效果。");
                }
            }
        }

        private static void ValidateSnapshots(object controller)
        {
            object[] snapshots = GetObjectArray(GetProperty(controller, "snapshots"));
            if (snapshots.Length != 1
                || !string.Equals(GetObjectName(snapshots[0]), "Snapshot", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("AudioMixer 必须保留唯一默认 Snapshot。");
            }
        }

        private static IReadOnlyDictionary<string, object> GetGroupsByName(object controller)
        {
            MethodInfo getAll = controller.GetType().GetMethod("GetAllAudioGroupsSlow", InstanceFlags)
                ?? throw new MissingMethodException(controller.GetType().FullName, "GetAllAudioGroupsSlow");
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (!(Invoke(getAll, controller) is IEnumerable groups))
            {
                throw new InvalidOperationException("无法读取 AudioMixer 总线列表。");
            }

            foreach (object group in groups)
            {
                string name = GetObjectName(group);
                if (string.IsNullOrWhiteSpace(name) || result.ContainsKey(name))
                {
                    throw new InvalidOperationException($"AudioMixer 包含空名称或重复总线：{name}。");
                }

                result.Add(name, group);
            }

            return result;
        }

        private static int FindExposedParameterIndex(Array exposed, object guid)
        {
            for (var index = 0; index < exposed.Length; index++)
            {
                object parameter = exposed.GetValue(index);
                object candidateGuid = parameter.GetType().GetField("guid", InstanceFlags)
                    ?.GetValue(parameter);
                if (Equals(candidateGuid, guid))
                {
                    return index;
                }
            }

            return -1;
        }

        private static int FindExposedParameterByName(Array exposed, string name)
        {
            for (var index = 0; index < exposed.Length; index++)
            {
                object parameter = exposed.GetValue(index);
                string candidate = parameter.GetType().GetField("name", InstanceFlags)
                    ?.GetValue(parameter) as string;
                if (string.Equals(candidate, name, StringComparison.Ordinal))
                {
                    return index;
                }
            }

            return -1;
        }

        private static object RequireController(AudioMixer mixer)
        {
            if (mixer == null)
            {
                throw new ArgumentNullException(nameof(mixer));
            }

            Type controllerType = RequireEditorType(ControllerTypeName);
            if (!controllerType.IsInstanceOfType(mixer))
            {
                throw new InvalidOperationException(
                    $"AudioMixer 资产不是 Unity 6.5 控制器类型：{mixer.GetType().FullName}。");
            }

            return mixer;
        }

        private static void TryAddGroupToCurrentView(
            object controller,
            object group,
            MethodInfo addToView)
        {
            if (addToView == null)
            {
                return;
            }

            if (!(GetProperty(controller, "views") is Array views) || views.Length == 0)
            {
                return;
            }

            Invoke(addToView, controller, group);
        }

        private static string[] GetExpectedGroupNames() =>
            new[]
            {
                FrameworkAudioMixerContract.MasterGroupName,
                FrameworkAudioMixerContract.MusicGroupName,
                FrameworkAudioMixerContract.SfxGroupName,
                FrameworkAudioMixerContract.VoiceGroupName,
                FrameworkAudioMixerContract.UiGroupName,
            };

        private static object[] GetObjectArray(object value)
        {
            if (!(value is Array array))
            {
                throw new InvalidOperationException("Unity AudioMixer 内部数组不可用。");
            }

            var result = new object[array.Length];
            for (var index = 0; index < array.Length; index++)
            {
                result[index] = array.GetValue(index);
            }

            return result;
        }

        private static string GetObjectName(object value)
        {
            if (value is UnityEngine.Object unityObject)
            {
                return unityObject.name;
            }

            throw new InvalidOperationException("AudioMixer 子资产不是 UnityEngine.Object。");
        }

        private static object GetProperty(object target, string propertyName)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            PropertyInfo property = target.GetType().GetProperty(propertyName, InstanceFlags)
                ?? throw new MissingMemberException(target.GetType().FullName, propertyName);
            return property.GetValue(target);
        }

        private static MethodInfo RequireMethod(
            Type type,
            string name,
            BindingFlags flags,
            params Type[] parameterTypes)
        {
            MethodInfo method = parameterTypes.Length == 0
                ? type.GetMethod(name, flags)
                : type.GetMethod(name, flags, null, parameterTypes, null);
            return method ?? throw new MissingMethodException(type.FullName, name);
        }

        private static Type RequireEditorType(string fullName) =>
            typeof(UnityEditor.Editor).Assembly.GetType(fullName, true, false);

        private static object Invoke(MethodInfo method, object target, params object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments);
            }
            catch (TargetInvocationException exception)
            {
                throw new InvalidOperationException(
                    $"Unity AudioMixer 内部调用失败：{method.DeclaringType?.FullName}.{method.Name}。",
                    exception.InnerException ?? exception);
            }
        }

        private static void EnsureAssetFolder(string assetFolder)
        {
            if (string.IsNullOrWhiteSpace(assetFolder)
                || !assetFolder.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"AudioMixer 目录不在 Assets 下：{assetFolder}。");
            }

            string[] segments = assetFolder.Split('/');
            string current = segments[0];
            for (var index = 1; index < segments.Length; index++)
            {
                string next = current + "/" + segments[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, segments[index]);
                }

                current = next;
            }
        }
    }
}
