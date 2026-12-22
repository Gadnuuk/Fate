using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Fate.Systems.Settings
{
    public enum AudioChannel
    {
        Music,
        Sfx,
        Dialogue,
    }

    /// <summary>
    /// Master, music, sound effects and dialogue volume.
    ///
    /// With an <see cref="AudioMixer"/> assigned, each volume drives that mixer's exposed
    /// parameter (in decibels), and sources should route to the matching mixer group. Without
    /// one, master drives <see cref="AudioListener.volume"/> and each channel volume is published
    /// through <see cref="GetChannelVolume"/> for <see cref="AudioChannelSource"/> to scale its
    /// <see cref="AudioSource"/> by.
    /// </summary>
    [CreateAssetMenu(fileName = "AudioSettings", menuName = "Fate/Settings/Audio Settings")]
    public class AudioSettingsCategory : SettingsCategory
    {
        private const float MinDecibels = -80f;

        [Tooltip("Optional. When set, volumes are applied through the exposed parameters below instead of AudioListener/AudioChannelSource.")]
        [SerializeField] private AudioMixer mixer;

        [SerializeField] private string masterParameter = "MasterVolume";
        [SerializeField] private string musicParameter = "MusicVolume";
        [SerializeField] private string sfxParameter = "SfxVolume";
        [SerializeField] private string dialogueParameter = "DialogueVolume";

        private SliderSetting _master;
        private SliderSetting _music;
        private SliderSetting _sfx;
        private SliderSetting _dialogue;

        private static readonly float[] ChannelVolumes = { 1f, 1f, 1f };

        /// <summary>True when volumes go through the mixer - <see cref="AudioChannelSource"/> then leaves its source alone.</summary>
        public static bool UsesMixer { get; private set; }

        /// <summary>Raised after volumes are applied.</summary>
        public static event Action VolumesChanged;

        /// <summary>The player's volume (0-1) for <paramref name="channel"/>, excluding master. Always 1 while a mixer handles volume.</summary>
        public static float GetChannelVolume(AudioChannel channel) => UsesMixer ? 1f : ChannelVolumes[(int)channel];

        protected override void BuildItems(List<SettingItem> items)
        {
            _master = CreateVolume("master", "Master Volume", "Overall volume of everything.");
            _music = CreateVolume("music", "Music Volume", "Volume of the soundtrack.");
            _sfx = CreateVolume("sfx", "Effects Volume", "Volume of sound effects.");
            _dialogue = CreateVolume("dialogue", "Dialogue Volume", "Volume of voices and dialogue.");

            items.Add(_master);
            items.Add(_music);
            items.Add(_sfx);
            items.Add(_dialogue);
        }

        private static SliderSetting CreateVolume(string key, string label, string description) =>
            new(key, label, 1f, 0f, 1f, 0.05f)
            {
                Description = description,
                Format = value => $"{Mathf.RoundToInt(value * 100f)}%",
            };

        public override void ApplyAll()
        {
            UsesMixer = mixer != null;

            if (UsesMixer)
            {
                SetMixerVolume(masterParameter, _master.Value);
                SetMixerVolume(musicParameter, _music.Value);
                SetMixerVolume(sfxParameter, _sfx.Value);
                SetMixerVolume(dialogueParameter, _dialogue.Value);
                AudioListener.volume = 1f;
            }
            else
            {
                AudioListener.volume = _master.Value;
            }

            ChannelVolumes[(int)AudioChannel.Music] = _music.Value;
            ChannelVolumes[(int)AudioChannel.Sfx] = _sfx.Value;
            ChannelVolumes[(int)AudioChannel.Dialogue] = _dialogue.Value;

            VolumesChanged?.Invoke();
        }

        private void SetMixerVolume(string parameter, float linear)
        {
            if (string.IsNullOrEmpty(parameter))
                return;

            float decibels = linear <= 0.0001f ? MinDecibels : Mathf.Max(MinDecibels, Mathf.Log10(linear) * 20f);
            if (!mixer.SetFloat(parameter, decibels))
                Debug.LogWarning($"{nameof(AudioSettingsCategory)}: mixer '{mixer.name}' has no exposed parameter '{parameter}'.", this);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            UsesMixer = false;
            VolumesChanged = null;
            for (int i = 0; i < ChannelVolumes.Length; i++)
                ChannelVolumes[i] = 1f;
        }
    }
}
