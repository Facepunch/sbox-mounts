namespace Doom;

public sealed class Bfg9000 : ChargedLauncher
{
	protected override int AmmoCost => 40;
	protected override int ReleaseTic => 30;
	public override bool HasPrimaryAmmo() => !IsHeld || Ammo1 >= AmmoCost;
	public override bool ShouldAvoid => !HasPrimaryAmmo();

	public override void PrimaryAttack()
	{
		base.PrimaryAttack();
		if ( AttackTic == 0 ) ChargeSound();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	private void ChargeSound()
	{
		PlayWeaponSound( FireSound );
	}

	protected override bool WantsPrimaryAttack()
	{
		bool held = base.WantsPrimaryAttack();
		if ( !held && AttackTic is >= 40 and < 60 )
			SetNextPrimaryFire( (60 - AttackTic) / 35f );
		return held;
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 4 ) return;
		int tic = AttackTic;
		DrawFrame( painter, center, tic is >= 20 and < 60 ? 1 : 0 );
		if ( tic is >= 20 and < 37 ) DrawFrame( painter, center, tic < 31 ? 2 : 3 );
	}
}
