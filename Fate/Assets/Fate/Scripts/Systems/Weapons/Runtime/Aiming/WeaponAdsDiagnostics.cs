using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Debug overlay for aim-down-sights jitter. Each frame, after the rig and the camera have run,
    /// it measures where the active sight ends up relative to the eye and how much that moves frame
    /// to frame, alongside the state of each pose layer, and keeps the worst values over a short
    /// window. Drop it anywhere on the player (it finds the rest in the character) and enter play.
    /// Remove when done.
    /// </summary>
    [DefaultExecutionOrder(150)] // after CharacterRigRunner (-50) and the Cinemachine brain (100)
    public class WeaponAdsDiagnostics : MonoBehaviour
    {
        [SerializeField] private WeaponAimDownSights ads;
        [SerializeField] private WeaponAimAlignment alignment;
        [SerializeField] private WeaponSway sway;
        [SerializeField] private WeaponCollision collision;

        [Tooltip("Seconds the worst-case values are held for.")]
        [SerializeField] private float window = 1f;

        [SerializeField] private bool showOverlay = true;

        [Tooltip("Log every second (noisy). Off: only log a warning when a spike crosses the thresholds below.")]
        [SerializeField] private bool logEverySecond = false;

        [Tooltip("Warn when the sight moves more than this on screen (relative to the eye) in one frame.")]
        [SerializeField] private float jitterWarnMm = 3f;

        [Tooltip("Warn when the sight is further than this from the eye while fully aimed.")]
        [SerializeField] private float errorWarnMm = 10f;

        private Vector3 _lastSightInEye;
        private Vector3 _lastEyeWorld;
        private bool _hasLast;

        private float _windowStart;
        private int _frames, _blockedFlips;
        private bool _lastBlocked;
        private float _maxSightErrorMm, _maxSightJitterMm, _maxEyeStepMm, _maxSway, _minWeight = 1f, _maxDt, _minDt = 1f;

        private string _text = "";

        private void Awake()
        {
            Transform root = GetComponentInParent<CharacterController>() is { } cc ? cc.transform : transform.root;
            if (ads == null) ads = root.GetComponentInChildren<WeaponAimDownSights>(true);
            if (alignment == null) alignment = root.GetComponentInChildren<WeaponAimAlignment>(true);
            if (sway == null) sway = root.GetComponentInChildren<WeaponSway>(true);
            if (collision == null) collision = root.GetComponentInChildren<WeaponCollision>(true);
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            WeaponSightPoint sight = ads != null ? ads.ActiveSight : null;
            Transform eye = alignment != null ? alignment.EyePoint : null;

            if (sight == null || eye == null)
            {
                _hasLast = false;
                _text = "ADS diagnostics: not aiming";
                return;
            }

            // Sight position in the eye's space: (0,0,0) means perfectly on the eye. Frame-to-frame
            // change here is what you see as the gun moving on screen.
            Vector3 sightInEye = eye.InverseTransformPoint(sight.transform.position);
            float errorMm = sightInEye.magnitude * 1000f;
            float jitterMm = _hasLast ? (sightInEye - _lastSightInEye).magnitude * 1000f : 0f;
            // How far the eye itself moved in world space this frame (walking speed x dt, plus head bob).
            float eyeStepMm = _hasLast ? (eye.position - _lastEyeWorld).magnitude * 1000f : 0f;

            _lastSightInEye = sightInEye;
            _lastEyeWorld = eye.position;
            _hasLast = true;

            bool blocked = collision != null && collision.IsBlocked;
            if (blocked != _lastBlocked) _blockedFlips++;

            // Catch the spike as it happens, with a snapshot of every suspect on that frame.
            bool settled = alignment.Weight > 0.99f;
            if (jitterMm > jitterWarnMm || (settled && errorMm > errorWarnMm) || blocked != _lastBlocked)
            {
                Debug.LogWarning(
                    $"ADS spike f{Time.frameCount}: jitter {jitterMm:0.0}mm, off-eye {errorMm:0.0}mm, " +
                    $"weight {alignment.Weight:0.000}, blocked {blocked} (was {_lastBlocked}), " +
                    $"sway {(sway != null ? sway.SwayDegrees : 0f):0.00}deg, dt {dt * 1000f:0.0}ms, " +
                    $"eye step {eyeStepMm:0.0}mm, timeScale {Time.timeScale}", this);
            }

            _lastBlocked = blocked;

            _frames++;
            _maxSightErrorMm = Mathf.Max(_maxSightErrorMm, errorMm);
            _maxSightJitterMm = Mathf.Max(_maxSightJitterMm, jitterMm);
            _maxEyeStepMm = Mathf.Max(_maxEyeStepMm, eyeStepMm);
            _maxSway = Mathf.Max(_maxSway, sway != null ? sway.SwayDegrees : 0f);
            _minWeight = Mathf.Min(_minWeight, alignment.Weight);
            _maxDt = Mathf.Max(_maxDt, dt);
            _minDt = Mathf.Min(_minDt, dt);

            if (Time.unscaledTime - _windowStart >= window)
            {
                _text =
                    $"ADS diagnostics (worst over {window:0.#}s, {_frames / window:0} fps)\n" +
                    $"dt min/max:        {_minDt * 1000f:0.0} / {_maxDt * 1000f:0.0} ms\n" +
                    $"sight off eye:     {_maxSightErrorMm:0.0} mm\n" +
                    $"sight jitter/frame:{_maxSightJitterMm:0.0} mm\n" +
                    $"eye step/frame:    {_maxEyeStepMm:0.0} mm\n" +
                    $"align weight min:  {_minWeight:0.000}\n" +
                    $"sway max:          {_maxSway:0.00} deg\n" +
                    $"wall-block flips:  {_blockedFlips}";

                if (logEverySecond)
                    Debug.Log(_text.Replace('\n', '|'), this);

                _windowStart = Time.unscaledTime;
                _frames = _blockedFlips = 0;
                _maxSightErrorMm = _maxSightJitterMm = _maxEyeStepMm = _maxSway = _maxDt = 0f;
                _minWeight = 1f;
                _minDt = 1f;
            }
        }

        private void OnGUI()
        {
            if (!showOverlay || string.IsNullOrEmpty(_text))
                return;

            GUI.Box(new Rect(10, 10, 330, 140), GUIContent.none);
            GUI.Label(new Rect(18, 14, 320, 135), _text);
        }
    }
}
