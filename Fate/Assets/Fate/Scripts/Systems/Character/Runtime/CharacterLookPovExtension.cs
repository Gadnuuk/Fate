using Cinemachine;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Points a first-person Cinemachine virtual camera along <see cref="CharacterLook.ViewRotation"/>.
    /// Ported from the FPS/TPS kit's CinemachinePOVExtension, which held its own copy of the angles.
    /// </summary>
    public class CharacterLookPovExtension : CinemachineExtension
    {
        [SerializeField] private CharacterLook look;

        protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage, ref CameraState state, float deltaTime)
        {
            if (look == null || vcam.Follow == null || stage != CinemachineCore.Stage.Aim)
                return;

            state.RawOrientation = look.ViewRotation;
        }
    }
}
