namespace Doom;

public sealed class PlasmaRifle : ProjectileWeapon
{
	private TimeSince? shot;
	private int flash;
	private bool firing;

	public override void PrimaryAttack()
	{
		if ( ProjectilePath is null || !HasPrimaryAmmo() ) return;
		Launch( AimRay.Forward );
		shot = 0;
		flash = Game.Random.Int( 2, 3 );
		firing = true;
	}

	protected override bool WantsPrimaryAttack()
	{
		bool held = base.WantsPrimaryAttack();
		if ( firing && !held && shot is { } elapsed && elapsed >= PrimaryDelay )
		{
			SetNextPrimaryFire( System.Math.Max( 0, 23f / 35 - elapsed ) );
			firing = false;
		}
		return held;
	}

	protected override void OnHolstered()
	{
		shot = null;
		firing = false;
		base.OnHolstered();
	}

	protected override void DrawFirstPerson( Painter painter, Vector2 center )
	{
		int tic = shot is { } elapsed ? (int)(elapsed * 35) : -1;
		UpdateReadyBob( tic, 23 );
		DrawFrame( painter, center, tic is >= 3 and < 23 ? 1 : 0 );
		if ( tic is >= 0 and < 4 ) DrawFrame( painter, center, flash );
	}
}
