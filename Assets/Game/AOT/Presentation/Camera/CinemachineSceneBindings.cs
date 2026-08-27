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

}
