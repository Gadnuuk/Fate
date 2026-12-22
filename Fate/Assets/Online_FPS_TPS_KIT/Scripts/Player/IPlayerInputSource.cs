using UnityEngine;

/// <summary>
/// Everything the FPS/TPS kit reads from the player. The kit never touches <see cref="Input"/>
/// or <see cref="Cursor"/> directly - it asks the nearest source on (or above) its GameObject,
/// which the host game provides (in Fate: <c>Fate.Systems.Game.FpsTpsKitInput</c>, fed by the
/// possessing PlayerController). With no source, or while nobody drives the character, every
/// value reads as neutral.
///
/// "Pressed" members are true only on the frame the button went down.
/// </summary>
public interface IPlayerInputSource
{
    /// <summary>x = strafe right, y = forward. -1..1 per axis.</summary>
    Vector2 Move { get; }

    /// <summary>x = yaw right, y = pitch up. Normalised rate (about -1..1, more if the player scaled sensitivity up).</summary>
    Vector2 Look { get; }

    /// <summary>-1 = lean left, 1 = lean right.</summary>
    float Lean { get; }

    bool SprintHeld { get; }
    bool FireHeld { get; }
    bool FirePressed { get; }
    bool CrouchPressed { get; }
    bool JumpPressed { get; }
    bool AimPressed { get; }
    bool SightCyclePressed { get; }
    bool ViewTogglePressed { get; }
    bool InteractPressed { get; }
    bool WeaponNextPressed { get; }

    /// <summary>The weapon slot (1-based) whose select button went down this frame, or 0 for none.</summary>
    int WeaponSlotPressed { get; }
}

/// <summary>Finds the <see cref="IPlayerInputSource"/> for a kit component, falling back to one that never reports input.</summary>
public static class PlayerInputSource
{
    public static IPlayerInputSource Find(Component component)
    {
        IPlayerInputSource source = component.GetComponentInParent<IPlayerInputSource>(true);
        if (source == null)
            Debug.LogWarning($"{component.GetType().Name} on '{component.name}' found no {nameof(IPlayerInputSource)} in its parents - it will receive no input.", component);

        return source ?? NullPlayerInputSource.Instance;
    }

    private sealed class NullPlayerInputSource : IPlayerInputSource
    {
        public static readonly NullPlayerInputSource Instance = new();

        public Vector2 Move => Vector2.zero;
        public Vector2 Look => Vector2.zero;
        public float Lean => 0f;
        public bool SprintHeld => false;
        public bool FireHeld => false;
        public bool FirePressed => false;
        public bool CrouchPressed => false;
        public bool JumpPressed => false;
        public bool AimPressed => false;
        public bool SightCyclePressed => false;
        public bool ViewTogglePressed => false;
        public bool InteractPressed => false;
        public bool WeaponNextPressed => false;
        public int WeaponSlotPressed => 0;
    }
}
