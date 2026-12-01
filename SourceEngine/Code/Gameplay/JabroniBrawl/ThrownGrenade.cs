namespace Source1.JabroniBrawl;

public abstract class ThrownGrenade : TumblingProjectile
{

	protected abstract string ExplosionSound { get; }
	protected virtual string BounceSound => null;
	protected virtual float TrailWidth => 6;
	protected virtual float TrailLife => 0.25f;
	protected virtual Color TrailTint => new Color32( 140, 140, 140, 64 );
	internal float Fuse { get; set; }
	protected override float Lifetime => Fuse;
	internal Angles SpinRate { get; set; }
	protected override Angles AngularVelocity => SpinRate;
	protected override float Gravity => _resting ? 0 : 800 * 0.4f;
	protected internal override BlastMode Blast => BlastMode.Traced;

	bool _resting;

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 4 );

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}

		if ( !_resting ) OnContact( contact );
	}

	protected virtual void OnContact( SceneTraceResult contact )
	{
		var elasticity = contact.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true
			|| contact.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true ? 0.45f * 0.3f : 0.45f;
		PlayImpact( contact, BounceSound, impactEffect: false );
		Velocity = (Velocity - 2 * Velocity.Dot( contact.Normal ) * contact.Normal) * elasticity;
		if ( Velocity.LengthSquared < 30 * 30 )
		{
			Velocity = Vector3.Zero;
			SpinRate = default;
			_resting = contact.Normal.z > 0.7f;
		}

		if ( !_resting ) WorldPosition += contact.Normal * 0.03125f;
	}

	protected void ResumeFlight( Vector3 velocity )
	{
		_resting = false;
		Velocity = velocity;
	}

	protected override void AttachTrail( Vector3 tail )
		=> ProjectileTrail.Attach( Visual, MountName, TrailTint, TrailWidth, 1, TrailLife );

	protected override void Expire() => Detonate();

	protected void Detonate( SceneTraceResult? impact = null )
	{
		var surface = impact ?? Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).Run();
		var onSurface = surface.Hit && !surface.StartedSolid;
		if ( onSurface )
		{
			WorldPosition = surface.EndPosition + surface.Normal;
			if ( surface.GameObject.IsValid() && surface.GameObject.GetComponentInParent<IDamageable>() is null )
				Scorch( surface.GameObject, WeaponEffects.DecalTransform( surface.GameObject, surface.HitPosition, surface.Normal ), MountName, large: true );
		}

		Explode( particle: "jb_explosion_base", rotation: onSurface ? Rotation.LookAt( surface.Normal ) : Rotation.Identity,
			sound: ExplosionSound );
	}
}
