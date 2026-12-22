using UnityEngine;

/// <summary>
/// Routes player input from the character's <see cref="IPlayerInputSource"/> to the kit's weapon,
/// camera and lean components. Never reads Unity's <see cref="Input"/> or touches the cursor -
/// the host game owns both.
/// </summary>
public class Input_Handler : MonoBehaviour
{
    [SerializeField] private WeaponController weaponController;
    [SerializeField] private WeaponPickup weaponPickUp;
    [SerializeField] private BodySlope_Handler bodySlope_Handler;
    [SerializeField] private CameraSwitcher cameraSwitcher;
    [SerializeField] private BodyTiltInSprint bodyTiltInSprint;
    [SerializeField] private WeaponSight_hangler weaponSightHandler;

    [Header("Camera")]
    [SerializeField] private CameraController cameraController;
    [SerializeField] float maxViewAngle = 80;

    [Tooltip("Degrees per second of camera turn at full look-axis deflection (mouse or right stick).")]
    [SerializeField] private float sensitivity = 150;

    private IPlayerInputSource input;

    private void Awake()
    {
        input = PlayerInputSource.Find(this);
    }

    private void Start()
    {
        weaponController.activeID = 1;
        weaponController.animator.Play("GunPickUp", 1);
    }

    void Update()
    {
        TryShoot();

        bodySlope_Handler.setInput(-input.Lean);

        int slot = input.WeaponSlotPressed;
        if (slot > 0 && slot <= weaponController.slots.Length)
            weaponController.ToChange(slot);
        else if (input.WeaponNextPressed && weaponController.slots.Length > 0)
            weaponController.ToChange(weaponController.activeID % weaponController.slots.Length + 1);

        if (input.InteractPressed && weaponPickUp != null)
            weaponPickUp.PickupCheck();

        if (input.AimPressed)
            weaponSightHandler.AimViewChange();

        if (input.SightCyclePressed)
            weaponSightHandler.AimSightChange();

        if (input.ViewTogglePressed)
            cameraSwitcher.ViewChange();

        Vector2 look = input.Look;
        cameraController.SetCameraRotation(-look.y * sensitivity, look.x * sensitivity);
    }

    void TryShoot()
    {
        Weapon weapon = weaponController.GETCurrentWeapon;
        if (weapon == null)
            return;

        if (weapon.singleShoot ? input.FirePressed : input.FireHeld)
            weaponController.StartShoot();
    }
}
