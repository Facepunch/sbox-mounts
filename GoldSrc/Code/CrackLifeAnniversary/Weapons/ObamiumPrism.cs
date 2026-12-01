using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Hide]
public sealed class ObamiumPrism : NpcProjectile
{
	const float ArcRange = 250;
	const float PulseInterval = 0.05f;
	static readonly BBox Hull = new( new Vector3( -4, -4, -7 ), new Vector3( 4, 4, 7 ) );
	TimeUntil _nextPulse;
	bool _settled;

	internal override string HitTag => "energybeam";
	internal override float Lifetime => 5;
	internal override void PrepareLaunch() => _nextPulse = 0.01f;

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		Scene.Trace.Box( Hull, start, end ).WithoutTags( "trigger", "playerclip" );

	internal override void Guide()
	{
		if ( !_settled )
		{
			Velocity += Scene.PhysicsWorld.Gravity * Time.Delta;
			WorldRotation *= Rotation.FromYaw( -400 * Time.Delta );
		}

		// Leave a spark at the final position, then let the shared projectile lifetime remove it.
		if ( Age >= Lifetime - PulseInterval )
		{
			ShowSparks( WorldPosition );
			GameObject.Destroy();
			return;
		}
		if ( _nextPulse > 0 ) return;
		_nextPulse = (float)_nextPulse + PulseInterval;
		Pulse();
	}

	void Pulse()
	{
		var origin = WorldPosition;
		var victims = Scene.FindInPhysics( new Sphere( origin, ArcRange ) )
			.Select( obj => obj.GetComponentInParent<IDamageable>() as Component )
			.Where( victim => victim.IsValid() )
			.Distinct().ToArray();

		foreach ( var victim in victims )
		{
			if ( !victim.IsValid() || ((IDamageable)victim).Health <= 0 || victim.GameObject.GetComponentInParent<PlayerController>().IsValid() )
				continue;

			var point = Npc.TargetBodyPosition( victim.GameObject );
			var hit = Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
			if ( hit.Hit && hit.GameObject?.GetComponentInParent<IDamageable>() != (IDamageable)victim ) continue;

			DamageVictim( (IDamageable)victim, point, hit.Hitbox );
			ShowArc( origin, point );
		}
	}

	internal override void HandleContact( SceneTraceResult hit )
	{
		var normalSpeed = Velocity.Dot( hit.Normal );
		WorldPosition = hit.EndPosition + hit.Normal * 0.1f;
		if ( normalSpeed < 0 ) Velocity -= hit.Normal * (normalSpeed * 2);
		if ( hit.Normal.z <= 0.7f || Velocity.z >= Scene.PhysicsWorld.Gravity.Length * Time.Delta ) return;

		_settled = true;
		Velocity = Vector3.Zero;
		ShowSparks( WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowArc( Vector3 start, Vector3 end )
	{
		if ( Application.IsDedicatedServer ) return;
		EnergyBeam.Show( start, end, new Color32( 0, 255, 255, 255 ), "laserbeam", "Obamium arc", 30, PulseInterval, ModelMount );
		StudioSparks.Emit( end, 4 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowSparks( Vector3 point )
	{
		if ( !Application.IsDedicatedServer ) StudioSparks.Emit( point, 4 );
	}
}
