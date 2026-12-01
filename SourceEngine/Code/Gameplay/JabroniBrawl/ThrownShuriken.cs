namespace Source1.JabroniBrawl;

public sealed class ThrownShuriken : TumblingProjectile
{

	internal float PitchSpeed { get; set; }
	protected override Angles AngularVelocity => new( PitchSpeed, 0, 0 );
	protected override float Gravity => 600;

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 4 );

	protected override void AttachTrail( Vector3 tail )
		=> ProjectileTrail.Attach( Visual, MountName, new Color32( 255, 255, 255, 24 ), 3, 1, 0.1f );

	protected override void Hit( SceneTraceResult contact )
	{
		if ( !contact.HasTag( "source1_sky" ) )
		{
			var hurt = DamageVictim( contact, ["slash"] );
			PlayImpact( contact, hurt ? "JB.Projectile.Shuriken.Hit" : "JB.Projectile.Shuriken.HitWorld", impactEffect: false );
		}
		Expire();
	}
}
