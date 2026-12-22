using UnityEngine;

namespace Fate.Systems.Game
{
    /// <summary>
    /// Turns parts of a <see cref="Pawn"/> on only while a <see cref="PlayerController"/> drives it -
    /// e.g. a Cinemachine brain and virtual cameras, or a screen-space HUD. Remote players' copies of
    /// a networked pawn are never possessed on this machine, so their cameras and HUDs stay off and
    /// can't fight the local player's.
    /// </summary>
    [RequireComponent(typeof(Pawn))]
    public class PossessionActivator : MonoBehaviour, IPossessionHandler
    {
        [SerializeField] private Behaviour[] behaviours = new Behaviour[0];
        [SerializeField] private GameObject[] gameObjects = new GameObject[0];

        private void Awake()
        {
            // A global pawn can already be possessed by now (Pawn.OnEnable may run before this Awake).
            SetActive(GetComponent<Pawn>().IsPossessed);
        }

        public void OnPossessed(PlayerController controller) => SetActive(true);

        public void OnUnpossessed(PlayerController controller) => SetActive(false);

        private void SetActive(bool active)
        {
            foreach (Behaviour behaviour in behaviours)
            {
                if (behaviour != null)
                    behaviour.enabled = active;
            }

            foreach (GameObject go in gameObjects)
            {
                if (go != null)
                    go.SetActive(active);
            }
        }
    }
}
