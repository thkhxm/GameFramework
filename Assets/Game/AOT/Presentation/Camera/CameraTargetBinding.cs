using System;
using UnityEngine;

namespace TGF.Game.Presentation.Camera
{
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
}
