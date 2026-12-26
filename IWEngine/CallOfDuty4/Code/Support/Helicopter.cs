namespace ModernWarfare;

/// <summary>A place that helicopters fly through, as the maps have them.</summary>
/// <param name="Speed">In miles per hour, or 0 when it doesn't say, and how fast it gets there.</param>
/// <param name="Wait">How long to stay there.</param>
sealed record HeliNode( Vector3 At, float Yaw, float Speed, float Haste, float Wait );

/// <summary>The ways of a map: in, round and round, out, and down.</summary>
sealed record HeliPaths( HeliNode[][] Ins, HeliNode[][] Loops, HeliNode[] Outs, HeliNode[][] Downs )
{
	public static HeliPaths Read( IEnumerable<Dictionary<string, string>> things )
	{
		var all = things.Where( x => x.ContainsKey( "targetname" ) && x.ContainsKey( "origin" ) ).ToArray();
		var named = all.GroupBy( x => x["targetname"] ).ToDictionary( x => x.Key, x => x.First() );
		HeliNode node( Dictionary<string, string> x ) => new( Vector3.Parse( x["origin"] ), x.GetValueOrDefault( "angles" ) is { } turn ? Vector3.Parse( turn ).y : 0, x.GetValueOrDefault( "script_airspeed" ).ToFloat(), x.GetValueOrDefault( "script_accel" ).ToFloat(), x.GetValueOrDefault( "script_delay" ).ToFloat() );
		HeliNode[] chain( Dictionary<string, string> start )
		{
			var seen = new List<Dictionary<string, string>>();
			for ( var at = start; at is not null && !seen.Contains( at ); at = named.GetValueOrDefault( at.GetValueOrDefault( "target" ) ?? "" ) ) seen.Add( at );
			return seen.Select( node ).ToArray();
		}
		HeliNode[][] chains( string name ) => all.Where( x => x["targetname"] == name ).Select( chain ).ToArray();
		return new( chains( "heli_start" ), chains( "heli_loop_start" ), all.Where( x => x["targetname"] == "heli_leave" ).Select( node ).ToArray(), chains( "heli_crash_start" ) );
	}
}

/// <summary>The helicopter of a killstreak. The host flies it and shoots with it, everyone else sees it.</summary>
[Title( "Call of Duty 4 Helicopter" ), Category( "Call of Duty 4" ), Icon( "flight" )]
public sealed class Helicopter : Component, Component.IDamageable
{
	// Numbers from the game's own script. Speeds are in inches per second there
	const float MilesPerHour = 17.6f, UsualSpeed = 40, LeaveSpeed = 100, Lift = 30, DestWait = 2, Near = 200, TurnRate = 70;
	const float Health = 1100, Armor = 500, ArmorBullets = 0.3f, HeavySmoke = 880;
	const float TurretReach = 3500, LookGap = 0.3f, SpinUp = 0.75f, AimDelay = 0.5f, TurretGap = 0.07f, TurretRest = 1.5f, TurretDamage = 10, TurretBlast = 10, TurretRadius = 64, TurretSpread = 1.4f, NewcomerTime = 5;
	const float RocketGap = 5, RocketBack = 10, RocketCone = 0.3f, RocketCare = 256;
	const int TurretClip = 40, MostRockets = 3;
	const string TurretFlash = "muzzleflashes/heavy";
	const float CrashSpin = 180, CrashTime = 9;

	enum Phase { In, Wait, Loop, Out, Crash }

	[Sync( SyncFlags.FromHost )] public bool IsAxis { get; set; }
	/// <summary>Who called it.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	/// <summary>0 is fine, 1 smokes, 2 smokes a lot and 3 falls.</summary>
	[Sync( SyncFlags.FromHost )] int Harm { get; set; }
	/// <summary>How fast it leans, for everyone.</summary>
	[Sync( SyncFlags.FromHost )] Vector3 Moves { get; set; }

	HeliPaths _paths;
	Phase _phase;
	readonly Queue<HeliNode> _way = [];
	HeliNode _node;
	TimeUntil _next, _nextLook, _turretReady, _nextShot, _nextRocket, _rocketBack;
	TimeSince _sinceCrash;
	float _taken, _yaw;
	int _shots = TurretClip, _rockets = MostRockets, _life;
	GameObject _target;
	readonly Dictionary<GameObject, TimeSince> _hitBy = [];

	SkinnedModelRenderer _body;
	SoundHandle _loop, _dying;
	int _shownHarm;
	float _rotor;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	string Side => IsAxis ? "hind" : "cobra";
	internal bool IsFlying => Harm < 3;

	internal static bool Call( Scene scene, HeliPaths paths, Guid owner, bool axis, int life )
	{
		if ( paths is not { Ins.Length: > 0 } ) return false;
		var thing = scene.CreateObject( false );
		thing.Name = "Helicopter";
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		var heli = thing.AddComponent<Helicopter>();
		(heli.IsAxis, heli.Owner, heli._paths, heli._life) = (axis, owner, paths, life);
		var way = Game.Random.FromArray( paths.Ins );
		foreach ( var node in way.Skip( 1 ) ) heli._way.Enqueue( node );
		heli._yaw = way.Length > 1 ? (way[1].At - way[0].At).EulerAngles.yaw : way[0].Yaw;
		thing.WorldTransform = new Transform( way[0].At + Vector3.Up * Lift, Rotation.FromYaw( heli._yaw ) );
		SupportFire.On( thing, "death_helicopter", life );
		thing.Enabled = true;
		thing.NetworkSpawn();
		return true;
	}

	/// <summary>Go home, because whoever called it isn't there anymore or the match is over.</summary>
	internal void Leave()
	{
		if ( _phase is Phase.Out or Phase.Crash ) return;
		_phase = Phase.Out;
		_way.Clear();
		_node = _paths.Outs.Length > 0 ? Game.Random.FromArray( _paths.Outs ) with { Speed = LeaveSpeed, Haste = 45, Wait = 0 } : new HeliNode( WorldPosition + Rotation.FromYaw( _yaw ).Forward * 12000 + Vector3.Up * 2000, 0, LeaveSpeed, 45, 0 );
	}

	// Flying

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _paths is null ) return;
		if ( _phase == Phase.Crash )
		{
			Crash();
			return;
		}
		if ( _phase == Phase.Wait )
		{
			Steer( WorldPosition, 0, 20 );
			if ( _next ) Circle();
		}
		else Travel();
		Fight();
	}

	void Travel()
	{
		if ( _node is null && !_way.TryDequeue( out _node ) )
		{
			Arrived();
			return;
		}
		if ( !_next )
		{
			Steer( WorldPosition, 0, 20 );
			return;
		}
		var goal = _node.At + Vector3.Up * Lift;
		bool stops = _way.Count == 0 && _phase != Phase.Out || _node.Wait > 0;
		float far = goal.Distance( WorldPosition ), speed = (_node.Speed > 0 ? _node.Speed : UsualSpeed) * MilesPerHour, haste = (_node.Haste > 0 ? _node.Haste : 20) * MilesPerHour;
		// Slow down in time for a stop
		if ( stops ) speed = MathF.Min( speed, MathF.Max( 60, MathF.Sqrt( 2 * haste * far ) ) );
		Steer( goal, speed, haste );
		if ( far > (stops ? 40 : Near) ) return;
		_next = _node.Wait;
		_node = null;
		if ( _phase == Phase.Out ) GameObject.Destroy();
	}

	/// <summary>There is no more to this path.</summary>
	void Arrived()
	{
		if ( _phase == Phase.In )
		{
			_phase = Phase.Wait;
			_next = DestWait;
		}
		else Leave();
	}

	void Circle()
	{
		if ( _paths.Loops.Length == 0 )
		{
			Leave();
			return;
		}
		_phase = Phase.Loop;
		foreach ( var node in Game.Random.FromArray( _paths.Loops ) ) _way.Enqueue( node );
	}

	void Steer( Vector3 goal, float speed, float haste )
	{
		var wish = speed > 0 ? (goal - WorldPosition).Normal * speed : Vector3.Zero;
		Moves = Moves.LerpTo( wish, MathF.Min( 1, MathF.Max( haste, 200 ) * Time.Delta / MathF.Max( 1, (wish - Moves).Length ) ) );
		WorldPosition += Moves * Time.Delta;
		float aim = _target.IsValid() && _phase is Phase.Loop or Phase.Wait ? (_target.WorldPosition - WorldPosition).EulerAngles.yaw : Moves.WithZ( 0 ).Length > 60 ? Moves.EulerAngles.yaw : _yaw;
		_yaw += Math.Clamp( MathX.DeltaDegrees( _yaw, aim ), -TurnRate * Time.Delta, TurnRate * Time.Delta );
		var lean = Rotation.FromYaw( _yaw ).Inverse * Moves;
		WorldRotation = Rotation.Slerp( WorldRotation, new Angles( Math.Clamp( lean.x * 0.012f, -14, 14 ), _yaw, Math.Clamp( -lean.y * 0.012f, -14, 14 ) ).ToRotation(), Time.Delta * 2 );
	}

	void Crash()
	{
		if ( _node is null && !_way.TryDequeue( out _node ) || _sinceCrash > CrashTime )
		{
			Explode();
			return;
		}
		var goal = _node.At;
		Moves = Moves.LerpTo( (goal - WorldPosition).Normal * MathF.Max( _node.Speed, 45 ) * MilesPerHour, Time.Delta * 1.5f ) + Vector3.Down * 40 * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + Moves * Time.Delta ).Radius( 60 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run();
		WorldPosition = hit.EndPosition;
		_yaw += CrashSpin * Time.Delta;
		WorldRotation = Rotation.Slerp( WorldRotation, new Angles( 12, _yaw, 18 ).ToRotation(), Time.Delta * 6 );
		if ( hit.Hit && _sinceCrash > 1 ) Explode();
		else if ( goal.Distance( WorldPosition ) < Near ) _node = null;
	}

	void Explode()
	{
		Blow( WorldPosition );
		GameObject.Destroy();
	}

	// Shooting

	Transform Bone( string name, Vector3 otherwise ) => _body.IsValid() && _body.TryGetBoneTransform( name, out var place ) ? place.WithScale( 1 ) : new Transform( WorldTransform.PointToWorld( otherwise ), WorldRotation );

	bool Sees( GameObject other, Vector3 at )
	{
		var eye = WorldPosition + Vector3.Down * 160 + WorldRotation.Forward.WithZ( 0 ).Normal * 144;
		return !Scene.Trace.Ray( eye, at ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run().Hit && !SmokeCloud.Hides( Scene, eye, at );
	}

	void Fight()
	{
		if ( Match.Current is not { } match || Match.IsFrozen || _phase == Phase.Out ) return;
		if ( _nextLook )
		{
			_nextLook = LookGap;
			var before = _target;
			// Those who are close, good or shoot at it
			_target = match.PreyOf( Owner, WorldPosition, TurretReach, NewcomerTime ).Where( x => Sees( x.Thing, x.At ) ).OrderByDescending( x => TurretReach - x.At.Distance( WorldPosition ) + x.Score * 4 + (_hitBy.TryGetValue( x.Thing, out var since ) && since < 10 ? TurretReach / 4 : 0) ).FirstOrDefault().Thing;
			if ( _target.IsValid() && _target != before ) _nextShot = MathF.Max( _nextShot, AimDelay + (before.IsValid() ? 0 : SpinUp) );
		}
		if ( _rocketBack && _rockets < MostRockets ) (_rockets, _rocketBack) = (_rockets + 1, RocketBack);
		if ( !_target.IsValid() ) return;
		var chest = _target.WorldPosition + Vector3.Up * 36;
		if ( _nextRocket && _rockets > 0 && Vector3.Dot( (chest - WorldPosition).Normal, WorldRotation.Forward ) >= RocketCone && !match.HasFriendsAt( Owner, chest, RocketCare ) )
		{
			if ( _rockets == MostRockets ) _rocketBack = RocketBack;
			(_rockets, _nextRocket) = (_rockets - 1, RocketGap);
			var tube = Bone( _rockets % 2 == 0 ? "tag_store_r_2" : "tag_store_l_2", new Vector3( 40, _rockets % 2 == 0 ? -60 : 60, -60 ) );
			HeliRocket.Launch( Scene, tube.Position, (chest - tube.Position).Normal, match.BodyOf( Owner ), GameObject, _life );
			ShowRocket();
		}
		if ( !_nextShot || !_turretReady ) return;
		_nextShot = TurretGap;
		if ( --_shots <= 0 ) (_shots, _turretReady) = (TurretClip, TurretRest);
		var from = Bone( "tag_flash", new Vector3( 150, 0, -90 ) ).Position;
		var way = ((chest - from).Normal + Vector3.Random * MathF.Tan( TurretSpread.DegreeToRadian() )).Normal;
		var hit = Scene.Trace.Ray( from, from + way * TurretReach * 2 ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Run();
		ShowShot( from, hit.EndPosition, hit.Normal, hit.Surface, hit.Hit );
		if ( !hit.Hit ) return;
		var attacker = match.BodyOf( Owner );
		if ( hit.GameObject.GetComponentInParent<IDamageable>() is { } victim )
		{
			var damage = new DamageInfo { Damage = TurretDamage, Attacker = attacker, Weapon = GameObject, Origin = from, Position = hit.HitPosition, Impulse = way * 3000 };
			damage.Tags.Add( "bullet" );
			victim.OnDamage( damage );
		}
		Blasts.Hurt( TurretRadius, TurretBlast, TurretBlast / 2, hit.HitPosition + hit.Normal * 2, GameObject, attacker, GameObject, float.MaxValue );
	}

	// Getting shot at

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || _phase == Phase.Crash || Match.Current is not { } match || match.AreEnemies( Owner, damage.Attacker ) != true ) return;
		float amount = damage.Damage * (damage.Tags.Contains( "explosion" ) || _taken >= Armor ? 1 : ArmorBullets);
		_taken += amount;
		if ( damage.Attacker.IsValid() ) _hitBy[damage.Attacker.Root] = 0;
		match.MarkHeli( damage.Attacker, _taken >= Health );
		int harm = _taken >= Health ? 3 : _taken >= HeavySmoke ? 2 : _taken >= Armor ? 1 : 0;
		if ( harm == Harm ) return;
		Harm = harm;
		if ( harm < 3 )
		{
			// It gets out of the way
			if ( _phase is Phase.In or Phase.Wait )
			{
				_way.Clear();
				_node = null;
				Circle();
			}
			return;
		}
		match.DownedHeli( damage.Attacker );
		_phase = Phase.Crash;
		_sinceCrash = 0;
		_way.Clear();
		_node = null;
		if ( _paths.Downs.Length > 0 ) foreach ( var node in _paths.Downs.MinBy( x => x[0].At.Distance( WorldPosition ) ) ) _way.Enqueue( node );
		else _way.Enqueue( new( WorldPosition + Moves.WithZ( 0 ) * 2 + Vector3.Down * 3000, 0, 60, 30, 0 ) );
	}

	// What everyone sees and hears

	protected override void OnStart()
	{
		if ( Mount is { } mount ) _ = Show( mount );
	}

	async Task Show( GameMount mount )
	{
		if ( mount.FindModel( IsAxis ? "vehicle_mi24p_hind_desert" : "vehicle_cobra_helicopter_fly" ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		_body = AddComponent<SkinnedModelRenderer>();
		_body.Model = model;
		_body.CreateBoneObjects = false;
		var solid = AddComponent<ModelCollider>();
		solid.Model = model;
		solid.Static = false;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Mount?.Sounds is not { } sounds ) return;
		_loop ??= sounds.StartAt( $"mp_{Side}_helicopter", WorldPosition );
		if ( _loop.IsValid() ) _loop.Position = WorldPosition;
		if ( _dying.IsValid() ) _dying.Position = WorldPosition;
		if ( Harm != _shownHarm ) ShowHarm( sounds );
	}

	/// <summary>The blades have no animation of their own.</summary>
	protected override void OnPreRender()
	{
		if ( !_body.IsValid() || _body.SceneModel is not { } shown ) return;
		_rotor = (_rotor + Time.Delta * 1080) % 360;
		foreach ( var (name, turn) in new[] { ("main_rotor_jnt", Rotation.FromYaw( _rotor )), ("tail_rotor_jnt", Rotation.FromPitch( _rotor * 1.7f )) } )
			if ( _body.Model.Bones.GetBone( name ) is { } bone ) shown.SetBoneOverride( bone.Index, bone.LocalTransform.WithRotation( bone.LocalTransform.Rotation * turn ) );
	}

	void ShowHarm( SoundLibrary sounds )
	{
		int before = _shownHarm;
		_shownHarm = Harm;
		if ( before == 0 ) sounds.PlayAt( $"{Side}_helicopter_hit", WorldPosition );
		if ( Harm is 1 or 2 )
		{
			sounds.PlayAt( $"{Side}_helicopter_damaged", WorldPosition );
			int stage = Harm;
			EffectSystem.PlayOn( Scene, stage == 1 ? "smoke/smoke_trail_white_heli" : "smoke/smoke_trail_black_heli", () => this.IsValid() && _shownHarm == stage ? Bone( "tag_engine_left", new Vector3( -20, 30, 0 ) ) : null );
			return;
		}
		sounds.PlayAt( $"{Side}_helicopter_secondary_exp", WorldPosition );
		_dying = sounds.StartAt( $"{Side}_helicopter_dying_loop", WorldPosition );
		sounds.PlayAt( $"{Side}_helicopter_dying_layer", WorldPosition );
		EffectSystem.Play( Scene, "explosions/aerial_explosion", Bone( "tail_rotor_jnt", new Vector3( -300, 0, 20 ) ).Position );
		EffectSystem.Play( Scene, "explosions/aerial_explosion_large", Bone( "tag_engine_left", new Vector3( -20, 30, 0 ) ).Position );
		EffectSystem.PlayOn( Scene, "fire/fire_smoke_trail_L", () => this.IsValid() ? Bone( "tail_rotor_jnt", new Vector3( -300, 0, 20 ) ) : null );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Blow( Vector3 at )
	{
		if ( Application.IsDedicatedServer || Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( $"{Side}_helicopter_crash", at );
		EffectSystem.Play( Scene, "explosions/helicopter_explosion_cobra", at, Vector3.Up );
		StrikePlane.Shake( Scene, at, 3000 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowRocket() => Mount?.Sounds?.PlayAt( $"weap_{Side}_missile_fire", WorldPosition );

	TimeSince _sinceGun = 1;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( Vector3 from, Vector3 to, Vector3 normal, Surface surface, bool lands )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		if ( _sinceGun > 0.06f )
		{
			_sinceGun = 0;
			mount.Sounds.PlayAt( mount.Sounds.FirstOf( "weap_m197_cannon_fire", "weap_m249saw_fire_npc" ), from );
		}
		EffectSystem.Play( Scene, TurretFlash, new Transform( from, Rotation.LookAt( to - from ) ) );
		if ( mount.GetGun( "saw_mp" )?.Tracer is { } look ) EffectSystem.Shoot( Scene, look, from, to );
		if ( lands ) GunHit.Strike( Scene, mount, Ground.Piercing, surface, to, normal, true );
	}

	protected override void OnDestroy()
	{
		_loop?.Stop( 0.4f );
		_dying?.Stop( 0.2f );
	}
}
