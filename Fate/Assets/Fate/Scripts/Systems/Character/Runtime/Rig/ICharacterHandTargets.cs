namespace Fate.Systems.Character
{
    /// <summary>
    /// Moves hand IK targets once the held weapon is in its final place for the frame, right
    /// before <see cref="CharacterHandIK"/> solves (e.g. the reload animation's left hand).
    /// Driven by <see cref="CharacterRigRunner"/>.
    /// </summary>
    public interface ICharacterHandTargets
    {
        void UpdateHandTargets(float deltaTime);
    }
}
