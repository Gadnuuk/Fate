namespace Fate.Systems.Character
{
    /// <summary>
    /// Something that places the items a character carries (in hand or on the body) each frame.
    /// <see cref="CharacterRigRunner"/> calls it before and after the held-item pose stack, so the
    /// character layer never needs to know what a weapon is.
    /// </summary>
    public interface ICharacterHeldItems
    {
        void PlaceHeldItems();
    }
}
