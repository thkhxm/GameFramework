using System;
using NUnit.Framework;
using TGF.Game.Presentation.Camera;
using TGF.Game.Presentation.Input;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class CameraAndBindingTests
    {
        [Test]
        public void 摄像机意图应统一映射跟随优先级Blend震屏与边界()
        {
            var mainObject = new GameObject("MainCamera", typeof(UnityEngine.Camera), typeof(CinemachineBrain));
            var rigObject = new GameObject(
                "Rig",
                typeof(CinemachineCamera),
                typeof(CinemachineImpulseSource),
                typeof(CinemachineConfiner2D));
            var targetObject = new GameObject("Target");
            var boundaryObject = new GameObject("Boundary", typeof(BoxCollider2D));
            try
            {
                CinemachineBrain brain = mainObject.GetComponent<CinemachineBrain>();
                CinemachineCamera camera = rigObject.GetComponent<CinemachineCamera>();
                CinemachineImpulseSource impulse = rigObject.GetComponent<CinemachineImpulseSource>();
                CinemachineConfiner2D confiner = rigObject.GetComponent<CinemachineConfiner2D>();
                var service = new CinemachineCameraService(brain);
                var rigId = new CameraRigId("main");
                var targetId = new CameraTargetId("hero");
                var boundaryId = new CameraBoundaryId("level");
                service.RegisterRig(rigId, camera, impulse, confiner);
                service.RegisterTarget(targetId, targetObject.transform);
                service.RegisterBoundary(boundaryId, boundaryObject.GetComponent<Collider2D>());

                service.ApplyFollow(new CameraFollowIntent(rigId, targetId, targetId));
                service.SetPriority(rigId, 42);
                service.SetBlend(CameraBlendStyle.Linear, 0.35f);
                service.SetBoundary(rigId, boundaryId);
                service.Shake(new CameraShakeIntent(rigId, 1f, 0f, 0.8f, 0.2f));

                Assert.That(camera.Follow, Is.SameAs(targetObject.transform));
                Assert.That(camera.LookAt, Is.SameAs(targetObject.transform));
                Assert.That(camera.Priority.Value, Is.EqualTo(42));
                Assert.That(brain.DefaultBlend.Style, Is.EqualTo(CinemachineBlendDefinition.Styles.Linear));
                Assert.That(brain.DefaultBlend.Time, Is.EqualTo(0.35f).Within(0.001f));
                Assert.That(confiner.BoundingShape2D, Is.SameAs(boundaryObject.GetComponent<Collider2D>()));
                Assert.That(impulse.ImpulseDefinition.ImpulseDuration, Is.EqualTo(0.2f).Within(0.001f));

                service.ClearBoundary(rigId);
                Assert.That(confiner.BoundingShape2D, Is.Null);
                service.Dispose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(boundaryObject);
                UnityEngine.Object.DestroyImmediate(targetObject);
                UnityEngine.Object.DestroyImmediate(rigObject);
                UnityEngine.Object.DestroyImmediate(mainObject);
            }
        }

        [Test]
        public void 重绑定覆盖应保存恢复并支持恢复默认()
        {
            InputActionAsset template = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                TGF.Game.Editor.Stage4.Stage4AssetGenerator.InputAssetPath);
            InputActionAsset actions = UnityEngine.Object.Instantiate(template);
            var store = new MemoryBindingStore();
            try
            {
                InputAction skill = actions.FindAction("Gameplay/UseSkill1");
                skill.ApplyBindingOverride(0, "<Keyboard>/q");
                using (var service = new InputRebindingService(actions, store))
                {
                    service.SaveOverrides();
                    Assert.That(store.Json, Is.Not.Empty);
                    service.RestoreDefaults();
                    Assert.That(skill.bindings[0].overridePath, Is.Null.Or.Empty);
                }

                skill.ApplyBindingOverride(0, "<Keyboard>/q");
                store.Json = actions.SaveBindingOverridesAsJson();
                actions.RemoveAllBindingOverrides();
                using (var service = new InputRebindingService(actions, store))
                {
                    Assert.That(service.RestoreSavedOverrides(), Is.EqualTo(BindingRestoreStatus.Restored));
                    Assert.That(skill.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/q"));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(actions);
            }
        }

        private sealed class MemoryBindingStore : IInputBindingStore
        {
            public string Json { get; set; } = string.Empty;

            public bool TryLoad(out string json)
            {
                json = Json;
                return !string.IsNullOrWhiteSpace(Json);
            }

            public void Save(string json)
            {
                Json = json;
            }

            public void Clear()
            {
                Json = string.Empty;
            }
        }
    }
}
