using System.Collections.Generic;
using Fate.Systems.Game;
using Fate.Systems.PlayerMenu;
using Fate.Systems.Utilities;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fate.Systems.PlayerHud
{
    /// <summary>
    /// Owns one HUD frame per local player: an empty <see cref="VisualElement"/> sized to that
    /// player's camera viewport (its split-screen rect, or the full screen otherwise). HUD widgets
    /// (health, ammo, prompts...) get added into a player's frame via <see cref="TryGetHudRoot"/>;
    /// none exist yet.
    ///
    /// A frame is only shown while its player is driving a pawn and the player menu is closed.
    /// Frames follow <see cref="PlayerControllerManager.LayoutChanged"/>: new players get a frame,
    /// departed players lose theirs, and every frame is re-sized - existing frames (and anything
    /// added to them) are kept, not rebuilt.
    ///
    /// Lives in the always-loaded ui boot scene, below the player menu.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class PlayerHudManager : PersistentSingleton<PlayerHudManager>
    {
        private VisualElement _root;
        private readonly Dictionary<PlayerController, VisualElement> _hudsByController = new();

        private void OnEnable()
        {
            if (Instance != this)
                return;

            _root = GetComponent<UIDocument>().rootVisualElement.Q("player-hud-root");
            PlayerControllerManager.Instance.LayoutChanged += RefreshLayout;
            RefreshLayout();
        }

        private void OnDisable()
        {
            PlayerControllerManager manager = FindFirstObjectByType<PlayerControllerManager>();
            if (manager != null)
                manager.LayoutChanged -= RefreshLayout;

            _hudsByController.Clear();
        }

        /// <summary>The HUD frame for <paramref name="controller"/> - add widgets as children. False for the global controller or a player without a frame yet.</summary>
        public bool TryGetHudRoot(PlayerController controller, out VisualElement hudRoot) =>
            _hudsByController.TryGetValue(controller, out hudRoot);

        private void RefreshLayout()
        {
            if (_root == null)
                return;

            PlayerControllerManager manager = PlayerControllerManager.Instance;
            var current = new HashSet<PlayerController>(manager.ActiveControllers);

            // Drop frames for players that are gone.
            var removed = new List<PlayerController>();
            foreach (KeyValuePair<PlayerController, VisualElement> pair in _hudsByController)
            {
                if (pair.Key == null || !current.Contains(pair.Key))
                {
                    pair.Value.RemoveFromHierarchy();
                    removed.Add(pair.Key);
                }
            }
            foreach (PlayerController controller in removed)
                _hudsByController.Remove(controller);

            foreach (PlayerController controller in manager.ActiveControllers)
            {
                if (controller == null)
                    continue;

                if (!_hudsByController.TryGetValue(controller, out VisualElement hud))
                {
                    hud = new VisualElement { name = $"player-hud-{_hudsByController.Count}", pickingMode = PickingMode.Ignore };
                    hud.AddToClassList("player-hud");
                    _root.Add(hud);
                    _hudsByController[controller] = hud;
                }

                Camera camera = manager.GetCameraFor(controller);
                ApplyViewport(hud, camera != null ? camera.rect : new Rect(0f, 0f, 1f, 1f));
            }
        }

        // Camera rects are normalized with the origin at the bottom-left; UI Toolkit's is top-left.
        private static void ApplyViewport(VisualElement hud, Rect viewport)
        {
            hud.style.left = Length.Percent(viewport.x * 100f);
            hud.style.top = Length.Percent((1f - viewport.y - viewport.height) * 100f);
            hud.style.width = Length.Percent(viewport.width * 100f);
            hud.style.height = Length.Percent(viewport.height * 100f);
        }

        private void LateUpdate()
        {
            bool menuOpen = PlayerMenuController.IsOpen;
            foreach (KeyValuePair<PlayerController, VisualElement> pair in _hudsByController)
            {
                bool visible = !menuOpen && pair.Key != null && pair.Key.PossessedPawn != null;
                pair.Value.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
