using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Shows a character's grenades to other players: every throw (so their copies fly the same
    /// grenade) and where it went off (so the blast lands in the same place even if their
    /// physics drifted). The owner decides everything, hits included; other copies only display
    /// it. Supplies aren't sent - the owner decides them. Late joiners don't see grenades already
    /// in the air. Offline (never spawned) this does nothing.
    /// </summary>
    public class GrenadeNetworkSync : NetworkBehaviour
    {
        [SerializeField] private GrenadeThrower thrower;

        private bool _subscribed;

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

        public override void OnOwnershipServer(NetworkConnection prevOwner)
        {
            base.OnOwnershipServer(prevOwner);
            ApplyAuthority();
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            ApplyAuthority();
        }

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            if (thrower != null)
            {
                thrower.Thrown += HandleThrown;
                thrower.Detonated += HandleDetonated;
                _subscribed = true;
            }
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            if (_subscribed && thrower != null)
            {
                thrower.Thrown -= HandleThrown;
                thrower.Detonated -= HandleDetonated;
            }

            _subscribed = false;
        }

        // Owner.IsLocalClient, not IsOwner - see WeaponNetworkSync.ApplyAuthority.
        private void ApplyAuthority()
        {
            if (thrower != null)
                thrower.DrivenExternally = !Owner.IsLocalClient;
        }

        // --- Throws -----------------------------------------------------------------------------

        private void HandleThrown(GrenadeThrow data)
        {
            if (IsOwner && IsClientInitialized && data.Archetype != null)
                ServerThrow(data.Archetype.Id, data.ThrowId, data.Position, data.Velocity, data.AngularVelocity, data.Fuse);
        }

        // The server only relays: a host's client half gets the observer call.
        [ServerRpc]
        private void ServerThrow(string archetypeId, int throwId, Vector3 position, Vector3 velocity, Vector3 angularVelocity, float fuse) =>
            ObserversThrow(archetypeId, throwId, position, velocity, angularVelocity, fuse);

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversThrow(string archetypeId, int throwId, Vector3 position, Vector3 velocity, Vector3 angularVelocity, float fuse)
        {
            if (IsOwner || thrower == null)
                return;

            GrenadeArchetype archetype = Find(archetypeId);
            if (archetype == null)
                return;

            thrower.SpawnRemote(new GrenadeThrow
            {
                ThrowId = throwId,
                Archetype = archetype,
                Position = position,
                Velocity = velocity,
                AngularVelocity = angularVelocity,
                Fuse = fuse,
            });
        }

        // --- Detonations ------------------------------------------------------------------------

        private void HandleDetonated(GrenadeDetonation detonation)
        {
            if (detonation.IsAuthority && IsOwner && IsClientInitialized && detonation.Archetype != null)
                ServerDetonate(detonation.Archetype.Id, detonation.ThrowId, detonation.Point, detonation.Normal);
        }

        [ServerRpc]
        private void ServerDetonate(string archetypeId, int throwId, Vector3 point, Vector3 normal) =>
            ObserversDetonate(archetypeId, throwId, point, normal);

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversDetonate(string archetypeId, int throwId, Vector3 point, Vector3 normal)
        {
            if (!IsOwner && thrower != null)
                thrower.ApplyRemoteDetonation(throwId, Find(archetypeId), point, normal);
        }

        private GrenadeArchetype Find(string id)
        {
            GrenadeArchetype archetype = GrenadeCatalog.Find(id);
            if (archetype == null)
                Debug.LogWarning($"{nameof(GrenadeNetworkSync)}: unknown grenade id '{id}' - is it listed in the {nameof(GrenadeCatalog)} (Resources/{GrenadeCatalog.ResourcePath})?", this);
            return archetype;
        }
    }
}
