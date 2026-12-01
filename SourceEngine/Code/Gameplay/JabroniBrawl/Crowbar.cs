namespace Source1.JabroniBrawl;

public sealed class Crowbar : DelayedMeleeWeapon
{
	public Crowbar() : base( 40, 0.5f ) { }

	protected override string SwingClip( bool hit, bool alternate ) => hit
		? $"hitcenter{Game.Random.Int( 1, 3 )}"
		: $"misscenter{Game.Random.Int( 1, 2 )}";
}
