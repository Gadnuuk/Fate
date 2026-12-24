using Fate.Systems.Weapons;
using UnityEditor;
using UnityEngine;

namespace Fate.EditorTools
{
    /// <summary>
    /// Weapon Preview → VFX preview: plays the tuned weapon's effects on the shown gun (the preview
    /// gun outside Play mode, the pawn's own in it), so placement and scale can be judged on the
    /// character. Placement is the gun's Muzzle / Casing port sockets (Model tuning).
    /// </summary>
    public partial class CharacterCreatorWindow
    {
        [SerializeField] private bool showVfxPreview;
        [SerializeField] private bool vfxPreviewOn;
        [SerializeField] private int vfxShown = VfxPreview.Bits(WeaponVfxSlot.MuzzleFlash, WeaponVfxSlot.Casing, WeaponVfxSlot.Tracer);

        private readonly VfxPreview _vfx = new();
        private WeaponArchetype _vfxArchetype;
        private WeaponCarrier _vfxCarrier;

        private void DrawVfxPreview(WeaponArchetype archetype, WeaponCarrier carrier, WeaponSwitcher switcher)
        {
            _vfxArchetype = archetype;
            _vfxCarrier = carrier;

            showVfxPreview = EditorGUILayout.Foldout(showVfxPreview, new GUIContent("VFX preview", "Plays this weapon's effects on the gun in the Scene view, to tune their placement and scale."), true, EditorStyles.foldoutHeader);
            if (!showVfxPreview)
                return;

            WeaponModel shown = ShownModel(archetype, carrier, switcher, out _, out _);
            string note = shown == null || !shown.gameObject.activeInHierarchy
                ? Application.isPlaying ? "This weapon isn't spawned on the pawn." : "Turn the weapon preview on to see the effects on the gun."
                : !showWeapon ? "The Weapon Preview tab is hidden in the Scene view (Shown)." : null;
            if (VfxPreview.DrawControls(ref vfxPreviewOn, ref vfxShown, WeaponVfxProfile.Slots, archetype.Vfx, WeaponCreatorWindow.GunSpawnsAt, note, _vfx))
                SceneView.RepaintAll();

            if (note != null)
                return;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Placement", "The sockets the effects spawn at - they change the gun's prefab (Model tuning)."), GUILayout.Width(EditorGUIUtility.labelWidth - 4f));
                if (GUILayout.Button(new GUIContent("Muzzle", "Drag the Muzzle socket (flash, tracer)."), EditorStyles.miniButtonLeft))
                    ShowGunSocket("muzzle");
                if (GUILayout.Button(new GUIContent("Casing port", "Drag the Casing port socket (casing; thrown along its blue +Z)."), EditorStyles.miniButtonRight))
                    ShowGunSocket("casingPort");
            }
        }

        /// <summary>Opens Model tuning on the gun socket <paramref name="key"/> with its handle on.</summary>
        private void ShowGunSocket(string key)
        {
            showModelTuning = true;
            _handleId = NoHandle;
            _modelHandles.Selected = key;
            SceneView.RepaintAll();
        }

        /// <summary>Keeps the effects playing on the shown gun while the preview is on (from the Scene GUI).</summary>
        private void VfxScene()
        {
            WeaponModel shown = null;
            if (vfxPreviewOn && showWeapon && _vfxArchetype != null && _vfxCarrier != null)
            {
                _vfxCarrier.TryGetComponent(out WeaponSwitcher switcher);
                shown = ShownModel(_vfxArchetype, _vfxCarrier, switcher, out _, out _);
                if (shown != null && !shown.gameObject.activeInHierarchy)
                    shown = null;
            }

            WeaponCreatorWindow.SyncGunVfx(_vfx, shown != null, vfxShown, _vfxArchetype, shown);
        }
    }
}
