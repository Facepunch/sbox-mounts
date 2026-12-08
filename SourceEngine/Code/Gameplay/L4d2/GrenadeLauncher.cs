namespace Source1.L4d2;

public sealed class GrenadeLauncher : ProjectileWeapon
{
	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => GetComponent<L4d.SurvivorShove>().Swing();

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		ReloadSounds.Listen( body, this );
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		StartingAmmo = MaxReserveAmmo;
		base.OnAdded( inventory );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		var aim = Rotation.LookAt( forward );
		var origin = CheckThrowPosition( eye, eye + forward * 16 + aim.Right * 4 );
		var velocity = forward * 1200 + aim.Up * (100 + Game.Random.Float( -10, 10 )) + aim.Right * Game.Random.Float( -10, 10 );
		return (origin, velocity);
	}

	// The retail explosive uses the grenade launcher damage and radius cvars independently of the weapon script.
	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius ) =>
		Projectile.Spawn<LauncherGrenade>( attacker, MountContent.OfWeapon( this ), origin, velocity, 400, 180,
			"models/w_models/weapons/w_he_grenade.mdl", "weapon_grenadelauncher_trail", this );
}

public sealed class LauncherGrenade : Projectile
{
	protected override float Gravity => 320;
	protected internal override BlastMode Blast => BlastMode.Traced;
	internal override bool IgnitesPropsOnBlast => false;

	protected override void Hit( SceneTraceResult tr ) =>
		Explode( particle: "weapon_grenadelauncher", rotation: Rotation.LookAt( tr.Normal ), sound: "GrenadeLauncher.Explode" );
}
