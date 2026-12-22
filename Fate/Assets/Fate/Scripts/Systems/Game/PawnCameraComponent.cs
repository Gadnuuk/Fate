using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Moves the render camera assigned to this pawn's possessing <see cref="PlayerController"/>
    /// (see <see cref="PlayerControllerManager.GetCameraFor"/>) to <see cref="viewAnchor"/>'s
    /// position/rotation every frame. The pawn's own camera (if it has one) is never a render
    /// camera itself - it's purely a transform anchor for where the view should be.
    ///
    /// Runs after Cinemachine's brain (execution order 100), so a brain-driven anchor has already
    /// moved this frame when it's copied.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class PawnCameraComponent : MonoBehaviour, IPossessionHandler
    {
        [SerializeField]
        private Transform viewAnchor;

        [Tooltip("Optional. A (normally disabled) camera on the pawn whose field of view and clip planes are copied to the render camera - e.g. one a Cinemachine brain writes its lens into.")]
        [SerializeField]
        private Camera lensSource;

        private PlayerController _playerController;

        // The render camera whose lens we've overridden, and its lens beforehand - restored on unpossess
        // so e.g. an aim-zoom FOV doesn't follow the player back to the menus.
        private Camera _lensTarget;
        private (float Fov, float Near, float Far) _lensBefore;

        public void OnPossessed(PlayerController controller)
        {
            _playerController = controller;
        }

        public void OnUnpossessed(PlayerController controller)
        {
            if (_playerController == controller)
                _playerController = null;

            RestoreLens();
        }

        private void RestoreLens()
        {
            if (_lensTarget != null)
            {
                _lensTarget.fieldOfView = _lensBefore.Fov;
                _lensTarget.nearClipPlane = _lensBefore.Near;
                _lensTarget.farClipPlane = _lensBefore.Far;
            }

            _lensTarget = null;
        }

        // Unity's == null on a destroyed UnityEngine.Object reference returns true, so losing the
        // split-screen camera (e.g. via DisableSplitScreen) stops updates cleanly with no event wiring needed.
        private void LateUpdate()
        {
            // Unpossessed (including every remote player's copy of a networked pawn): leave the cameras alone.
            if (_playerController == null || viewAnchor == null)
                return;

            Camera targetCamera = PlayerControllerManager.Instance.GetCameraFor(_playerController);
            if (targetCamera == null)
                return;

            targetCamera.transform.SetPositionAndRotation(viewAnchor.position, viewAnchor.rotation);

            if (lensSource != null)
            {
                if (_lensTarget != targetCamera)
                {
                    RestoreLens();
                    _lensTarget = targetCamera;
                    _lensBefore = (targetCamera.fieldOfView, targetCamera.nearClipPlane, targetCamera.farClipPlane);
                }

                targetCamera.fieldOfView = lensSource.fieldOfView;
                targetCamera.nearClipPlane = lensSource.nearClipPlane;
                targetCamera.farClipPlane = lensSource.farClipPlane;
            }
        }
    }
}
