namespace Source1.BlackMesa;

/// <summary>weapon_glock: attack2 fires the same rounds faster and wilder than attack1.</summary>
public sealed class Glock : BulletWeapon
{
	[Property] public float AlternateCycle { get; set; } = 0.18f;
	[Property] public Vector2 AlternateSpread { get; set; } = new( 6, 6 );
	[Property] public float AlternateBulletDamage { get; set; } = 9;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override bool CanSecondaryAttack() => CanPrimaryAttack();

	public override void SecondaryAttack()
	{
		var primary = Ballistics;
		Ballistics = primary with { SpreadBase = AlternateSpread, SpreadGrowth = Vector2.Zero, Damage = AlternateBulletDamage };
		try
		{
			PrimaryAttack();
		}
		finally
		{
			Ballistics = primary;
		}
		SetNextFire( AlternateCycle );
	}
}
