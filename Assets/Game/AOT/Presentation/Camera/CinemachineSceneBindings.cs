using System;
using Unity.Cinemachine;
using UnityEngine;

namespace TGF.Game.Presentation.Camera
{
    [DisallowMultipleComponent]
    public sealed class CinemachineRigBinding : MonoBehaviour
    {
        [SerializeField]
        private string rigId = string.Empty;

        [SerializeField]
        private CinemachineCamera camera;

        [SerializeField]
        private CinemachineImpulseSource impulse;

        [SerializeField]
        private CinemachineConfiner2D confiner;

        public CameraRigId Id => new CameraRigId(rigId);

        public void Configure(
            string stableId,
            CinemachineCamera targetCamera,
            CinemachineImpulseSource targetImpulse,
            CinemachineConfiner2D targetConfiner)
        {
            rigId = stableId ?? string.Empty;
            camera = targetCamera;
            impulse = targetImpulse;
            confiner = targetConfiner;
        }

        public void Register(CinemachineCameraService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            service.RegisterRig(Id, camera, impulse, confiner);
        }
    }

    [DisallowMultipleComponent]
    public sealed class CameraTargetBinding : MonoBehaviour
    {
        [SerializeField]
        private string targetId = string.Empty;

        public CameraTargetId Id => new CameraTargetId(targetId);

        public void Configure(string stableId)
        {
            targetId = stableId ?? string.Empty;
        }

        public void Register(CinemachineCameraService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            service.RegisterTarget(Id, transform);
        }
    }

    [DisallowMultipleComponent]
    [RequireComponent(typeof(Collider2D))]
    public sealed class CameraBoundaryBinding : MonoBehaviour
    {
        [SerializeField]
        private string boundaryId = string.Empty;

        public CameraBoundaryId Id => new CameraBoundaryId(boundaryId);

        public void Configure(string stableId)
        {
            boundaryId = stableId ?? string.Empty;
        }

        public void Register(CinemachineCameraService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException(nameof(service));
            }

            service.RegisterBoundary(Id, GetComponent<Collider2D>());
        }
    }
}
