namespace ModernWarfareTwo;

/// <summary>A missile from a drone far away that whoever called it steers all the way down. It flies on the computer of that player, and does its damage on the host.</summary>
[Title( "Modern Warfare 2 Predator Missile" ), Category( "Modern Warfare 2" ), Icon( "rocket_launch" )]
public sealed class RemoteMissile : Component, IRemoteView
{
	// Where it comes from is up to the game's script, how it steers to its settings
	const string GunName = "remotemissile_projectile_mp";
	const float Up = 14000, Back = 7000, Ahead = 1500, SlowSpeed = 3000, FastSpeed = 6000, SteerRate = 35, LifeTime = 12, SteepLimit = 89, FlatLimit = 10;

	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	[Sync] bool IsFast { get; set; }
	GameObject _attacker;
	/// <summary>Where one goes that nobody steers.</summary>
	Vector3? _goal;
	Angles _way;
	TimeSince _age = 0;
	bool _done;
	SoundHandle _loop;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	string IRemoteView.Kind => Streak.Predator;

	internal static bool Fire( Scene scene, Guid owner, bool alone, int life, Vector3 at, float yaw, SkyMarks sky )
	{
		if ( Match.Current is not { } match ) return false;
		var prey = match.PreyOf( owner, Vector3.Zero, float.MaxValue, 0 ).Select( x => x.At ).ToArray();
		var way = Rotation.FromYaw( yaw ).Forward;
		var (from, to) = (at - way * Back + Vector3.Up * Up, at + way * Ahead);
		// From where most enemies are in the open, when the map says where that could be
		if ( sky?.Missiles is { Length: > 0 } marks )
		{
			var best = marks.MaxBy( x => prey.Count( y => !scene.Trace.Ray( start( x ), y ).WithTag( MapFiller.LevelTag ).Run().Hit ) + Game.Random.Float( 0.5f ) );
			(from, to) = (start( best ), best.To);
		}
		if ( alone && prey.Length > 0 ) to = prey.MaxBy( x => prey.Count( y => y.Distance( x ) < 400 ) + Game.Random.Float( 0.5f ) );
		var thing = scene.CreateObject( false );
		thing.Name = "Predator Missile";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.LookAt( to - from ) );
		var missile = thing.AddComponent<RemoteMissile>();
		(missile.Owner, missile._attacker, missile._goal) = (owner, match.BodyOf( owner ), alone ? to : null);
		SupportFire.On( thing, GunName, Streak.Predator, life );
		thing.Enabled = true;
		if ( !alone && Connection.Find( owner ) is { } pilot ) thing.NetworkSpawn( pilot );
		else thing.NetworkSpawn();
		return true;

		static Vector3 start( (Vector3 From, Vector3 To) mark ) => mark.To + (mark.From - mark.To).Normal * Up;
	}

	protected override void OnStart()
	{
		_way = WorldRotation.Angles();
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		_ = SupportCraft.ShowModel( GameObject, "projectile_javelin_missile" );
		EffectSystem.PlayOn( Scene, mount.WeaponOf( GunName )?.TrailEffect, () => this.IsValid() && !IsMine ? WorldTransform.WithScale( 1 ) : null );
		mount.Sounds.PlayAt( IsMine ? "remote_missile_fire" : "remote_missile_fire_npc", WorldPosition );
		_loop = mount.Sounds.StartAt( "move_remotemissile_proj_loop1", WorldPosition );
	}

	bool IsMine => Owner == Match.MyId;
	/// <summary>Everyone else only sees where it is.</summary>
	bool Flies => Match.Current?.IsPerson( Owner ) == true ? IsMine : Networking.IsHost;

	protected override void OnUpdate()
	{
		if ( _loop.IsValid() ) _loop.Position = WorldPosition;
		if ( !Flies || _done ) return;
		var step = _way.ToRotation().Forward * (IsFast ? FastSpeed : SlowSpeed) * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + step ).Radius( 4 ).IgnoreGameObjectHierarchy( GameObject ).WithCollisionRules( "bullet" ).WithoutTags( "trigger", "playerclip", "projectile" ).UseHitboxes().Run();
		WorldTransform = new Transform( hit.EndPosition, _way.ToRotation() );
		if ( !hit.Hit && _age < LifeTime ) return;
		_done = true;
		Land( WorldPosition, hit.Hit ? hit.Normal : Vector3.Up );
	}

	[Rpc.Host]
	void Land( Vector3 at, Vector3 normal )
	{
		if ( (Rpc.Caller?.Id ?? Match.MyId) != Owner && Match.Current?.IsPerson( Owner ) == true || !GameObject.IsValid() || Mount?.WeaponOf( GunName ) is not { } gun ) return;
		Burst( at, normal );
		Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, at + normal * 16, GameObject, _attacker ?? Match.Current?.BodyOf( Owner ), GameObject, float.MaxValue );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 at, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || mount.WeaponOf( GunName ) is not { } gun ) return;
		mount.Sounds.PlayAt( gun.ExplosionSound, at );
		EffectSystem.Play( Scene, gun.ExplosionEffect, at, normal );
		StrikePlane.Shake( Scene, at, 2500 );
	}

	protected override void OnDestroy() => _loop?.Stop( 0.1f );

	public bool IsManned => !_done && _goal is null;
	Transform IRemoteView.Eye => new( WorldPosition + WorldRotation.Forward * 24, WorldRotation );
	float IRemoteView.Fov => 65;
	string[] IRemoteView.Overlays => ["ac130_overlay_grain", "remote_missile"];
	string IRemoteView.Status => IsFast ? "" : "Attack: boost";
	float? IRemoteView.Left => null;

	void IRemoteView.Steer( in RemoteKeys keys )
	{
		float most = SteerRate * Time.Delta;
		_way = new( Math.Clamp( _way.pitch + Math.Clamp( keys.Look.pitch, -most, most ), FlatLimit, SteepLimit ), _way.yaw + Math.Clamp( keys.Look.yaw, -most, most ), 0 );
		if ( !keys.Pressed || IsFast ) return;
		IsFast = true;
		Mount?.Sounds?.PlayFlat( "remote_missile_ignition" );
	}
}
