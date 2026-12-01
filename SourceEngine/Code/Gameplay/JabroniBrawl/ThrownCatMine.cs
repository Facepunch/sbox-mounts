namespace Source1.JabroniBrawl;

public sealed class ThrownCatMine : ThrownGrenade
{
	const float ThinkInterval = 0.25f;
	const int RetryLimit = 3;
	const int MaxActive = 5;
	const string ThrowSound = "JB.Weapon.Catmine.Throw";
	const string MeowSound = "npc_cat.Meow";
	const string PootSound = "JB.Poot";
	const string PootParticle = "jb_fart_catastrophic_tiny";

	Vector3 _lastPosition;
	TimeUntil _nextThink;
	int _attempts;
	AnimationPlayer _animation;

	protected override string ExplosionSound => PootSound;

	protected override void OnStart()
	{
		base.OnStart();
		_lastPosition = WorldPosition;
		_nextThink = ThinkInterval;
		if ( Networking.IsHost ) Present( WorldPosition, ThrowSound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() || !Renderer.Enabled ) return;
		_animation ??= new AnimationPlayer();
		if ( _animation.Ensure( Renderer, [("idle", true)], "idle" ) ) _animation.Tick();
	}

	protected override bool Simulate()
	{
		if ( _nextThink > 0 ) return true;
		_nextThink = ThinkInterval;
		var travelled = WorldPosition.DistanceSquared( _lastPosition );
		_lastPosition = WorldPosition;
		if ( travelled >= 1 ) return true;

		if ( FindStandingPosition() is { } position )
		{
			var active = Scene.GetAllComponents<CatMineActor>().Where( cat => cat.Attacker == Attacker && !cat.Dying )
				.OrderByDescending( cat => cat.FlightAge ).ToArray();
			if ( active.Length >= MaxActive ) active[0].BeginDeath();

			Projectile.Spawn<CatMineActor>( Attacker, MountName, position, Vector3.Zero, Damage, Radius, ModelPath,
				rotation: Rotation.FromYaw( WorldRotation.Yaw() ) );
			GameObject.Destroy();
			return false;
		}

		if ( _attempts++ > RetryLimit )
		{
			Expire();
			return false;
		}

		float HoppingAxis() => Game.Random.Float( 200, 400 ) * (Game.Random.Int( 0, 1 ) == 0 ? -1 : 1);
		ResumeFlight( new Vector3( HoppingAxis(), HoppingAxis(), Game.Random.Float( 200, 400 ) ) );
		SpinRate = new Angles( Game.Random.Float( -200, 200 ), Game.Random.Float( -200, 200 ), Game.Random.Float( -200, 200 ) );
		Present( WorldPosition, MeowSound );
		return true;
	}

	Vector3? FindStandingPosition()
	{
		var hull = new BBox( new Vector3( -8, -8, 0 ), new Vector3( 8, 8, 16 ) );
		var ground = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 8 )
			.WithoutTags( "trigger", "projectile" ).Run();
		var start = ground.Hit && !ground.StartedSolid ? ground.EndPosition + ground.Normal * 0.125f : WorldPosition;
		for ( var rise = 0; rise <= 16; rise += 2 )
		{
			var feet = start + Vector3.Up * rise;
			var fit = Scene.Trace.Ray( feet, feet + Vector3.Up * 0.01f ).Size( hull )
				.WithoutTags( "trigger", "projectile" ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !fit.StartedSolid && !fit.Hit ) return feet;
		}
		return null;
	}

	protected override void AttachTrail( Vector3 tail ) { }

	protected override void Expire()
	{
		Present( WorldPosition, PootSound, puff: true );
		GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		_animation?.Dispose();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Present( Vector3 position, string sound, bool puff = false )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( sound, Mount.GameId ) is { } wave ) Sound.Play( wave, position );
		if ( puff ) MountedEffects.Spawn( PootParticle, new Transform( position ), Mount.GameId );
	}
}
