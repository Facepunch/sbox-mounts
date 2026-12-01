namespace Source1.JabroniBrawl;

public sealed class AntiAirShell : RocketProjectile
{
	const float ImpactDamage = 35;
	const float ExplosionForce = 400;
	const string ImpactParticle = "jb_explosion_antiair_impact";

	protected override string FlightSound => "JB.Projectile.AAShell.Flight";
	protected override string ExplosionSound => "JB.Projectile.AAShell.Explode";

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 4 );
	protected override float BlastImpulse( GameObject target, float damage ) => ExplosionForce * (damage / Damage);

	protected override void AttachTrail( Vector3 tail )
	{
		if ( MountedEffects.BeamTexture( "sprites/trail_white_sprite", MountName ) is not { } texture ) return;

		Color tint = new Color32( 255, 225, 200, 96 );
		var trail = Visual.AddComponent<TrailRenderer>();
		trail.Texturing = texture;
		trail.Face = SceneLineObject.FaceMode.Camera;
		trail.Opaque = false;
		trail.Color = Gradient.FromColors( tint, tint.WithAlpha( 0 ) );
		trail.Width = new Curve( new Curve.Frame( 0, 8 ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, 1 ) );
		trail.LifeTime = 0.1f;
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		var impact = contact.EndPosition;
		contact = ConfirmContactFace( contact );
		if ( contact.GameObject?.GetComponentInParent<IDamageable>() is not null )
		{
			contact.Direction = Velocity.Normal;
			BaseCombatWeapon.ShootBullet( contact, ImpactDamage, 0, Attacker,
				Weapon.IsValid() ? Weapon.GameObject : GameObject, [DamageTags.Explosion], hitboxTags: false );
		}

		var floor = Scene.Trace.Ray( impact + Vector3.Up * 8, impact + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
		var onFloor = floor.Hit && !floor.StartedSolid && floor.GameObject.IsValid();
		if ( onFloor )
		{
			WorldPosition = floor.EndPosition + floor.Normal * 4;
			var decal = WeaponEffects.DecalTransform( floor.GameObject, floor.HitPosition, floor.Normal );
			Scorch( floor.GameObject, decal, MountName, large: true );
		}
		else
		{
			WorldPosition = impact;
		}

		ExplosionEffect.Shake( WorldPosition, 15, Radius, duration: 2, shakeInAir: !onFloor );
		Explode( particle: ImpactParticle, sound: ExplosionSound );
	}
}
