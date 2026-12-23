using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>A quick streak from the muzzle to where a hitscan shot landed, fading out.</summary>
    [RequireComponent(typeof(LineRenderer))]
    public class WeaponTracer : MonoBehaviour
    {
        [SerializeField] private float duration = 0.06f;

        [Tooltip("Length of the visible streak, in metres. It travels from the muzzle to the hit over the duration.")]
        [SerializeField] private float streakLength = 6f;

        private LineRenderer _line;
        private Vector3 _from;
        private Vector3 _to;
        private float _elapsed;

        public float Duration => duration;

        private void Awake()
        {
            _line = GetComponent<LineRenderer>();
            _line.positionCount = 2;
            _line.useWorldSpace = true;
        }

        public void Show(Vector3 from, Vector3 to)
        {
            _from = from;
            _to = to;
            _elapsed = 0f;
            UpdateLine();
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            UpdateLine();
        }

        private void UpdateLine()
        {
            float length = Vector3.Distance(_from, _to);
            float t = duration > 0f ? Mathf.Clamp01(_elapsed / duration) : 1f;

            // The streak's head travels to the hit; its tail follows streakLength behind.
            float head = Mathf.Lerp(Mathf.Min(streakLength, length), length, t);
            float tail = Mathf.Max(0f, head - streakLength);
            Vector3 direction = length > 0f ? (_to - _from) / length : Vector3.forward;

            _line.SetPosition(0, _from + direction * tail);
            _line.SetPosition(1, _from + direction * head);
        }
    }
}
