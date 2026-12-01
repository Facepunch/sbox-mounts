namespace Source1.JabroniBrawl;

public abstract class RocketProjectile : Projectile
{
	SoundHandle _flight;

	protected abstract string FlightSound { get; }
	protected abstract string ExplosionSound { get; }
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Application.IsDedicatedServer && Sounds.Sound( FlightSound, MountName ) is { } sound )
			_flight = GameObject.PlaySound( sound );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		WorldPosition += contact.Normal;
		Explode( particle: "jb_explosion_base", rotation: Rotation.LookAt( contact.Normal ), sound: ExplosionSound );
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		base.OnDestroy();
	}
}
