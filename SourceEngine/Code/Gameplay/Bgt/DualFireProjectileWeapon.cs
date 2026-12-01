namespace Source1.Bgt;

public abstract class DualFireProjectileWeapon : ProjectileWeapon
{
	protected bool FiringSecondary { get; private set; }

	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && CanPrimaryAttack();

	public override void SecondaryAttack()
	{
		FiringSecondary = true;
		try { PrimaryAttack(); }
		finally { FiringSecondary = false; }
	}

	internal override string SelectAttackClip( WeaponClips clips ) => FiringSecondary ? clips.SecondaryFire : clips.Fire;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );
}
