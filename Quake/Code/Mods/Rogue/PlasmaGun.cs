namespace Quake.Mods.Rogue;

public sealed class PlasmaGun : Weapon
{
	[Property] public Model Arc { get; set; }
	[Property] public string ArcSound { get; set; }
	[Property] public Model Bolt { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public string Flight { get; set; }
	[Property] public string Impact { get; set; }
	private TimeUntil nextShot;

	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Fire( AimRay.Forward );

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void Fire( Vector3 direction )
	{
		if ( !IsActive || !Attacker.IsValid() || nextShot > 0 || !(direction.LengthSquared is > 0.99f and < 1.01f) ) return;
		var player = Holder as PlayerController;
		var origin = player.IsValid() ? player.WorldPosition + Vector3.Up * 24 : AimRay.Position - Vector3.Up * 16;
		if ( player.IsValid() && LiquidMap.IsWaistDeep( player ) )
		{
			int cells = Ammo1;
			if ( cells <= 0 || !TakePrimaryAmmo( cells ) ) return;
			nextShot = PrimaryDelay;
			Blast.Damage( this, Attacker, origin, cells * 35 );
			return;
		}

		if ( Bolt is not { IsError: false } || !TakePrimaryAmmo( 1 ) ) return;
		nextShot = PrimaryDelay;
		EnergyShot.Launch( Attacker, origin + direction * 24 + Vector3.Up * 16, direction, true, Bolt, Colors, Impact, Flight, Arc, ArcSound );
		ReportShot();
	}
}
