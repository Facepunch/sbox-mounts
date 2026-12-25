namespace BlackOps2;

/// <summary>Something that a player built and put down. The host runs it and everyone shows it.</summary>
[Title( "Black Ops II Contraption" ), Category( "Black Ops II" ), Icon( "precision_manufacturing" )]
public sealed class Contraption : Component, IShop
{
	/// <summary>How far a Turbine reaches, and how it stutters once it's worn out.</summary>
	internal const float PowerReach = 335;
	const float HalfLife = 600, LowLife = 200;
	const float TurretReach = 1100, TurretAngle = 70, TurretStep = 0.1f, TurretDamage = 75;
	const float TrapReach = 45, TrapHeight = 70, TrapWarmUp = 2, TrapStep = 0.15f, TrapSting = 25;
	const float PadSide = 34, PadHeight = 40, PadDelay = 0.2f, PadPush = 30000, PadPlayerSpeed = 620;
	const float BurstReach = 180, FlingReach = 480, FallReach = 1200, WooferAngle = 45, WooferStep = 2;
	const float ChopReach = 62, ChopSide = 30, ChopRest = 0.5f;
	const float DroneHeight = 90, DroneSpeed = 320, DroneReach = 900, DroneStep = 0.12f, DroneDamage = 120;
	const string Smoke = "maps/zombie/fx_zmb_tranzit_turbine_explo", Steam = "maps/zombie_highrise/fx_highrise_trmpl_steam_os", Wave = "maps/zombie_buried/fx_buried_subwoofer_blast", Sparks = "maps/zombie/fx_zmb_tranzit_electric_trap_on";

	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	public Device Kind { get => (Device)SentKind; set => SentKind = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }
	/// <summary>It has power, or doesn't need any.</summary>
	[Sync( SyncFlags.FromHost )] public bool Runs { get; set; }
	/// <summary>What's left of it.</summary>
	[Sync( SyncFlags.FromHost )] public float Life { get; set; }
	[Sync( SyncFlags.FromHost )] float Aim { get; set; }

	TimeSince _age, _running;
	TimeUntil _next, _flicker = 0;
	bool _fades;
	TimeUntil? _fling;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	static ZombiesMode Mode => ZombiesMode.Current;

	internal static IEnumerable<Contraption> All( Scene scene ) => scene.GetAllComponents<Contraption>();

	/// <summary>Whether a Turbine gives power to this place.</summary>
	internal static bool HasPower( Scene scene, Vector3 at ) => All( scene ).Any( x => x.Kind == Device.Turbine && x.Runs && x.WorldPosition.Distance( at ) < PowerReach );

	internal static Contraption Create( Scene scene, Device kind, float life, Guid owner, Transform at )
	{
		var thing = scene.CreateObject( false );
		thing.Name = Gears.TitleOf( kind );
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldTransform = at;
		var it = thing.AddComponent<Contraption>();
		(it.Kind, it.Life, it.Owner, it.Runs) = (kind, life, owner, !Gears.NeedsPower( kind ));
		thing.Enabled = true;
		thing.NetworkSpawn();
		return it;
	}

	GameObject Maker => ZombiesMode.Alive( Scene ).FirstOrDefault( x => x.Network.OwnerId == Owner )?.GameObject;

	protected override void OnStart()
	{
		_age = 0;
		_running = 0;
		_sinceClip = 0;
		if ( Application.IsDedicatedServer ) return;
		Build();
	}

	// On the host

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || Kind == Device.None ) return;
		if ( Kind == Device.Drone ) Fly();
		if ( Kind == Device.Turbine ) Spin();
		else if ( Gears.NeedsPower( Kind ) )
		{
			bool runs = HasPower( Scene, WorldPosition );
			if ( runs && !Runs ) _running = 0;
			Runs = runs;
		}
		if ( Runs && Kind is Device.Turret or Device.Trap or Device.Drone && Runs ) Life -= Time.Delta;
		if ( Life <= 0 )
		{
			Break();
			return;
		}
		if ( _fling is { } fling && fling ) Launch();
		if ( !Runs || !_next || _fling is not null ) return;
		switch ( Kind )
		{
			case Device.Turret: Shoot( TurretReach, TurretDamage, TurretStep, TurretAngle ); break;
			case Device.Drone: Shoot( DroneReach, DroneDamage, DroneStep, 180 ); break;
			case Device.Trap: Zap(); break;
			case Device.Springpad when _age > ResetTime: Watch(); break;
			case Device.Subwoofer: Boom(); break;
			case Device.Chopper when _age > 0.5f: Chop(); break;
		}
	}

	/// <summary>A Turbine runs well at first, stutters later, and breaks in the end.</summary>
	void Spin()
	{
		int load = All( Scene ).Count( x => x != this && Gears.NeedsPower( x.Kind ) && x.WorldPosition.Distance( WorldPosition ) < PowerReach );
		Life -= Time.Delta * (1 + (Runs ? load * 2 + (Mode?.PoweredDoorsNear( WorldPosition ) ?? 0) : 0));
		if ( _age < 1.5f )
		{
			Runs = false;
			return;
		}
		if ( Life >= HalfLife ) _fades = false;
		else if ( _flicker )
		{
			_fades = !_fades;
			_flicker = Life < LowLife ? _fades ? Game.Random.Float( 6, 12 ) : Game.Random.Float( 3, 7 ) : _fades ? Game.Random.Float( 3, 8 ) : Game.Random.Float( 12, 20 );
		}
		Runs = !_fades;
	}

	Vector3 Muzzle => Kind == Device.Drone ? WorldPosition : WorldPosition + Vector3.Up * 36;

	void Shoot( float reach, float damage, float step, float angle )
	{
		_next = step;
		var from = Muzzle;
		var forward = WorldRotation.Forward;
		if ( Specials.Near( Scene, from, reach ).FirstOrDefault( x => Vector3.GetAngle( forward.WithZ( 0 ), (x.Middle - from).WithZ( 0 ) ) < angle && Specials.Sees( Scene, from, x ) ) is not { } zombie )
		{
			_next = 0.25f;
			return;
		}
		Aim = Rotation.LookAt( (zombie.Middle - from).WithZ( 0 ) ).Yaw() - WorldRotation.Yaw();
		zombie.Harm( damage * Game.Random.Float( 0.8f, 1.2f ), Maker, GameObject, from );
		Flash( from, zombie.IsValid() ? zombie.Middle : from );
	}

	void Zap()
	{
		if ( _running < TrapWarmUp ) return;
		_next = TrapStep;
		foreach ( var player in ZombiesMode.Alive( Scene ).Where( x => Covers( x.WorldPosition, TrapReach, TrapHeight ) && !ZombiesMode.IsDown( x ) ) )
			Hurt( player, TrapSting );
		if ( Scene.GetAllComponents<Zombie>().FirstOrDefault( x => x.CanSuffer && Covers( x.WorldPosition, TrapReach, TrapHeight ) ) is not { } zombie ) return;
		zombie.Slay( Maker, GameObject, WorldPosition, Doom.Shocked );
		Hear( "wpn_zmb_electrap_zap" );
	}

	bool Covers( Vector3 at, float reach, float height ) => (at - WorldPosition).WithZ( 0 ).Length < reach && at.z - WorldPosition.z > -20 && at.z - WorldPosition.z < height;

	void Hurt( PlayerController player, float amount ) =>
		player.GetComponent<IDamageable>()?.OnDamage( new DamageInfo { Damage = amount, Origin = WorldPosition, Position = player.WorldPosition + Vector3.Up * 40 } );

	float ResetTime => MathF.Max( 1, _look?.Clips.GetValueOrDefault( "o_zombie_buildable_tramplesteam_reset_zombie" ) ?? 0 );

	bool IsOnPad( Vector3 at )
	{
		var own = WorldTransform.PointToLocal( at );
		return MathF.Abs( own.x ) < PadSide && MathF.Abs( own.y ) < PadSide && own.z > -16 && own.z < PadHeight;
	}

	void Watch()
	{
		if ( !Scene.GetAllComponents<Zombie>().Any( x => x.CanSuffer && IsOnPad( x.WorldPosition ) ) && !ZombiesMode.Alive( Scene ).Any( x => IsOnPad( x.WorldPosition ) ) ) return;
		_fling = PadDelay;
	}

	void Launch()
	{
		_fling = null;
		_next = ResetTime + 0.4f;
		Act( "o_zombie_buildable_tramplesteam_launch", "o_zombie_buildable_tramplesteam_reset_zombie" );
		foreach ( var zombie in Scene.GetAllComponents<Zombie>().Where( x => x.CanSuffer && IsOnPad( x.WorldPosition ) ).ToArray() )
		{
			zombie.Slay( Maker, GameObject, WorldPosition - WorldRotation.Forward * 30 + Vector3.Down * 60, Doom.Blown, PadPush );
			Life--;
		}
		foreach ( var player in ZombiesMode.Alive( Scene ).Where( x => IsOnPad( x.WorldPosition ) ) )
		{
			Throw( player, WorldRotation.Forward * PadPlayerSpeed * 0.7f + Vector3.Up * PadPlayerSpeed );
			Life -= 5;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Throw( PlayerController player, Vector3 speed )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.PreventGrounding( 0.2f );
		player.Body.Velocity = speed;
	}

	void Boom()
	{
		_next = WooferStep;
		if ( _running < 1 ) return;
		Blast();
		foreach ( var zombie in Specials.Near( Scene, WorldPosition, FallReach ) )
		{
			var way = (zombie.WorldPosition - WorldPosition).WithZ( 0 );
			if ( Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), way ) > WooferAngle || !Specials.Sees( Scene, WorldPosition + Vector3.Up * 40, zombie ) ) continue;
			if ( way.Length > FlingReach )
			{
				zombie.Harm( 15, Maker, GameObject, WorldPosition, Doom.None, 0, Zombie.QuietTag );
				zombie.React( "acid_stun", 1.5f );
				continue;
			}
			if ( way.Length < BurstReach ) zombie.Sound( "zmb_death_gibs" );
			zombie.Slay( Maker, GameObject, WorldPosition + Vector3.Down * 60, way.Length < BurstReach ? Doom.Vanish : Doom.Blown, PadPush * 0.7f );
			Life--;
		}
	}

	void Chop()
	{
		var near = Scene.GetAllComponents<Zombie>().Where( x => x.CanSuffer && WorldTransform.PointToLocal( x.WorldPosition ) is var at && at.x > -20 && at.x < ChopReach && MathF.Abs( at.y ) < ChopSide * 2 && at.z > -90 && at.z < 40 ).ToArray();
		if ( near.Length == 0 ) return;
		_next = ChopRest;
		Act( "o_zmb_chopper_slice_fast", null );
		Hear( "zmb_headchopper_swing" );
		foreach ( var zombie in near )
		{
			// They're gone right after they die
			zombie.Sound( "zmb_exp_jib_headchopper_zombie" );
			zombie.Behead( Maker, GameObject );
			Life--;
		}
	}

	/// <summary>The drone stays near whoever made it, and goes home when it's done.</summary>
	void Fly()
	{
		if ( Maker is not { } maker )
		{
			Life = 0;
			return;
		}
		var goal = maker.WorldPosition + Vector3.Up * DroneHeight + Rotation.FromYaw( Time.Now * 25 ).Forward * 90;
		var clear = Scene.Trace.Ray( maker.WorldPosition + Vector3.Up * 60, goal ).Radius( 12 ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip", "player", "npc" ).Run();
		var way = clear.EndPosition - WorldPosition;
		WorldPosition += way.ClampLength( MathF.Max( DroneSpeed, way.Length * 1.5f ) * Time.Delta );
		if ( way.WithZ( 0 ).Length > 20 ) WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( way.WithZ( 0 ) ), Time.Delta * 3 );
	}

	void Break()
	{
		Burst();
		Mode?.LoseGear( Owner, Kind );
		GameObject.Destroy();
	}

	// For everyone

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst()
	{
		EffectSystem.Play( Scene, Smoke, WorldPosition, Vector3.Up );
		Mount?.Sounds?.PlayAt( Kind == Device.Drone ? "zmb_qrdrone_leave" : "zmb_turbine_explo", WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Hear( string sound ) => Mount?.Sounds?.PlayAt( sound, WorldPosition + Vector3.Up * 20 );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Blast()
	{
		EffectSystem.Play( Scene, Wave, WorldPosition + Vector3.Up * 40, WorldRotation.Forward );
		if ( Mount?.Sounds is { } sounds && sounds.FirstOf( "wpn_zmb_subwoofer_fire", "zmb_subwoofer_fire", "zmb_buried_subwoofer_fire", "wpn_subwoofer_fire", "zmb_turbine_pulse" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Flash( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		var at = from + (to - from).Normal * 30;
		if ( mount.GetGun( "rpd_zm" )?.Weapon is { } gun )
		{
			EffectSystem.Play( Scene, gun.WorldFlash, at, (to - from).Normal );
			mount.Sounds?.PlayAt( mount.Sounds.FirstOf( "wpn_rpd_fire_npc", gun.FireSound ), at );
		}
	}

	string _once, _then, _clip;
	TimeSince _sinceClip;

	/// <summary>Do something once, and something else after that.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Act( string clip, string then )
	{
		(_once, _then, _clip) = (clip, then, null);
		if ( clip.Contains( "tramplesteam" ) && !Application.IsDedicatedServer )
		{
			EffectSystem.Play( Scene, Steam, WorldPosition, Vector3.Up );
			if ( Mount?.Sounds is { } sounds && sounds.FirstOf( "zmb_highrise_launcher_launch", "zmb_highrise_launcher_fire", "wpn_zmb_electrap_start" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
		}
	}

	GearLook _look;
	SkinnedModelRenderer _shape;
	GameObject _top;
	SoundHandle _hum;
	bool _hums;
	float _shownAim, _nextFlash;

	void Build()
	{
		_look = ZombiesMode.LookOf( Scene, Kind );
		if ( _look is null ) return;
		var place = new GameObject( GameObject, true, "Shape" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_shape = place.AddComponent<SkinnedModelRenderer>();
		_shape.Model = _look.Model;
		if ( _look.Top is null ) return;
		_top = new GameObject( GameObject, true, "Top" ) { LocalPosition = _look.Pivot };
		_top.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_top.AddComponent<ModelRenderer>().Model = _look.Top;
	}

	string Rest => Kind switch
	{
		Device.Turbine => !Runs ? null : Life > HalfLife ? "o_zombie_buildable_turbine_fullpower" : Life > LowLife ? "o_zombie_buildable_turbine_halfpower" : "o_zombie_buildable_turbine_neardeath",
		Device.Springpad => _age < ResetTime ? "o_zombie_buildable_tramplesteam_reset" : "o_zombie_buildable_tramplesteam_compressed_idle",
		_ => null
	};

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( _look is null ) Build();
		Animate();
		if ( _top.IsValid() )
		{
			_shownAim = MathX.LerpDegrees( _shownAim, Aim, MathF.Min( 1, Time.Delta * 12 ) );
			_top.LocalRotation = Rotation.FromYaw( _shownAim );
		}
		if ( Kind == Device.Trap && Runs && RealTime.Now > _nextFlash )
		{
			_nextFlash = RealTime.Now + 0.3f;
			EffectSystem.Play( Scene, Sparks, WorldPosition, Vector3.Up );
		}
		if ( Runs == _hums ) return;
		_hums = Runs;
		var (start, loop, stop) = Kind switch
		{
			Device.Turbine => (null, "zmb_turbine_loop", null),
			Device.Turret => ("wpn_zmb_turret_start", "wpn_zmb_turret_loop", "wpn_zmb_turret_stop"),
			Device.Trap => ("wpn_zmb_electrap_start", "wpn_zmb_electrap_loop", "wpn_zmb_electrap_stop"),
			Device.Springpad or Device.Chopper => (null, "zmb_highrise_launcher_loop", null),
			Device.Drone => (null, "veh_qrdrone_loop", null),
			_ => ((string)null, (string)null, (string)null)
		};
		_hum?.Stop( 0.4f );
		_hum = null;
		if ( Mount?.Sounds is not { } sounds ) return;
		if ( (Runs ? start : stop) is { } once ) sounds.PlayAt( once, WorldPosition );
		if ( Runs && loop is not null ) _hum = sounds.Play( loop, GameObject, Vector3.Up * 20 );
	}

	void Animate()
	{
		if ( _look is not { Clips.Count: > 0 } || !_shape.IsValid() ) return;
		var clip = _once ?? Rest;
		if ( clip is null || !_look.Clips.TryGetValue( clip, out float length ) || length <= 0 ) return;
		if ( clip != _clip )
		{
			_clip = clip;
			_sinceClip = 0;
			_shape.UseAnimGraph = false;
			_shape.Sequence.Name = clip;
			_shape.Sequence.Looping = false;
			_shape.PlaybackRate = 0;
		}
		_shape.Sequence.TimeNormalized = _once is null && !clip.EndsWith( "reset" ) ? _sinceClip % length / length : MathF.Min( _sinceClip / length, 0.9999f );
		if ( _once is not null && _sinceClip >= length ) (_once, _then) = (_then, null);
	}

	protected override void OnDestroy() => _hum?.Stop();

	// Whoever put it there can have it back

	IEnumerable<Vector3> IShop.Counters => Kind != Device.Drone && Mode?.CanTakeBack( this ) == true ? [WorldPosition] : [];
	string IShop.Verb => "to";
	(string, int, string)? IShop.Offer( PlayerController player ) => ($"pick up the {Gears.TitleOf( Kind )}", 0, null);
	void IShop.Buy( PlayerController player ) => ZombiesMode.TakeBack( player, this );
}
