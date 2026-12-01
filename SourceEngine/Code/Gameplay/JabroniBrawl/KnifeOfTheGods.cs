namespace Source1.JabroniBrawl;

public sealed class KnifeOfTheGods : DelayedMeleeWeapon
{
	public KnifeOfTheGods() : base( 5000, 0.005f )
	{
		PrimaryAutomatic = true;
	}

	protected override float ContactDelay => 0;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( HasOwner && !IsProxy ) Sounds.PlayWeaponSound( this, "deploy" );
	}

	public override bool CanPrimaryAttack() => !HasPendingContact && base.CanPrimaryAttack();

	protected override string SwingClip( bool hit, bool alternate ) => Game.Random.Int( 1, 2 ) == 1 ? "attack1" : "attack2";

	public override void DrawCrosshair( Painter painter, Vector2 center ) { }
}
