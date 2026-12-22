using UnityEngine;

public class ViewingResistance : MonoBehaviour
{
    public WeaponController weaponController;
    public EventsCenter eventsCenter;
    public Transform pivot;
    public float resistanceForce;
    public float resistanceSmoothing;

    private IPlayerInputSource input;

    private void Awake()
    {
        input = PlayerInputSource.Find(this);
    }

    private void OnEnable()
    {
        eventsCenter.OnWeaponChange += WeaponChangeCheck;
    }
    private void OnDisable()
    {
        eventsCenter.OnWeaponChange -= WeaponChangeCheck;
    }

    void WeaponChangeCheck(bool changing)
    {
        if (!changing)
        {
            resistanceForce = weaponController.GETCurrentWeapon.resistanceForce;
            resistanceSmoothing = weaponController.GETCurrentWeapon.resistanceSmoothing;
        }
    }

    private void Update()
    {
        // Mouse look can read well past 1 on a flick - keep the sway bounded.
        var look = Vector2.ClampMagnitude(input.Look, 1f);

        pivot.localRotation = Quaternion.Lerp(
            pivot.localRotation,
            Quaternion.Euler(-look.y * resistanceForce, look.x * resistanceForce, 0),
            resistanceSmoothing * Time.deltaTime);
    }
}
