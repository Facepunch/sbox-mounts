namespace ModernWarfareTwo;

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

/// <summary>The helicopters of killstreaks. The host flies them. One shoots by itself, one has two gunners and flares, and in one it's the player who shoots.</summary>
[Title( "Modern Warfare 2 Helicopter" ), Category( "Modern Warfare 2" ), Icon( "flight" )]
public sealed class Helicopter : SupportCraft, IRemoteView
{
	// Numbers from the game's own script. Speeds are in inches per second there
	const float MilesPerHour = 17.6f, UsualSpeed = 40, LeaveSpeed = 100, Lift = 30, DestWait = 2, Near = 200, TurnRate = 70;
	const float UsualHealth = 1500, SmokesAt = 0.45f, SmokesMoreAt = 0.8f, StayTime = 60, GunnerTime = 40;
	const float TurretReach = 3500, LookGap = 0.3f, SpinUp = 0.75f, AimDelay = 0.5f, TurretGap = 0.07f, TurretRest = 1.5f, TurretSpread = 1.4f, SideSpread = 2, SendGap = 0.05f, SideView = 120, UpView = 10, DownView = 80, NewcomerTime = 5;
	const float RocketGap = 5, RocketBack = 10, RocketCone = 0.3f, RocketCare = 256;
	const int TurretClip = 40, MostRockets = 3;
	const float CrashSpin = 180, CrashTime = 9;

	/// <summary>Whether it counts as a wreck already.</summary>
	enum Phase { In, Wait, Loop, Out, Crash }

	[Sync( SyncFlags.FromHost )] public bool IsAxis { get; set; }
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
	TimeUntil _home;
	float _yaw;
	int _shots = TurretClip, _rockets = MostRockets, _flares;
	GameObject _target;
	readonly Dictionary<GameObject, TimeSince> _hitBy = [];

	SkinnedModelRenderer _body;
	SoundHandle _loop, _dying;
	int _shownHarm;
	float _rotor;

	bool IsPave => Kind == Streak.PaveLow;
	bool IsGunner => Kind == Streak.Gunner;
	/// <summary>What the game calls its sounds.</summary>
	string Side => IsPave ? "pavelow" : IsAxis ? "hind" : "cobra";
	string ModelName => IsPave ? IsAxis ? "vehicle_pavelow_opfor" : "vehicle_pavelow" : IsGunner ? IsAxis ? "vehicle_mi-28_mp" : "vehicle_apache_mp" : IsAxis ? "vehicle_mi24p_hind_mp" : "vehicle_cobra_helicopter_fly_low";
	protected override float Health => IsPave ? UsualHealth * 2 : UsualHealth;
	protected override float BulletShare => 0.3f;
	internal override bool IsUp => base.IsUp && Harm < 3;
	internal override float SizeOnMap => 24;
	internal override string MapPicture( bool own ) => $"hud_minimap_{(IsPave ? "pavelow" : "cobra")}_{(own ? "green" : "red")}";
	protected override (string, int) Prize => (IsPave ? "SPLASHES_DESTROYED_PAVELOW" : IsGunner ? "SPLASHES_DESTROYED_MINIGUNNER" : "SPLASHES_DESTROYED_HELICOPTER", IsPave ? 400 : IsGunner ? 300 : 200);
	string GunName => IsPave ? "pavelow_minigun_mp" : IsGunner ? "cobra_player_minigun_mp" : "cobra_20mm_mp";
	private protected override (string, string) Report => (IsPave ? "weap_pavelow_minigun_fire_npc" : IsGunner ? "weap_chopgunner_20mm_fire_npc" : "weap_cobra_20mm_fire_npc", "muzzleflashes/heavy");

	internal static bool Call( Scene scene, HeliPaths paths, string kind, Guid owner, bool axis, int life )
	{
		if ( paths is not { Ins.Length: > 0 } ) return false;
		var way = Game.Random.FromArray( paths.Ins );
		float yaw = way.Length > 1 ? (way[1].At - way[0].At).EulerAngles.yaw : way[0].Yaw;
		Make<Helicopter>( scene, "Helicopter", kind, owner, life, new Transform( way[0].At + Vector3.Up * Lift, Rotation.FromYaw( yaw ) ), kind == Streak.PaveLow ? "pavelow_minigun_mp" : kind == Streak.Gunner ? "cobra_player_minigun_mp" : "cobra_20mm_mp", heli =>
		{
			(heli.IsAxis, heli._paths, heli._yaw, heli._home, heli._flares) = (axis, paths, yaw, (kind == Streak.Gunner ? GunnerTime : StayTime) + 8, kind == Streak.PaveLow ? 1 : 0);
			foreach ( var node in way.Skip( 1 ) ) heli._way.Enqueue( node );
			heli.Ends = GunnerTime + 8;
		} );
		return true;
	}

	/// <summary>Go home, because whoever called it isn't there anymore or the match is over.</summary>
	internal override void Leave()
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
		// Time is up, or nobody sits at the screen anymore
		if ( _home || IsGunner && Match.Current?.BodyOf( Owner, true ) is null ) Leave();
		if ( IsGunner ) Goes = _phase is Phase.Out or Phase.Crash;
		else Fight();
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
		else Circle();
	}

	void Circle()
	{
		if ( _paths.Loops.Length == 0 )
		{
			_next = DestWait;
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
		Blow( IsPave ? "explosions/helicopter_explosion_pavelow" : IsGunner ? "explosions/helicopter_explosion_apache" : IsAxis ? "explosions/helicopter_explosion_hind_chernobyl" : "explosions/helicopter_explosion_cobra_low", $"{Side}_helicopter_crash", WorldPosition );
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
		if ( !IsPave && _nextRocket && _rockets > 0 && Vector3.Dot( (chest - WorldPosition).Normal, WorldRotation.Forward ) >= RocketCone && !match.HasFriendsAt( Owner, chest, RocketCare ) )
		{
			if ( _rockets == MostRockets ) _rocketBack = RocketBack;
			(_rockets, _nextRocket) = (_rockets - 1, RocketGap);
			var tube = Bone( _rockets % 2 == 0 ? "tag_store_r_2" : "tag_store_l_2", new Vector3( 40, _rockets % 2 == 0 ? -60 : 60, -60 ) );
			SupportRound.Launch( Scene, "cobra_ffar_mp", tube.Position, (chest - tube.Position).Normal, match.BodyOf( Owner ), GameObject, Kind, Life );
		}
		if ( !_nextShot || !_turretReady ) return;
		_nextShot = TurretGap;
		if ( --_shots <= 0 ) (_shots, _turretReady) = (TurretClip, TurretRest);
		if ( IsPave )
		{
			// From whichever door is on that side
			bool left = Vector3.Dot( chest - WorldPosition, WorldRotation.Left ) > 0;
			Shoot( GunName, Bone( left ? "tag_gunner_left" : "tag_gunner_right", new Vector3( 168, left ? 80 : -80, -26 ) ).Position + WorldRotation.Left * (left ? 30 : -30), chest, SideSpread );
		}
		else Shoot( GunName, Bone( "tag_flash", new Vector3( 150, 0, -90 ) ).Position, chest, TurretSpread );
	}

	// Getting shot at

	protected override void Hurt( GameObject by )
	{
		if ( by.IsValid() ) _hitBy[by.Root] = 0;
		int harm = Taken >= Health * SmokesMoreAt ? 2 : Taken >= Health * SmokesAt ? 1 : 0;
		if ( harm == Harm ) return;
		Harm = harm;
		// It gets out of the way
		if ( _phase is not (Phase.In or Phase.Wait) ) return;
		_way.Clear();
		_node = null;
		Circle();
	}

	protected override void Fall()
	{
		Harm = 3;
		_phase = Phase.Crash;
		_sinceCrash = 0;
		_way.Clear();
		_node = null;
		if ( _paths.Downs.Length > 0 ) foreach ( var node in _paths.Downs.MinBy( x => x[0].At.Distance( WorldPosition ) ) ) _way.Enqueue( node );
		else _way.Enqueue( new( WorldPosition + Moves.WithZ( 0 ) * 2 + Vector3.Down * 3000, 0, 60, 30, 0 ) );
	}

	internal override bool CanBeLocked => _phase is not Phase.Crash;
	internal override bool TakesFlare()
	{
		if ( _flares <= 0 ) return false;
		_flares--;
		ShowFlares();
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFlares()
	{
		if ( Application.IsDedicatedServer ) return;
		EffectSystem.Play( Scene, "misc/flares_cobra", Bone( "tag_flare", new Vector3( -100, 0, -80 ) ).Position, Vector3.Down );
		Sounds?.PlayAt( "ac130_flare_burst", WorldPosition );
	}

	// What everyone sees and hears

	protected override void OnStart()
	{
		_ = show();
		async Task show() => _body = await Appear( ModelName );
	}

	protected override void OnUpdate()
	{
		if ( Sounds is not { } sounds ) return;
		_loop ??= sounds.StartAt( sounds.FirstOf( IsPave ? "pavelow_engine_high" : $"mp_{Side}_helicopter", $"{Side}_engine_high" ), WorldPosition );
		if ( _body.IsValid() ) _body.RenderType = IsManned && Owner == Match.MyId ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		if ( _loop.IsValid() ) _loop.Position = WorldPosition;
		if ( _dying.IsValid() ) _dying.Position = WorldPosition;
		if ( Harm != _shownHarm ) ShowHarm( sounds );
	}

	/// <summary>The blades have no animation of their own.</summary>
	protected override void OnPreRender()
	{
		_rotor = (_rotor + Time.Delta * 1080) % 360;
		Turn( _body, ("main_rotor_jnt", Rotation.FromYaw( _rotor )), ("tail_rotor_jnt", Rotation.FromPitch( _rotor * 1.7f )) );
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
		EffectSystem.Play( Scene, "explosions/aerial_explosion_heli", Bone( "tail_rotor_jnt", new Vector3( -300, 0, 20 ) ).Position );
		EffectSystem.Play( Scene, "explosions/aerial_explosion_heli_large", Bone( "tag_engine_left", new Vector3( -20, 30, 0 ) ).Position );
		EffectSystem.PlayOn( Scene, "fire/fire_smoke_trail_l", () => this.IsValid() ? Bone( "tail_rotor_jnt", new Vector3( -300, 0, 20 ) ) : null );
	}

	protected override void OnDestroy()
	{
		_loop?.Stop( 0.4f );
		_dying?.Stop( 0.2f );
	}

	// For whoever sits at the screen of the one with a gunner

	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	[Sync( SyncFlags.FromHost )] bool Goes { get; set; }
	Angles _aim = new( 35, 0, 0 );
	TimeUntil _nextRound;

	public bool IsManned => IsGunner && !Goes && Harm < 3;
	Transform IRemoteView.Eye => new( Bone( "tag_barrel", new Vector3( 100, 0, -130 ) ).Position + Vector3.Down * 24, new Angles( _aim.pitch, WorldRotation.Yaw() + _aim.yaw, 0 ).ToRotation() );
	float IRemoteView.Fov => 65;
	string[] IRemoteView.Overlays => ["viper_overlay_mp", "ac130_overlay_grain"];
	string IRemoteView.Status => "";
	float? IRemoteView.Left => MathF.Max( 0, Ends );

	void IRemoteView.Steer( in RemoteKeys keys )
	{
		_aim = new( Math.Clamp( _aim.pitch + keys.Look.pitch, -UpView, DownView ), Math.Clamp( _aim.yaw + keys.Look.yaw, -SideView, SideView ), 0 );
		if ( !keys.Fires || !_nextRound ) return;
		_nextRound = MathF.Max( SendGap, Mount?.WeaponOf( GunName )?.FireTime ?? 0.08f );
		var eye = ((IRemoteView)this).Eye;
		Fire( eye.Position, eye.Rotation.Forward );
		Scene.Camera?.AddPunch( new Angles( Game.Random.Float( -0.1f, 0.1f ), Game.Random.Float( -0.1f, 0.1f ), 0 ), 10, 0.7f );
	}

	[Rpc.Host]
	void Fire( Vector3 from, Vector3 way )
	{
		if ( (Rpc.Caller?.Id ?? Match.MyId) == Owner && !Goes && from.Distance( WorldPosition ) < 1500 ) Shoot( GunName, from + way.Normal * 40, from + way.Normal * 6000, 0.4f );
	}
}
