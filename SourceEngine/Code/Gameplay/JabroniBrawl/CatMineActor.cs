namespace Source1.JabroniBrawl;

[Hide]
public sealed class CatMineActor : Projectile, Component.IDamageable
{
	internal const string CatModel = "models/npc/cat.mdl";
	const float EnemyDistance = 200;
	const float MinWanderDistance = 128;
	const float MaxWanderDistance = 2048;
	const float SwellTime = 0.6f;
	const float SwellScale = 6;
	const string MeowSound = "npc_cat.Meow";

	[Sync( SyncFlags.FromHost )] public bool Dying { get; private set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Detonation { get; set; }
	NavMeshAgent _agent;
	BoxCollider _body;
	TimeUntil _nextEnemyCheck;
	TimeUntil _nextWander;
	bool _wandering;
	TimeUntil _nextMeow;
	AnimationPlayer _animation;
	Vector3 _lastPosition;

	public float Health { get; set; } = 1;
	public float MaxHealth => 1;
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected override void OnStart()
	{
		base.OnStart();
		_lastPosition = WorldPosition;
		if ( !Networking.IsHost ) return;

		GameObject.Tags.Remove( "projectile" );
		GameObject.Tags.Add( "npc" );
		_body = GameObject.AddComponent<BoxCollider>();
		_body.Center = Vector3.Up * 8;
		_body.Scale = new Vector3( 16, 16, 16 );
		_body.Static = true;
		GameObject.Network.Refresh( _body );

		_agent = GameObject.AddComponent<NavMeshAgent>();
		_agent.Radius = 8;
		_agent.Height = 16;
		_agent.MaxSpeed = 160;
		_agent.UpdateRotation = true;
		_nextMeow = Game.Random.Int( 1, 4 );
		_nextWander = WanderPause();
	}

	protected override bool Simulate()
	{
		if ( Dying )
		{
			if ( Detonation <= 0 )
				Detonate();
			return false;
		}

		if ( _nextMeow <= 0 )
		{
			_nextMeow = 30;
			Meow( WorldPosition, Game.Random.Int( 80, 150 ) / 100f );
		}

		if ( _nextEnemyCheck <= 0 )
		{
			_nextEnemyCheck = 0.25f;
			if ( FindEnemy() is { } enemy )
			{
				var direction = (enemy.WorldPosition - WorldPosition).WithZ( 0 );
				if ( direction.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( direction );
				BeginDeath();
				return false;
			}
		}

		Wander();
		return false;
	}

	GameObject FindEnemy()
	{
		var eye = WorldPosition + Vector3.Up * 8;
		foreach ( var player in Scene.GetAllComponents<PlayerController>()
			.Where( player => player.WorldPosition.DistanceSquared( WorldPosition ) <= EnemyDistance * EnemyDistance )
			.OrderBy( player => player.WorldPosition.DistanceSquared( WorldPosition ) ) )
		{
			if ( Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) continue;

			var sight = Scene.Trace.Ray( eye, Npcs.CapturePoint( player.GameObject ) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
			if ( !sight.StartedSolid && (!sight.Hit || sight.GameObject?.GetComponentInParent<PlayerController>() == player) ) return player.GameObject;
		}
		return null;
	}

	void Wander()
	{
		if ( !_agent.IsValid() || _agent.TargetPosition.HasValue ) return;
		if ( _wandering )
		{
			_wandering = false;
			_nextWander = WanderPause();
		}
		if ( _nextWander > 0 ) return;

		_nextWander = WanderPause();
		if ( Scene.NavMesh.GetRandomPoint( WorldPosition, MaxWanderDistance ) is not { } goal
			|| WorldPosition.DistanceSquared( goal ) < MinWanderDistance * MinWanderDistance ) return;
		_agent.MoveTo( goal );
		_wandering = true;
	}

	static float WanderPause() => 0.5f + Game.Random.Float( 0, 0.25f );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() || !Renderer.Enabled ) return;

		var moving = WorldPosition.DistanceSquared( _lastPosition ) > 0.001f;
		_lastPosition = WorldPosition;
		var clip = Dying ? "die" : moving ? "walk" : "idle";
		_animation ??= new AnimationPlayer();
		if ( _animation.Ensure( Renderer, [("idle", true), ("walk", true), ("die", false)], clip ) )
		{
			if ( _animation.Current != clip ) _animation.Play( clip );
			_animation.Tick();
		}
		if ( Dying ) Visual.LocalScale = Vector3.One * float.Lerp( 1, SwellScale, (1 - (float)Detonation / SwellTime).Clamp( 0, 1 ) );
	}

	void Detonate()
	{
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
		var onFloor = floor.Hit && !floor.StartedSolid && floor.GameObject.IsValid();
		if ( onFloor )
		{
			WorldPosition = floor.EndPosition + floor.Normal * 4;
			var decal = WeaponEffects.DecalTransform( floor.GameObject, floor.HitPosition, floor.Normal );
			Scorch( floor.GameObject, decal, MountName, large: true );
		}
		ExplosionEffect.Shake( WorldPosition, 15, Radius, duration: 2, shakeInAir: !onFloor );
		Explode( particle: "jb_explosion_base" );
	}

	internal void BeginDeath()
	{
		if ( !Networking.IsHost || Dying ) return;
		Dying = true;
		Health = 0;
		Detonation = SwellTime;
		_agent?.Stop();
		if ( _body.IsValid() ) _body.Enabled = false;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( damage.Damage > 0 ) BeginDeath();
	}

	protected override void OnDestroy()
	{
		_animation?.Dispose();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Meow( Vector3 position, float pitch )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( MeowSound, Mount.GameId ) is { } sound
			&& Sound.Play( sound, position ) is { IsValid: true } handle ) handle.Pitch = pitch;
	}
}
