using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TGF.Game.Editor.Build;
using TGF.Game.Editor.FrameworkTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace TGF.Game.Tests.EditMode.Stage9
{
    /// <summary>
    /// 防止正式菜单重新退化为分散的阶段测试入口。
    /// </summary>
    public sealed class FrameworkMenuContractTests
    {
        [Test]
        public void 菜单路径应唯一且全部位于正式根下()
        {
            Assert.That(FrameworkMenuPaths.All.Count, Is.EqualTo(31));
            Assert.That(
                FrameworkMenuPaths.All.Distinct(StringComparer.Ordinal).Count(),
                Is.EqualTo(FrameworkMenuPaths.All.Count));
            Assert.That(
                FrameworkMenuPaths.All.All(path => path.StartsWith(
                    FrameworkMenuPaths.Root,
                    StringComparison.Ordinal)),
                Is.True);
        }

        [Test]
        public void 项目MenuItem应只由统一命令类声明()
        {
            var actual = new List<string>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string assemblyName = assembly.GetName().Name ?? string.Empty;
                bool isProjectAssembly = assemblyName.StartsWith(
                        "TGF.Game.",
                        StringComparison.Ordinal)
                    || assemblyName.StartsWith("AGame.", StringComparison.Ordinal);
                foreach (Type type in GetLoadableTypes(assembly))
                {
                    foreach (MethodInfo method in type.GetMethods(
                                 BindingFlags.Public
                                 | BindingFlags.NonPublic
                                 | BindingFlags.Static))
                    {
                        foreach (CustomAttributeData attribute in method.CustomAttributes)
                        {
                            if (attribute.AttributeType != typeof(MenuItem)
                                || attribute.ConstructorArguments.Count == 0)
                            {
                                continue;
                            }

                            string path = attribute.ConstructorArguments[0].Value as string;
                            if (isProjectAssembly)
                            {
                                Assert.That(
                                    type,
                                    Is.EqualTo(typeof(FrameworkMenuCommands)),
                                    $"项目代码不得分散声明菜单：{type.FullName}.{method.Name} -> {path}");
                            }

                            if (path != null && path.StartsWith("TGF", StringComparison.Ordinal))
                            {
                                actual.Add(path);
                                Assert.That(type, Is.EqualTo(typeof(FrameworkMenuCommands)));
                            }
                        }
                    }
                }
            }

            CollectionAssert.AreEquivalent(FrameworkMenuPaths.All, actual);
        }

        [Test]
        public void 控制台应包含正式操作的全部分区()
        {
            var window = ScriptableObject.CreateInstance<FrameworkControlCenterWindow>();
            try
            {
                window.CreateGUI();
                var labels = window.rootVisualElement.Query<Label>().ToList()
                    .Select(label => label.text)
                    .ToArray();
                CollectionAssert.IsSubsetOf(
                    new[]
                    {
                        "项目初始化",
                        "代码与数据生成",
                        "资源构建",
                        "应用构建",
                        "验证与诊断",
                        "示例与性能",
                    },
                    labels);
                Assert.That(
                    window.rootVisualElement.Query<Button>().ToList().Count,
                    Is.GreaterThanOrEqualTo(28));
            }
            finally
            {
                ScriptableObject.DestroyImmediate(window);
            }
        }

        [Test]
        public void 正式脚本与Agent开发文档应存在()
        {
            foreach (string path in FrameworkFormalOperations.RequiredScriptPaths)
            {
                Assert.That(File.Exists(path), Is.True, path);
            }

            const string documentPath = "Docs/FRAMEWORK_MENU.md";
            Assert.That(File.Exists(documentPath), Is.True);
            string document = File.ReadAllText(documentPath);
            Assert.That(document, Does.Contain(FrameworkMenuPaths.OpenControlCenter));
            Assert.That(document, Does.Contain("FrameworkMenuCommands.cs"));
            Assert.That(document, Does.Contain("业务 Editor 菜单约束"));
            Assert.That(document, Does.Contain("Invoke-DOTweenProProvisioning.ps1"));
            Assert.That(
                typeof(FrameworkBuildCommand).GetMethod(
                    "Build",
                    new[] { typeof(string), typeof(string), typeof(string), typeof(bool) }),
                Is.Not.Null);
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                return exception.Types.Where(type => type != null);
            }
        }
    }
}
