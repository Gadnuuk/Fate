using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace Fate.Systems.Weapons
{
    /// <summary>
    /// Keeps other players' copies of a character showing the same weapons as its owner: what's
    /// carried (by archetype id), which weapon is in hand, aiming and the sight in use, reloads, and every
    /// shot fired (so muzzle flashes, tracers and impacts show for everyone). The owner decides
    /// everything - including what its shots hit - and the other copies only display it. Late
    /// joiners get the current weapons; past shots aren't replayed.
    ///
    /// On those copies the carrier, switcher, firing, ADS and reload stop reading input. Ammo
    /// counts aren't sent - the owner decides them. Offline (never
    /// spawned) this does nothing.
    /// </summary>
    public class WeaponNetworkSync : NetworkBehaviour
    {
        [SerializeField] private WeaponCarrier carrier;
        [SerializeField] private WeaponSwitcher switcher;
        [SerializeField] private WeaponFiring firing;
        [SerializeField] private WeaponAimDownSights aimDownSights;
        [SerializeField] private WeaponReload reload;

        private string[] _sentWeapons = new string[0];
        private int _sentEquipped = -2;
        private bool _sentAiming;
        private int _sentSight = -1;
        private byte _sentReload;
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
            TimeManager.OnTick += HandleTick;
            if (firing != null)
                firing.ShotFired += HandleShotFired;
            _subscribed = true;
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            if (_subscribed)
            {
                if (TimeManager != null)
                    TimeManager.OnTick -= HandleTick;
                if (firing != null)
                    firing.ShotFired -= HandleShotFired;
            }

            _subscribed = false;
        }

        // Owner.IsLocalClient, not IsOwner: IsOwner is always false in OnStartServer (FishNet only
        // sets it once the client side starts), which made a host's own pawn look remote and drop
        // its starting weapons.
        private void ApplyAuthority()
        {
            bool remote = !Owner.IsLocalClient;
            if (carrier != null) carrier.DrivenExternally = remote;
            if (switcher != null) switcher.DrivenExternally = remote;
            if (firing != null) firing.DrivenExternally = remote;
            if (aimDownSights != null) aimDownSights.DrivenExternally = remote;
            if (reload != null) reload.DrivenExternally = remote;
        }

        // --- Weapon state -----------------------------------------------------------------------

        private void HandleTick()
        {
            if (!IsOwner || !IsClientInitialized || carrier == null)
                return;

            string[] weapons = CarriedIds();
            int equipped = EquippedIndex();
            bool aiming = aimDownSights != null && aimDownSights.IsAiming;
            int sight = aimDownSights != null ? aimDownSights.SightIndex : 0;
            byte reloading = reload != null ? reload.NetworkState : (byte)0;

            if (SameIds(weapons, _sentWeapons) && equipped == _sentEquipped && aiming == _sentAiming && sight == _sentSight && reloading == _sentReload)
                return;

            _sentWeapons = weapons;
            _sentEquipped = equipped;
            _sentAiming = aiming;
            _sentSight = sight;
            _sentReload = reloading;
            ServerSetState(weapons, equipped, aiming, sight, reloading);
        }

        [ServerRpc]
        private void ServerSetState(string[] weapons, int equipped, bool aiming, int sight, byte reloading)
        {
            ApplyState(weapons, equipped, aiming, sight, reloading);
            ObserversSetState(weapons, equipped, aiming, sight, reloading);
        }

        [ObserversRpc(ExcludeOwner = true, BufferLast = true)]
        private void ObserversSetState(string[] weapons, int equipped, bool aiming, int sight, byte reloading) =>
            ApplyState(weapons, equipped, aiming, sight, reloading);

        private void ApplyState(string[] weapons, int equipped, bool aiming, int sight, byte reloading)
        {
            if (IsOwner || carrier == null)
                return;

            if (!SameIds(weapons, CarriedIds()))
            {
                carrier.Clear();
                foreach (string id in weapons ?? new string[0])
                {
                    WeaponArchetype archetype = WeaponCatalog.Find(id);
                    if (archetype != null)
                        carrier.Add(WeaponInstance.Create(archetype));
                    else
                        Debug.LogWarning($"{nameof(WeaponNetworkSync)}: unknown weapon id '{id}' - is it listed in the {nameof(WeaponCatalog)} (Resources/{WeaponCatalog.ResourcePath})?", this);
                }
            }

            if (switcher != null && equipped >= 0 && equipped < carrier.Carried.Count)
                switcher.Equip(carrier.Carried[equipped]);

            if (aimDownSights != null)
            {
                aimDownSights.SetSight(sight);
                aimDownSights.SetAiming(aiming);
            }

            // Ammo isn't sent - only that a reload is playing, so it shows.
            if (reload != null)
                reload.ApplyRemote(reloading);
        }

        private string[] CarriedIds()
        {
            var ids = new string[carrier.Carried.Count];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = carrier.Carried[i].Archetype.Id;
            return ids;
        }

        private int EquippedIndex()
        {
            CarriedWeapon current = switcher != null ? switcher.Current : null;
            for (int i = 0; i < carrier.Carried.Count; i++)
            {
                if (carrier.Carried[i] == current)
                    return i;
            }

            return -1;
        }

        private static bool SameIds(string[] a, string[] b)
        {
            int lengthA = a?.Length ?? 0;
            int lengthB = b?.Length ?? 0;
            if (lengthA != lengthB)
                return false;
            for (int i = 0; i < lengthA; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }

        // --- Shots ------------------------------------------------------------------------------

        private void HandleShotFired(ShotData shot)
        {
            if (IsOwner && IsClientInitialized)
                ServerShot(shot.Points, shot.Normals, shot.Surfaces);
        }

        // The server only relays: effects are for clients (a host's client half gets the observer call).
        [ServerRpc]
        private void ServerShot(Vector3[] points, Vector3[] normals, byte[] surfaces) =>
            ObserversShot(points, normals, surfaces);

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversShot(Vector3[] points, Vector3[] normals, byte[] surfaces)
        {
            if (!IsOwner && firing != null)
                firing.PlayRemoteShot(new ShotData { Points = points, Normals = normals, Surfaces = surfaces });
        }
    }
}
