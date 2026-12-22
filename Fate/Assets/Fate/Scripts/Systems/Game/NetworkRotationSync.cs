using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Replicates the world rotation of child transforms the owner drives locally but that a
    /// NetworkTransform on the root doesn't cover - e.g. a character's look pivot (which aim rigs
    /// read) and its body yaw. The owner sends on network ticks when something turned past
    /// <see cref="sendThresholdDegrees"/>; every other copy eases toward the last values received.
    /// Late joiners get the latest values (buffered).
    /// </summary>
    public class NetworkRotationSync : NetworkBehaviour
    {
        [SerializeField] private Transform[] targets = new Transform[0];

        [SerializeField] private float sendThresholdDegrees = 0.5f;

        [Tooltip("How quickly non-owner copies catch up to received rotations. Higher = snappier.")]
        [SerializeField] private float smoothing = 20f;

        private Quaternion[] _lastSent;
        private Quaternion[] _received;
        private bool _hasReceived;
        private bool _subscribed;

        private void Awake()
        {
            _lastSent = new Quaternion[targets.Length];
            _received = new Quaternion[targets.Length];
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            TimeManager.OnTick += HandleTick;
            _subscribed = true;
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            if (_subscribed && TimeManager != null)
                TimeManager.OnTick -= HandleTick;
            _subscribed = false;
            _hasReceived = false;
        }

        private void HandleTick()
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            bool changed = false;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null && Quaternion.Angle(targets[i].rotation, _lastSent[i]) > sendThresholdDegrees)
                {
                    changed = true;
                    break;
                }
            }

            if (!changed)
                return;

            var rotations = new Quaternion[targets.Length];
            for (int i = 0; i < targets.Length; i++)
                rotations[i] = targets[i] != null ? targets[i].rotation : Quaternion.identity;

            rotations.CopyTo(_lastSent, 0);
            ServerSetRotations(rotations);
        }

        [ServerRpc]
        private void ServerSetRotations(Quaternion[] rotations)
        {
            Store(rotations);
            ObserversSetRotations(rotations);
        }

        [ObserversRpc(ExcludeOwner = true, BufferLast = true)]
        private void ObserversSetRotations(Quaternion[] rotations) => Store(rotations);

        private void Store(Quaternion[] rotations)
        {
            if (IsOwner || rotations == null || rotations.Length != _received.Length)
                return;

            rotations.CopyTo(_received, 0);
            _hasReceived = true;
        }

        private void Update()
        {
            if (!_hasReceived || IsOwner)
                return;

            float t = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null)
                    targets[i].rotation = Quaternion.Slerp(targets[i].rotation, _received[i], t);
            }
        }
    }
}
