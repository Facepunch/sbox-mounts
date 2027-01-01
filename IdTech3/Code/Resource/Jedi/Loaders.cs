namespace IdTech3.jedi;

internal sealed class GhoulCharacterResource( string source, string skinPath = null ) : ResourceLoader<JediMount>
{
	protected override object Load() => GhoulCharacter.Build( Host, source, Path, skinPath );
}
