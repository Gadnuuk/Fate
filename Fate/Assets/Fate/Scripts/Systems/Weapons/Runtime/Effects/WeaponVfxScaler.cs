using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Keeps a spawned effect at its <see cref="WeaponVfx"/>'s <see cref="WeaponVfx.Scale"/>, every
    /// frame, so changing the scale (Weapon Libraries window or the VFX asset) shows at once in play
    /// mode - on effects already out as well as new ones. Scales the transform, makes particle
    /// systems follow it, and widens line / trail renderers and light ranges to match.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeaponVfxScaler : MonoBehaviour
    {
        private WeaponVfx _source;
        private float _applied = float.NaN;

        // The instance's own values, captured once - pooled instances are bound again and again.
        private bool _captured;
        private Vector3 _baseScale;
        private ParticleSystem[] _particles;
        private ParticleSystemScalingMode[] _baseModes;
        private LineRenderer[] _lines;
        private float[] _baseLineWidths;
        private TrailRenderer[] _trails;
        private float[] _baseTrailWidths;
        private Light[] _lights;
        private float[] _baseLightRanges;

        /// <summary>Scales <paramref name="instance"/> by <paramref name="source"/>'s scale from now on.</summary>
        public static void Bind(GameObject instance, WeaponVfx source)
        {
            if (instance == null || source == null)
                return;
            if (!instance.TryGetComponent(out WeaponVfxScaler scaler))
                scaler = instance.AddComponent<WeaponVfxScaler>();
            scaler._source = source;
            scaler._applied = float.NaN;
            scaler.Apply();
        }

        private void LateUpdate()
        {
            if (_source != null && !Mathf.Approximately(_source.Scale, _applied))
                Apply();
        }

        private void Capture()
        {
            _captured = true;
            _baseScale = transform.localScale;

            _particles = GetComponentsInChildren<ParticleSystem>(true);
            _baseModes = new ParticleSystemScalingMode[_particles.Length];
            for (int i = 0; i < _particles.Length; i++)
                _baseModes[i] = _particles[i].main.scalingMode;

            _lines = GetComponentsInChildren<LineRenderer>(true);
            _baseLineWidths = new float[_lines.Length];
            for (int i = 0; i < _lines.Length; i++)
                _baseLineWidths[i] = _lines[i].widthMultiplier;

            _trails = GetComponentsInChildren<TrailRenderer>(true);
            _baseTrailWidths = new float[_trails.Length];
            for (int i = 0; i < _trails.Length; i++)
                _baseTrailWidths[i] = _trails[i].widthMultiplier;

            _lights = GetComponentsInChildren<Light>(true);
            _baseLightRanges = new float[_lights.Length];
            for (int i = 0; i < _lights.Length; i++)
                _baseLightRanges[i] = _lights[i].range;
        }

        private void Apply()
        {
            if (_source == null)
                return;
            if (!_captured)
                Capture();

            float scale = _source.Scale;
            _applied = scale;
            transform.localScale = _baseScale * scale;

            // Particle systems in Local mode ignore their parents' scale; Hierarchy makes the whole
            // effect follow the root. Left as authored at scale 1 so unscaled effects look unchanged.
            bool scaled = !Mathf.Approximately(scale, 1f);
            for (int i = 0; i < _particles.Length; i++)
            {
                if (_particles[i] == null)
                    continue;
                ParticleSystem.MainModule main = _particles[i].main;
                main.scalingMode = scaled ? ParticleSystemScalingMode.Hierarchy : _baseModes[i];
            }

            // These work in world units, which the transform's scale doesn't reach.
            for (int i = 0; i < _lines.Length; i++)
                if (_lines[i] != null)
                    _lines[i].widthMultiplier = _baseLineWidths[i] * scale;
            for (int i = 0; i < _trails.Length; i++)
                if (_trails[i] != null)
                    _trails[i].widthMultiplier = _baseTrailWidths[i] * scale;
            for (int i = 0; i < _lights.Length; i++)
                if (_lights[i] != null)
                    _lights[i].range = _baseLightRanges[i] * scale;
        }
    }
}
