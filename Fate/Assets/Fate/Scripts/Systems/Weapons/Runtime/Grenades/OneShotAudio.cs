using System.Collections.Generic;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Plays a <see cref="WeaponSoundCue"/> at a point in the world from a small pool of audio
    /// sources - for sounds whose owner may be gone before they finish (a grenade's detonation, a
    /// throw from a despawning character). Nothing is created or destroyed per sound, and the
    /// range can be set per call.
    /// </summary>
    public static class OneShotAudio
    {
        private sealed class Voice
        {
            public AudioSource Source;
            public float BusyUntil;
        }

        private static readonly List<Voice> Voices = new();
        private static Transform _root;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Voices.Clear();
            _root = null;
        }

        public static void Play(WeaponSoundCue cue, Vector3 position, float maxDistance = 50f, float volumeScale = 1f)
        {
            if (cue == null)
                return;

            Voice voice = FreeVoice();
            AudioSource source = voice.Source;
            source.transform.position = position;
            source.maxDistance = Mathf.Max(1f, maxDistance);
            // PlayOneShot doesn't show in isPlaying, so the voice is held for the clip's length.
            voice.BusyUntil = Time.unscaledTime + cue.Play(source, volumeScale);
        }

        private static Voice FreeVoice()
        {
            for (int i = Voices.Count - 1; i >= 0; i--)
            {
                Voice candidate = Voices[i];
                if (candidate.Source == null)
                    Voices.RemoveAt(i);
                else if (Time.unscaledTime >= candidate.BusyUntil)
                    return candidate;
            }

            if (_root == null)
            {
                var rootObject = new GameObject("[OneShotAudio]");
                Object.DontDestroyOnLoad(rootObject);
                _root = rootObject.transform;
            }

            var go = new GameObject("OneShot");
            go.transform.SetParent(_root, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.dopplerLevel = 0f;

            var voice = new Voice { Source = source };
            Voices.Add(voice);
            return voice;
        }
    }
}
