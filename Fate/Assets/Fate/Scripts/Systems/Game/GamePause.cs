using System;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// The single switch for pausing gameplay on this machine. Pausing sets
    /// <see cref="Time.timeScale"/> to 0 (stops Update-driven movement that uses
    /// <see cref="Time.deltaTime"/>, physics, animation) and pauses audio. Input is stopped
    /// separately, by whoever pauses (see <c>PlayerMenuController</c>), through
    /// <see cref="PlayerController.SetContextOverride"/>.
    ///
    /// Only ever pause when every player in the session is on this machine (see
    /// <c>SessionManager.AllPlayersLocal</c>) - a remote peer's simulation can't be paused from here.
    /// Anything that must keep running while paused (UI animation, menu input repeat) uses
    /// unscaled time.
    /// </summary>
    public static class GamePause
    {
        private static float _timeScaleBeforePause = 1f;

        public static bool IsPaused { get; private set; }

        /// <summary>Raised whenever <see cref="IsPaused"/> changes. Argument is the new value.</summary>
        public static event Action<bool> PausedChanged;

        public static void Pause()
        {
            if (IsPaused)
                return;

            _timeScaleBeforePause = Time.timeScale;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            IsPaused = true;
            PausedChanged?.Invoke(true);
        }

        public static void Resume()
        {
            if (!IsPaused)
                return;

            Time.timeScale = _timeScaleBeforePause;
            AudioListener.pause = false;
            IsPaused = false;
            PausedChanged?.Invoke(false);
        }

        // Static state survives entering play mode when domain reload is disabled - start clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPaused = false;
            _timeScaleBeforePause = 1f;
            PausedChanged = null;
        }
    }
}
