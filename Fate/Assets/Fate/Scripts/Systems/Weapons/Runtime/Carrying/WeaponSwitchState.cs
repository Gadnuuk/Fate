using System;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>What a <see cref="WeaponSwitchState"/> value drives.</summary>
    public enum WeaponSwitchChannel
    {
        RightHandIK,
        LeftHandIK,

        /// <summary>0 = weapon on its mount, 1 = in hand.</summary>
        InHand,

        /// <summary>0 = no in-hand offset, 1 = the weapon's full in-hand offset.</summary>
        InHandOffset,

        /// <summary>0 = held in the right hand, 1 = in the left.</summary>
        HeldInLeftHand,
    }

    public enum WeaponHand
    {
        Right,
        Left,
    }

    /// <summary>
    /// Sits on a weapon-layer Animator state (a put-away, draw or spawn-draw clip) and times the
    /// weapon switch to it: curves for hand IK, mount-to-hand blend and in-hand offset over the
    /// clip, plus one-off value changes and grip changes at set points. Reports to the
    /// <see cref="WeaponSwitcher"/> on the same character.
    ///
    /// Replaces the FPS/TPS kit's GunChange_SMB, whose events were looked up by name through
    /// reflection (a typo failed silently) and which ran the slot sequence itself.
    /// </summary>
    public class WeaponSwitchState : StateMachineBehaviour
    {
        public enum StateKind
        {
            /// <summary>Puts the held weapon away; at the end the switcher moves on to drawing the next one.</summary>
            PutAway,

            /// <summary>Draws the weapon being switched to.</summary>
            Draw,
        }

        [Serializable]
        public struct ChannelCurve
        {
            public WeaponSwitchChannel channel;
            public AnimationCurve curve;
        }

        [Serializable]
        public struct ChannelValue
        {
            public WeaponSwitchChannel channel;
            [Tooltip("Normalised clip time it's applied at. 0 = when the state starts.")]
            public float time;
            public float value;
        }

        [Serializable]
        public struct GripChange
        {
            public WeaponHand hand;
            public WeaponGrip grip;
            [Tooltip("Normalised clip time it's applied at. 0 = when the state starts.")]
            public float time;
        }

        [SerializeField] private StateKind kind = StateKind.Draw;

        [Tooltip("Normalised time at which a put-away is finished and the next weapon's draw starts.")]
        [Range(0f, 1f)]
        [SerializeField] private float endTime = 1f;

        [Tooltip("The switch starts when this state starts (weapon can't be fired or aimed).")]
        [SerializeField] private bool beginsSwitch;

        [Tooltip("The switch is over when this state ends.")]
        [SerializeField] private bool endsSwitch;

        [SerializeField] private ChannelCurve[] curves = new ChannelCurve[0];
        [SerializeField] private ChannelValue[] values = new ChannelValue[0];
        [SerializeField] private GripChange[] grips = new GripChange[0];

        // One copy of this behaviour exists per Animator at runtime, so per-play state can live here.
        private WeaponSwitcher _switcher;
        private bool[] _valueDone;
        private bool[] _gripDone;
        private bool _ended;

        public StateKind Kind => kind;

        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            if (_switcher == null)
                _switcher = animator.GetComponentInParent<WeaponSwitcher>();
            if (_switcher == null)
                return;

            _valueDone = new bool[values.Length];
            _gripDone = new bool[grips.Length];
            _ended = false;

            if (beginsSwitch)
                _switcher.OnSwitchStateBegan();

            Apply(0f, onEnter: true);
        }

        public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            if (_switcher == null || _ended)
                return;

            float t = stateInfo.normalizedTime;
            Apply(Mathf.Min(t, 1f), onEnter: false);

            if (kind == StateKind.PutAway && t >= endTime)
            {
                _ended = true;
                _switcher.OnPutAwayFinished(layerIndex);
            }
        }

        public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            if (_switcher != null && endsSwitch)
                _switcher.OnSwitchStateEnded();
        }

        private void Apply(float t, bool onEnter)
        {
            foreach (ChannelCurve c in curves)
            {
                if (c.curve != null && c.curve.length > 0)
                    _switcher.SetChannel(c.channel, c.curve.Evaluate(t));
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (_valueDone[i] || (onEnter ? values[i].time > 0f : t < values[i].time))
                    continue;
                _valueDone[i] = true;
                _switcher.SetChannel(values[i].channel, values[i].value);
            }

            for (int i = 0; i < grips.Length; i++)
            {
                if (_gripDone[i] || (onEnter ? grips[i].time > 0f : t < grips[i].time))
                    continue;
                _gripDone[i] = true;
                _switcher.SetGrip(grips[i].hand, grips[i].grip);
            }
        }
    }
}
