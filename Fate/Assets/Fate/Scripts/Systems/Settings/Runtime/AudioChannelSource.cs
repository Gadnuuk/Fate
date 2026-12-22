using UnityEngine;

namespace Fate.Systems.Settings
{
    /// <summary>
    /// Tags an <see cref="AudioSource"/> as music, effects or dialogue so the player's volume for
    /// that channel applies to it. Scales the source's authored volume by
    /// <see cref="AudioSettingsCategory.GetChannelVolume"/>; does nothing while an audio mixer
    /// handles volume (route the source to the mixer group instead).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class AudioChannelSource : MonoBehaviour
    {
        [SerializeField] private AudioChannel channel = AudioChannel.Sfx;

        private AudioSource _source;
        private float _baseVolume;

        public AudioChannel Channel => channel;

        /// <summary>The source's volume before the channel volume is applied. Set this instead of <see cref="AudioSource.volume"/>.</summary>
        public float BaseVolume
        {
            get => _baseVolume;
            set
            {
                _baseVolume = value;
                Apply();
            }
        }

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            _baseVolume = _source.volume;
        }

        private void OnEnable()
        {
            AudioSettingsCategory.VolumesChanged += Apply;
            Apply();
        }

        private void OnDisable() => AudioSettingsCategory.VolumesChanged -= Apply;

        private void Apply() => _source.volume = _baseVolume * AudioSettingsCategory.GetChannelVolume(channel);
    }
}
