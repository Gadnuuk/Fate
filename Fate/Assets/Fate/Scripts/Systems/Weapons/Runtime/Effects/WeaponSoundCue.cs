using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// One weapon sound (e.g. "Rifle 5.56 fire"): a few clip variations - one picked per play,
    /// never the same twice in a row - with a volume and pitch range. Listed in a
    /// <see cref="WeaponSoundLibrary"/> so weapon setups pick from known sounds.
    /// </summary>
    [CreateAssetMenu(menuName = "Fate/Weapons/Effects/Sound Cue", fileName = "Sound_")]
    public class WeaponSoundCue : ScriptableObject
    {
        [Tooltip("Which sound this is for - weapon setups only offer it in that slot.")]
        [SerializeField] private WeaponSoundSlot slot;

        [Tooltip("Variations; one is picked each time.")]
        [SerializeField] private AudioClip[] clips = new AudioClip[0];

        [Tooltip("Volume picked between x and y each play.")]
        [SerializeField] private Vector2 volume = new(1f, 1f);

        [Tooltip("Pitch picked between x and y each play.")]
        [SerializeField] private Vector2 pitch = new(0.95f, 1.05f);

        [System.NonSerialized] private int _last = -1;

        public WeaponSoundSlot Slot => slot;

        /// <summary>Plays one variation on <paramref name="source"/>. Returns how many seconds it lasts (0 if nothing played).</summary>
        public float Play(AudioSource source, float volumeScale = 1f)
        {
            if (source == null)
                return 0f;

            AudioClip clip = Pick();
            if (clip == null)
                return 0f;

            source.pitch = Random.Range(pitch.x, pitch.y);
            source.PlayOneShot(clip, Random.Range(volume.x, volume.y) * volumeScale);
            return clip.length / Mathf.Max(0.01f, source.pitch);
        }

        /// <summary>Loops one variation on <paramref name="source"/> as its main clip (e.g. a grenade's fizzing fuse).</summary>
        public void PlayLoop(AudioSource source)
        {
            AudioClip clip = source != null ? Pick() : null;
            if (clip == null)
                return;

            source.clip = clip;
            source.loop = true;
            source.volume = Random.Range(volume.x, volume.y);
            source.pitch = Random.Range(pitch.x, pitch.y);
            source.Play();
        }

        /// <summary>One variation - never the same twice in a row - or null if it has none.</summary>
        public AudioClip Pick()
        {
            if (clips.Length == 0)
                return null;

            int index = Random.Range(0, clips.Length);
            if (clips.Length > 1 && index == _last)
                index = (index + 1) % clips.Length;
            _last = index;
            return clips[index];
        }
    }
}
