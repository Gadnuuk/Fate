using UnityEngine;

namespace Fate.Systems.Character
{
    /// <summary>
    /// Everything a Fate character component reads from whoever drives it. Character components
    /// never read Unity's <see cref="Input"/> directly - they ask the nearest source on (or above)
    /// their GameObject via <see cref="CharacterInputSource.Find"/>. With no source, or while nobody
    /// drives the character (an unpossessed or remote copy), every value reads as neutral.
    ///
    /// "Pressed" members are true only on the frame the button went down.
    /// </summary>
    public interface ICharacterInput
    {
        /// <summary>x = strafe right, y = forward. -1..1 per axis, magnitude clamped to 1.</summary>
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
        bool AimHeld { get; }
        bool AimPressed { get; }
        bool SightCyclePressed { get; }
        bool ViewTogglePressed { get; }
        bool InteractPressed { get; }
        bool WeaponNextPressed { get; }
        bool ReloadPressed { get; }
        bool GrenadeHeld { get; }
        bool GrenadePressed { get; }
        bool GrenadeCyclePressed { get; }

        /// <summary>The weapon slot (1-based) whose select button went down this frame, or 0 for none.</summary>
        int WeaponSlotPressed { get; }

        /// <summary>Step through carried weapons this frame (scroll wheel): 1 = next, -1 = previous, 0 = none.</summary>
        int WeaponCycle { get; }
    }

    /// <summary>Finds the <see cref="ICharacterInput"/> for a character component, falling back to one that never reports input.</summary>
    public static class CharacterInputSource
    {
        public static ICharacterInput Find(Component component)
        {
            ICharacterInput source = component.GetComponentInParent<ICharacterInput>(true);
            if (source == null)
                Debug.LogWarning($"{component.GetType().Name} on '{component.name}' found no {nameof(ICharacterInput)} in its parents - it will receive no input.", component);

            return source ?? NullCharacterInput.Instance;
        }

        private sealed class NullCharacterInput : ICharacterInput
        {
            public static readonly NullCharacterInput Instance = new();

            public Vector2 Move => Vector2.zero;
            public Vector2 Look => Vector2.zero;
            public float Lean => 0f;
            public bool SprintHeld => false;
            public bool FireHeld => false;
            public bool FirePressed => false;
            public bool CrouchPressed => false;
            public bool JumpPressed => false;
            public bool AimHeld => false;
            public bool AimPressed => false;
            public bool SightCyclePressed => false;
            public bool ViewTogglePressed => false;
            public bool InteractPressed => false;
            public bool WeaponNextPressed => false;
            public bool ReloadPressed => false;
            public bool GrenadeHeld => false;
            public bool GrenadePressed => false;
            public bool GrenadeCyclePressed => false;
            public int WeaponSlotPressed => 0;
            public int WeaponCycle => 0;
        }
    }
}
