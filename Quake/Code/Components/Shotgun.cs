namespace Quake;

public sealed class Shotgun : PelletWeapon
{
	[Property] public bool DoubleBarreled { get; set; }

	[Property] public SoundEvent SingleShot { get; set; }
	[Property] public SoundEvent DoubleShot { get; set; }

	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		bool both = DoubleBarreled && (!IsHeld || Ammo1 >= 2);
		if ( IsHeld && !TakePrimaryAmmo( both ? 2 : 1 ) ) return;

		ReportDischarge( both );
		FirePellets( both ? 14 : 6, both ? new Vector2( 0.14f, 0.08f ) : new Vector2( 0.04f, 0.04f ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	private void ReportDischarge( bool both ) => PlayDischarge( both ? DoubleShot : SingleShot, both ? 4 : 2 );
}
