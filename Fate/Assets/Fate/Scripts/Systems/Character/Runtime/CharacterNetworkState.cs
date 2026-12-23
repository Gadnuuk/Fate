using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Shares the character state other players need to see but that isn't a transform or an
    /// Animator parameter: how far they're leaning. The owner sends changes on network ticks;
    /// every other copy applies them to <see cref="CharacterLean"/>, which stops reading input on
    /// those copies. Late joiners get the latest value. Offline (never spawned) it does nothing
    /// and the lean runs from local input. (Weapon state is synced by the weapon layer.)
    /// </summary>
    public class CharacterNetworkState : NetworkBehaviour
    {
        [SerializeField] private CharacterLean lean;

        [Tooltip("Smallest lean change worth sending.")]
        [SerializeField] private float leanSendThreshold = 0.02f;

        private float _lastSentLean;
        private bool _subscribed;

        // Authority is applied on whichever start runs; on a host both run.
        public override void OnStartServer()
        {
            base.OnStartServer();
            ApplyAuthority();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            ApplyAuthority();
        }

        public override void OnOwnershipServer(FishNet.Connection.NetworkConnection prevOwner)
        {
            base.OnOwnershipServer(prevOwner);
            ApplyAuthority();
        }

        public override void OnOwnershipClient(FishNet.Connection.NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            ApplyAuthority();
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
        }

        private void ApplyAuthority()
        {
            bool remote = !Owner.IsLocalClient; // IsOwner is always false in OnStartServer
            if (lean != null)
                lean.DrivenExternally = remote;
        }

        private void HandleTick()
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            float leanTarget = lean != null ? lean.Target : 0f;
            if (Mathf.Abs(leanTarget - _lastSentLean) < leanSendThreshold)
                return;

            // Always land exactly on 0 so a released lean doesn't stick at the threshold.
            if (Mathf.Abs(leanTarget) < leanSendThreshold)
                leanTarget = 0f;

            _lastSentLean = leanTarget;
            ServerSetLean(leanTarget);
        }

        [ServerRpc]
        private void ServerSetLean(float leanTarget)
        {
            Apply(leanTarget);
            ObserversSetLean(leanTarget);
        }

        [ObserversRpc(ExcludeOwner = true, BufferLast = true)]
        private void ObserversSetLean(float leanTarget) => Apply(leanTarget);

        private void Apply(float leanTarget)
        {
            if (!IsOwner && lean != null)
                lean.SetNetworkTarget(leanTarget);
        }
    }
}
