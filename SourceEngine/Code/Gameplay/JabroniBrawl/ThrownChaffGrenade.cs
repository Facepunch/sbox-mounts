namespace Source1.JabroniBrawl;

public sealed class ThrownChaffGrenade : ThrownGrenade
{
	const string DetonationSound = "JB.Projectile.Grenade_Chaff.Explode";

	protected override string BounceSound => "JB.Projectile.Grenade_Chaff.Bounce";
	protected override string ExplosionSound => DetonationSound;
	internal bool ContactDetonation { get; set; }

	protected override void OnContact( SceneTraceResult contact )
	{
		if ( !ContactDetonation )
		{
			base.OnContact( contact );
			return;
		}

		Disperse( contact );
	}

	protected override void Expire()
	{
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).Run();
		Disperse( ground );
	}

	void Disperse( SceneTraceResult surface )
	{
		var onSurface = surface.Hit && !surface.StartedSolid;
		if ( onSurface ) WorldPosition = surface.EndPosition + surface.Normal * 0.6f;
		var origin = WorldPosition;
		var radiusSquared = Radius * Radius;
		// The stock chaff visibility check is off, so cover does not block jamming.
		foreach ( var mine in Scene.GetAllComponents<PlacedTripmine>().ToArray() )
		{
			if ( mine.WorldPosition.DistanceSquared( origin ) <= radiusSquared ) mine.GameObject.Destroy();
		}

		foreach ( var radar in Scene.GetAllComponents<RadarSensor>() )
		{
			if ( radar.WorldPosition.DistanceSquared( origin ) <= radiusSquared ) radar.Jam();
		}

		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GameObject.GetBounds().ClosestPoint( origin ).DistanceSquared( origin ) <= radiusSquared )
				RadioJam.Apply( player.GameObject );
		}

		var rotation = onSurface ? Rotation.LookAt( surface.Normal ) * Rotation.FromPitch( 90 ) : Rotation.Identity;
		PresentBurst( origin, rotation, MountName );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PresentBurst( Vector3 position, Rotation rotation, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( DetonationSound, mount ) is { } sound ) Sound.Play( sound, position );
		MountedEffects.Spawn( "jb_chaff_confetti", new Transform( position, rotation ), mount );
	}
}
