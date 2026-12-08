namespace Doom.LegacyOfRust;

public sealed class Incinerator : ProjectileWeapon
{
	[Property] public SoundEvent SecondSound { get; set; }
	private TimeSince? fired;

	public override void PrimaryAttack()
	{
		if ( ProjectilePath is null || !HasPrimaryAmmo() ) return;
		Launch( AimRay.Forward );
		fired = 0;
	}

	protected override void OnLaunched()
	{
		var sound = Game.Random.Int( 0, 1 ) == 0 ? FireSound : SecondSound;
		if ( sound is not null ) MapAudio.Play( sound, WorldPosition, Owner );
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 3 ) return;
		int tic = fired is { } time ? (int)(time * 35) : -1;
		DrawFrame( painter, center, tic is 0 or 1 ? tic + 1 : 0 );
	}
}
