using System;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage1
{
    /// <summary>
    /// 验证阶段一项目设置和序列化场景满足长期维护基线。
    /// </summary>
    public sealed class Stage1ProjectSettingsTests
    {
        [Test]
        public void ProjectSettingsUseRequiredBaseline()
        {
            Assert.That(EditorSettings.serializationMode, Is.EqualTo(SerializationMode.ForceText));
            Assert.That(VersionControlSettings.mode, Is.EqualTo("Visible Meta Files"));
            Assert.That(EditorSettings.projectGenerationRootNamespace, Is.EqualTo("TGF.Game"));
            Assert.That(EditorSettings.enterPlayModeOptions, Is.EqualTo(EnterPlayModeOptions.None));
            Assert.That(PlayerSettings.colorSpace, Is.EqualTo(ColorSpace.Linear));
            Assert.That(PlayerSettings.gcIncremental, Is.True);

            AssertTargetSettings(NamedBuildTarget.Standalone);
            AssertTargetSettings(NamedBuildTarget.Android);
            AssertTargetSettings(NamedBuildTarget.iOS);
            AssertTargetSettings(NamedBuildTarget.WebGL);

            Assert.That(
                PlayerSettings.Android.targetArchitectures,
                Is.EqualTo(AndroidArchitecture.ARM64));
            Assert.That(ReadActiveInputHandler(), Is.EqualTo(1));
        }

        [Test]
        public void RenderingInputAndTextPackagesAreInitialized()
        {
            var pipeline = QualitySettings.renderPipeline;
            Assert.That(pipeline, Is.TypeOf<UniversalRenderPipelineAsset>());
            Assert.That(GraphicsSettings.defaultRenderPipeline, Is.SameAs(pipeline));
            Assert.That(
                AssetDatabase.LoadAssetAtPath<Renderer2DData>("Assets/Settings/Renderer2D.asset"),
                Is.Not.Null);

            Assert.That(InputSystem.actions, Is.Not.Null);
            Assert.That(
                AssetDatabase.GetAssetPath(InputSystem.actions),
                Is.EqualTo("Assets/Settings/InputSystem_Actions.inputactions"));
            Assert.That(
                AssetDatabase.LoadAssetAtPath<TMP_Settings>("Assets/TextMesh Pro/Resources/TMP Settings.asset"),
                Is.Not.Null);
            Assert.That(TMP_Settings.instance, Is.Not.Null);
            Assert.That(TMP_Settings.defaultFontAsset, Is.Not.Null);
        }

        [Test]
        public void BuildSettingsContainOnlyPermanentStartupScenesInOrder()
        {
            var scenes = EditorBuildSettings.scenes;
            Assert.That(scenes, Has.Length.EqualTo(2));
            Assert.That(scenes[0].enabled, Is.True);
            Assert.That(scenes[0].path, Is.EqualTo(BootstrapSceneCatalog.BootstrapScenePath));
            Assert.That(scenes[1].enabled, Is.True);
            Assert.That(scenes[1].path, Is.EqualTo(BootstrapSceneCatalog.LauncherScenePath));
        }

        [Test]
        public void BootstrapSceneContainsOnlyPersistentRoot()
        {
            InspectScene(BootstrapSceneCatalog.BootstrapScenePath, scene =>
            {
                var roots = scene.GetRootGameObjects();
                Assert.That(roots, Has.Length.EqualTo(1));
                Assert.That(roots[0].name, Is.EqualTo(BootstrapSceneCatalog.BootstrapRootName));
                Assert.That(roots[0].GetComponent<BootstrapSceneRoot>(), Is.Not.Null);
                Assert.That(roots[0].GetComponentsInChildren<Camera>(true), Is.Empty);
            });
        }

        [Test]
        public void LauncherSceneContainsReadyRootAndOrthographicCamera()
        {
            InspectScene(BootstrapSceneCatalog.LauncherScenePath, scene =>
            {
                var roots = scene.GetRootGameObjects();
                Assert.That(roots, Has.Length.EqualTo(2));

                var launcherRoot = roots.Single(root => string.Equals(
                    root.name,
                    BootstrapSceneCatalog.LauncherRootName,
                    StringComparison.Ordinal));
                var cameraRoot = roots.Single(root => string.Equals(
                    root.name,
                    BootstrapSceneCatalog.MainCameraName,
                    StringComparison.Ordinal));
                var camera = cameraRoot.GetComponent<Camera>();

                Assert.That(launcherRoot.GetComponent<LauncherSceneRoot>(), Is.Not.Null);
                Assert.That(launcherRoot.GetComponent<FrameworkSmokeProbe>(), Is.Not.Null);
                Assert.That(camera, Is.Not.Null);
                Assert.That(camera.orthographic, Is.True);
                Assert.That(cameraRoot.CompareTag("MainCamera"), Is.True);
            });
        }

        private static void AssertTargetSettings(NamedBuildTarget buildTarget)
        {
            Assert.That(
                PlayerSettings.GetScriptingBackend(buildTarget),
                Is.EqualTo(ScriptingImplementation.IL2CPP),
                $"{buildTarget} 必须使用 IL2CPP。");
            Assert.That(
                PlayerSettings.GetManagedStrippingLevel(buildTarget),
                Is.EqualTo(ManagedStrippingLevel.Medium),
                $"{buildTarget} 必须使用 Medium 裁剪基线。");
            Assert.That(
                PlayerSettings.GetApiCompatibilityLevel(buildTarget),
                Is.EqualTo(ApiCompatibilityLevel.NET_Unity_4_8),
                $"{buildTarget} 必须使用 .NET Framework 兼容级别。");
        }

        private static int ReadActiveInputHandler()
        {
            var settingsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            Assert.That(settingsAssets, Is.Not.Empty);
            var serializedSettings = new SerializedObject(settingsAssets[0]);
            var property = serializedSettings.FindProperty("activeInputHandler");
            Assert.That(property, Is.Not.Null);
            return property.intValue;
        }

        private static void InspectScene(string path, Action<Scene> assertion)
        {
            var scene = SceneManager.GetSceneByPath(path);
            var openedForInspection = !scene.IsValid() || !scene.isLoaded;
            if (openedForInspection)
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            }

            try
            {
                assertion(scene);
            }
            finally
            {
                if (openedForInspection)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
