using System;
using Cinemachine;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>The camera views a <see cref="CharacterViewModes"/> cycles through, in order.</summary>
    public enum CharacterViewMode
    {
        FirstPerson,
        ThirdPersonRight,
        ThirdPersonLeft,
    }

    /// <summary>
    /// Picks which of the character's Cinemachine virtual cameras is live: first person, third
    /// person over either shoulder (cycled by the view-toggle input), and the aim camera layered
    /// over both while aiming down sights.
    ///
    /// Ported from the FPS/TPS kit's CameraSwitcher. Aiming no longer reaches into the movement
    /// code; <see cref="CharacterAimDownSights"/> owns that.
    /// </summary>
    public class CharacterViewModes : MonoBehaviour
    {
        [SerializeField] private CinemachineVirtualCamera firstPersonCamera;
        [SerializeField] private CinemachineVirtualCamera thirdPersonCamera;
        [SerializeField] private CinemachineVirtualCamera aimCamera;

        [Tooltip("The view the character starts in.")]
        [SerializeField] private CharacterViewMode startView = CharacterViewMode.FirstPerson;

        [Header("Priorities")]
        [SerializeField] private int livePriority = 1;
        [SerializeField] private int aimPriority = 2;

        private ICharacterInput _input;
        private Cinemachine3rdPersonFollow _thirdPersonFollow;

        public CharacterViewMode CurrentView { get; private set; }

        public bool IsAiming { get; private set; }

        public bool IsFirstPerson => CurrentView == CharacterViewMode.FirstPerson;

        /// <summary>Raised after the view changes.</summary>
        public event Action<CharacterViewMode> ViewChanged;

        private void Awake()
        {
            _input = CharacterInputSource.Find(this);
            if (thirdPersonCamera != null)
                _thirdPersonFollow = thirdPersonCamera.GetCinemachineComponent<Cinemachine3rdPersonFollow>();

            SetView(startView);
            SetAiming(false);
        }

        private void Update()
        {
            if (_input.ViewTogglePressed)
                CycleView();
        }

        /// <summary>First person -> third person right shoulder -> third person left shoulder -> first person.</summary>
        public void CycleView()
        {
            int count = Enum.GetValues(typeof(CharacterViewMode)).Length;
            SetView((CharacterViewMode)(((int)CurrentView + 1) % count));
        }

        public void SetView(CharacterViewMode view)
        {
            CurrentView = view;

            bool firstPerson = view == CharacterViewMode.FirstPerson;
            if (firstPersonCamera != null)
                firstPersonCamera.Priority = firstPerson ? livePriority : 0;
            if (thirdPersonCamera != null)
                thirdPersonCamera.Priority = firstPerson ? 0 : livePriority;

            // CameraSide mirrors the shoulder offset: 1 = right shoulder, 0 = left.
            if (!firstPerson && _thirdPersonFollow != null)
                _thirdPersonFollow.CameraSide = view == CharacterViewMode.ThirdPersonRight ? 1f : 0f;

            ViewChanged?.Invoke(view);
        }

        /// <summary>Brings the aim camera in over the current view, or takes it away.</summary>
        public void SetAiming(bool aiming)
        {
            IsAiming = aiming;
            if (aimCamera != null)
                aimCamera.Priority = aiming ? aimPriority : 0;
        }
    }
}
