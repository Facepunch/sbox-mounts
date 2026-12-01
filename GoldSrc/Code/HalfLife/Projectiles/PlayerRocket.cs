namespace GoldSrc.HalfLife;

[Hide]
public class PlayerRocket : RocketProjectile
{
	internal const string ModelAsset = "mount://hl1/valve/models/rpgrocket.mdl.vmdl";
	internal const float BaseDamage = 100;
	internal override float LaunchSpeed => 250;
	internal float? NormalDamage { get; set; }
	internal override float IgnitionDelay => 0.4f;
	internal override float SmokeLifetime => 4;
	internal override float BurnTime => 1;
	internal override float Lifetime => float.PositiveInfinity;
	internal GuidedRocketLauncher Launcher { get; set; }
	float _nextSteer;

	internal static PlayerRocket Launch( GameObject source, Vector3 position, Vector3 direction, float damage )
		=> Fire<PlayerRocket>( source, ModelAsset, damage, null, position, direction, null );

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Age = 0;
		_nextSteer = IgnitionDelay + 0.1f;
		base.OnStart();
	}

	internal override void PrepareLaunch()
	{
		var forward = WorldRotation.Forward;
		var angles = WorldRotation.Angles();
		angles.pitch -= 30;
		Velocity = angles.ToRotation().Forward * LaunchSpeed;
		if ( Shooter.IsValid() && Shooter.GetComponent<PlayerController>() is { } player )
			Velocity += forward * player.Velocity.Dot( forward );
	}

	internal override void Guide()
	{
		if ( Age < IgnitionDelay )
		{
			Velocity += Scene.PhysicsWorld.Gravity * (0.5f * Time.Delta);
			return;
		}
		if ( Age < _nextSteer ) return;
		_nextSteer += 0.1f;
		var desired = FindSpotDirection();
		WorldRotation = Rotation.LookAt( desired );
		var underwater = WaterBody.Find( Scene, WorldPosition ).IsValid();
		if ( Age < IgnitionDelay + BurnTime )
		{
			Velocity = Velocity * 0.2f + desired * (Velocity.Length * 0.8f + 400);
			var limit = underwater ? 300 : 2000;
			if ( Velocity.Length > limit ) Velocity = Velocity.Normal * limit;
			if ( underwater ) ShowBubbles( WorldPosition - Velocity * 0.1f, WorldPosition );
		}
		else
		{
			Velocity = Velocity * 0.2f + desired * (Velocity.Length * 0.798f);
			if ( !underwater && Velocity.Length < 1500 )
			{
				Detonate( WorldPosition, Vector3.Up, false );
				GameObject.Destroy();
				return;
			}
		}
		if ( Launcher.IsValid() && (Age > IgnitionDelay + 6 || WorldPosition.DistanceSquared( Launcher.WorldPosition ) > 8192 * 8192) )
			DetachLauncher();
	}

	protected virtual Vector3 FindSpotDirection()
	{
		var forward = WorldRotation.Forward;
		var direction = forward;
		var best = 4096f;
		foreach ( var spot in Scene.GetAllComponents<LaserSpot>() )
		{
			var delta = spot.WorldPosition - WorldPosition;
			var dot = forward.Dot( delta.Normal );
			var score = delta.Length * (1 - dot);
			if ( dot <= 0 || score >= best ) continue;
			var trace = Scene.Trace.Ray( WorldPosition, spot.WorldPosition ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( trace.Fraction < 0.9f ) continue;
			best = score;
			direction = delta.Normal;
		}
		return direction;
	}

	void DetachLauncher()
	{
		if ( Launcher.IsValid() ) Launcher.ActiveRockets--;
		Launcher = null;
	}

	protected override void OnDestroy()
	{
		DetachLauncher();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBubbles( Vector3 start, Vector3 end ) => Blast.BubbleTrail( Game.ActiveScene, start, end, 4, "Rocket bubbles" );

	internal override void OnImpact( IDamageable victim, Vector3 position, Vector3 normal )
		=> Detonate( position, normal, true );

	protected virtual void Detonate( Vector3 position, Vector3 normal, bool hit )
		=> Blast.Detonate( GameObject, Shooter.IsValid() ? Shooter : GameObject, position, normal, Damage, hit, BlastMount, normalDamage: NormalDamage );

	internal virtual GameMount BlastMount => null;
}
