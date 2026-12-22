using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Keeps the listed components running only on the copy of a networked pawn its owner
    /// controls. Every other copy (other clients, and the server when a remote client owns it)
    /// gets its state from network sync instead - e.g. a character mover that would otherwise
    /// apply gravity and fight the NetworkTransform. Offline (never spawned) nothing is touched.
    /// </summary>
    public class OwnerOnlyBehaviours : NetworkBehaviour
    {
        [SerializeField] private Behaviour[] behaviours = new Behaviour[0];

        // Ownership is applied on whichever start runs; on a host both run and the client one lands last.
        public override void OnStartServer()
        {
            base.OnStartServer();
            Apply();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            Apply();
        }

        public override void OnOwnershipServer(NetworkConnection prevOwner)
        {
            base.OnOwnershipServer(prevOwner);
            Apply();
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            Apply();
        }

        private void Apply()
        {
            bool owner = IsOwner;
            foreach (Behaviour behaviour in behaviours)
            {
                if (behaviour != null)
                    behaviour.enabled = owner;
            }
        }
    }
}
