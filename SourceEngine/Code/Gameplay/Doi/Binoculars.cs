namespace Source1.Doi;

/// <summary>Binoculars. Either trigger raises them to the eyes and lowers them again.</summary>
[Title( "DOI Binoculars" )]
public sealed class Binoculars : ProjectileWeapon
{
	public override bool CanPrimaryAttack() => HasOwner && NextPrimaryFire <= 0;

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( 0.3f );
		SecondaryAttack();
	}
}
