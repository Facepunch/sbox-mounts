namespace BlackOps2;

/// <summary>A lift, a cable car or a vehicle. The host says when it leaves, and everyone moves their own from there.</summary>
[Hide]
public sealed class Ride : Component, IShop
{
	internal const string Tag = "ride";
	const float DoorTime = 1, PathDelay = 0.15f, RoadUp = 70, RoadDown = 140, RoadEase = 12, RoadRoom = 14;
	/// <summary>The part of a lift that people stand in, seen from its middle.</summary>
	const float InnerSide = 8, HeadRoom = 90;

	internal RidePlan Plan { get; set; }
	internal SkinnedModelRenderer Renderer { get; set; }
	internal ModelCollider Body { get; set; }
	internal GameObject[] Doors { get; set; } = [];
	internal GameObject[] Blockers { get; set; } = [];
	internal BBox Shape { get; set; }
	/// <summary>Where people sit, seen from its middle.</summary>
	internal Vector3[] Seats { get; set; } = [];

	RideState _state;
	bool _checked, _wantsPaths, _moves;
	TimeSince _sincePhase;
	TimeUntil _paths;
	float _opened;
	SoundHandle _hum;
	float? _back, _front;
	string _clip;
	TimeSince _sinceClip;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;

	internal RideState State => _state;
	internal RideLeg Leg => Plan.Legs[_state.Stop];
	internal bool IsMoving => _state.Phase == RidePhase.Moves;

	/// <summary>Whether someone is in it, or on it.</summary>
	internal bool Has( Vector3 feet )
	{
		var at = WorldTransform.PointToLocal( feet );
		var inside = Plan.Kind == RideKind.Tank ? new BBox( Shape.Mins, Shape.Maxs + Vector3.Up * HeadRoom ) : Shape.Grow( -InnerSide );
		return at.x > inside.Mins.x && at.x < inside.Maxs.x && at.y > inside.Mins.y && at.y < inside.Maxs.y && at.z > (Plan.Kind == RideKind.Tank ? 40 : -20) && at.z < inside.Maxs.z;
	}

	/// <summary>Whether it's about to go over someone.</summary>
	internal bool Hits( Vector3 feet )
	{
		var at = WorldTransform.PointToLocal( feet );
		return Shape.Grow( 6 ).Contains( at.WithZ( Shape.Center.z ) ) && (Plan.Kind == RideKind.Lift ? at.z is > -70 and < -12 && Leg.Frames[^1].Position.z < Leg.Frames[0].Position.z : at.z is > -50 and < 25);
	}

	IEnumerable<Vector3> IShop.Counters => Plan is null || Plan.Kind == RideKind.Plane ? Mode is { CanFly: true } && !IsMoving ? Plan.Counters.Select( WhereIs ) : [] : _state.Phase is not (RidePhase.Waits or RidePhase.Cools) ? [] : Plan.Counters.Where( IsHere ).Select( WhereIs );
	string IShop.Verb => "to";
	bool IsHere( RideCounter counter ) => counter.Stop < 0 || counter.Stop == _state.Stop;
	internal Vector3 WhereIs( RideCounter counter ) => counter.Moves ? WorldTransform.PointToWorld( counter.At ) : counter.At;
	internal RideCounter CounterOf( PlayerController player ) => Plan.Counters.Where( IsHere ).OrderBy( x => WhereIs( x ).Distance( player.WorldPosition ) ).FirstOrDefault();

	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) =>
		Plan is null || Mode is not { } mode || IsMoving || _state.Phase == RidePhase.Warns && Plan.Kind != RideKind.Plane || Plan.Kind == RideKind.Plane && (!mode.CanFly || ZombiesMode.IsAboard( player )) || CounterOf( player ) is not { } counter ? null
			: (counter.Title, mode.CostOf( counter ), _state.Phase == RidePhase.Cools ? "It has to cool down" : mode.WhyNot( player, counter ));

	void IShop.Buy( PlayerController player )
	{
		if ( ((IShop)this).Offer( player ) is not { } offer ) return;
		if ( offer.Problem is null ) ZombiesMode.StartRide( player, Plan.Id );
		else if ( Sounds is { } sounds ) sounds.PlayAt( sounds.FirstOf( "zmb_no_cha_ching", "evt_perk_deny" ), player.WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		if ( Plan is null ) return;
		var state = Mode?.StateOf( Plan ) ?? new RideState { Stop = Plan.Firsts[0] };
		if ( !_checked || state.Phase != _state.Phase || state.Stop != _state.Stop ) Turn( state );
		var place = IsMoving ? Leg.At( Time.Now - _state.Since ) : Leg.Frames[0];
		if ( Plan.Wheelbase > 0 ) place = OnRoad( place );
		if ( !place.Position.AlmostEqual( WorldPosition, 0.001f ) || place.Rotation.Distance( WorldRotation ) > 0.001f )
		{
			var before = WorldTransform;
			WorldTransform = place;
			if ( Plan.Kind != RideKind.Plane ) Carry( before );
			else if ( before.Position.Distance( place.Position ) > JumpWay ) Transform.ClearInterpolation();
		}
		if ( Plan.Kind == RideKind.Plane )
		{
			SeatThem();
			return;
		}
		if ( !_wantsPaths || !_paths ) return;
		_wantsPaths = false;
		Scene.NavMesh.RequestTilesGeneration( Shape.Transform( WorldTransform ).Grow( 60 ) );
	}

	/// <summary>Take this player along. The engine would push them with the ground, but that falls away below them when it goes down.</summary>
	void Carry( Transform before )
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.Body.IsValid() ) continue;
			var at = before.PointToLocal( player.WorldPosition );
			bool rides = player.GroundObject.IsValid() && player.GroundObject.GetComponentInParent<Ride>() == this
				|| at.x > Shape.Mins.x && at.x < Shape.Maxs.x && at.y > Shape.Mins.y && at.y < Shape.Maxs.y && at.z > Shape.Mins.z - 4 && at.z < Shape.Maxs.z + CarryRoom;
			if ( !rides ) continue;
			var turn = WorldRotation * before.Rotation.Inverse;
			player.WorldPosition += WorldTransform.PointToWorld( at ) - before.PointToWorld( at );
			if ( Plan.Kind == RideKind.Tank && IsLow( player.WorldPosition, WorldPosition - before.Position ) ) (player.Mode as SoldierMove)?.Duck();
			// The controller turns their view by itself
			player.Body.Velocity *= Rotation.FromYaw( turn.Yaw() );
		}
	}

	const float JumpWay = 400;
	LiveEffect _smoke;

	/// <summary>Everyone keeps their own player in their seat.</summary>
	void SeatThem()
	{
		if ( Mode is not { } mode || mode.Me is not { } me || mode.SeatOf( me ) is not { } seat || seat >= Seats.Length ) return;
		var place = WorldTransform.PointToWorld( Seats[seat] );
		bool jumps = place.Distance( me.WorldPosition ) > JumpWay;
		me.WorldPosition = place;
		if ( jumps ) me.GameObject.Transform.ClearInterpolation();
		if ( me.Body.IsValid() ) me.Body.Velocity = Vector3.Zero;
		(me.Mode as SoldierMove)?.Duck();
	}

	/// <summary>Whether there's no room to stand soon.</summary>
	bool IsLow( Vector3 feet, Vector3 step )
	{
		var way = step / MathF.Max( Time.Delta, 0.001f ) * DuckTime;
		return Scene.Trace.Sphere( 12, feet + Vector3.Up * 66, feet + Vector3.Up * 66 + way ).WithTag( "world" ).WithoutTags( Tag ).Run().Hit;
	}

	const float DuckTime = 0.6f;

	/// <summary>How far above its roof someone who jumps still comes along.</summary>
	const float CarryRoom = 50;

	/// <summary>Something else happens with it now.</summary>
	void Turn( RideState state )
	{
		var old = _state;
		bool moved = _checked && IsMoving, first = !_checked;
		_state = state;
		_checked = true;
		_sincePhase = 0;
		if ( first ) _opened = IsMoving ? 0 : 1;
		if ( first || moved != IsMoving )
		{
			// Zombies find their way into it only where it stops
			_moves = IsMoving;
			foreach ( var blocker in Blockers ) if ( blocker.IsValid() ) blocker.Enabled = _moves;
			if ( _moves ) Scene.NavMesh.RequestTilesGeneration( Shape.Transform( WorldTransform ).Grow( 60 ) );
			_wantsPaths = true;
			_paths = PathDelay;
		}
		if ( first || Sounds is not { } sounds ) return;
		var (warn, start, loop, stop, ready) = Plan.Kind switch
		{
			RideKind.Lift => ("", "zmb_elevator_run_start", "zmb_elevator_run", "zmb_elevator_run_stop", ""),
			RideKind.Pod => ("zmb_esc_pod_bump", old.Stop == 0 ? "zmb_esc_pod_break" : "zmb_elevator_run_start", "zmb_elevator_run", "zmb_esc_pod_crash", ""),
			RideKind.Gondola => ("", "zmb_gondola_start", "zmb_gondola_loop", "zmb_gondola_stop", ""),
			RideKind.Plane => ("zmb_plane_countdown_alarm", _state.Stop == 0 ? "zmb_plane_takeoff" : "zmb_plane_fall", _state.Stop == 0 ? "" : "zmb_plane_fire", "", ""),
			RideKind.Bus => ("zmb_bus_horn_warn", "zmb_bus_horn_leave", "zmb_bus_exterior_loop", "zmb_bus_stop_move", ""),
			_ => ("", "zmb_tank_start", "zmb_tank_loop", "zmb_tank_stop", "zmb_tank_ready")
		};
		if ( Plan.Kind == RideKind.Lift && moved != IsMoving ) sounds.Play( "zmb_elevator_ding", GameObject, Vector3.Up * 60 );
		string now = IsMoving ? start : moved ? stop : _state.Phase == RidePhase.Warns ? warn : old.Phase == RidePhase.Cools ? ready : "";
		if ( now != "" ) sounds.Play( now, GameObject, Vector3.Up * 60 );
		if ( Plan.Kind == RideKind.Gondola && moved != IsMoving ) sounds.Play( "zmb_gondola_door", GameObject, Vector3.Zero );
		_hum?.Stop( 0.5f );
		_hum = IsMoving && loop != "" ? sounds.Play( loop, GameObject, Vector3.Up * 40 ) : null;
	}

	/// <summary>Roads aren't as smooth as the way along them.</summary>
	Transform OnRoad( Transform place )
	{
		var front = place.Position + place.Rotation.Forward * Plan.Wheelbase;
		float share = _back is null ? 1 : MathF.Min( 1, Time.Delta * RoadEase );
		_back = Height( place.Position, _back, share );
		_front = Height( front, _front, share );
		var back = place.Position.WithZ( _back.Value );
		return new( back, Rotation.LookAt( front.WithZ( _front.Value ) - back ) );
	}

	float Height( Vector3 at, float? before, float share )
	{
		var hit = Scene.Trace.Ray( at + Vector3.Up * RoadUp, at + Vector3.Down * RoadDown ).WithTag( "world" ).WithoutTags( Tag, MapFiller.ClipTag, "player", "npc" ).Run();
		// It doesn't drive into holes
		float road = at.z - Plan.RoadHeight;
		float found = Math.Clamp( hit.Hit && !hit.StartedSolid ? hit.HitPosition.z : road, road - RoadRoom, road + RoadRoom );
		return before is { } old && MathF.Abs( old - found ) < RoadUp ? MathX.Lerp( old, found, share ) : found;
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || !_checked ) return;
		_opened = Math.Clamp( _opened + (IsMoving ? -1 : 1) * Time.Delta / DoorTime, 0, 1 );
		for ( int i = 0; i < Doors.Length; i++ )
		{
			var door = Plan.Doors[i];
			if ( !Doors[i].IsValid() ) continue;
			var at = door.Stays ? door.At : WorldTransform.ToWorld( door.At );
			// Those of the other stop stay shut
			bool here = door.Stop == (IsMoving && _opened <= 0 ? -1 : _state.Stop);
			Doors[i].WorldTransform = at.WithPosition( at.Position + (here ? door.Open * _opened : Vector3.Zero) );
		}
		Animate();
	}

	/// <summary>It's a part of its bench until it leaves, and burns on its way down.</summary>
	void Fly()
	{
		if ( Renderer.IsValid() ) Renderer.Enabled = IsMoving;
		if ( !IsMoving || _smoke is not null && _smokeStop == _state.Stop ) return;
		_smokeStop = _state.Stop;
		int stop = _state.Stop;
		_smoke = EffectSystem.PlayOn( Scene, stop == 0 ? "maps/zombie_alcatraz/fx_alcatraz_plane_trail" : "maps/zombie_alcatraz/fx_alcatraz_plane_fire_trail", () => this.IsValid() && IsMoving && _state.Stop == stop ? new Transform( WorldTransform.PointToWorld( new Vector3( -40, 0, -20 ) ), Rotation.LookAt( WorldRotation.Backward ) ) : null );
		if ( stop == 1 && Mode is { } mode && mode.Me is { } me && mode.SeatOf( me ) is not null ) mode.Fade( Color.White, 0.3f, 1 );
	}

	int _smokeStop = -1;

	void Animate()
	{
		if ( Plan.Kind == RideKind.Plane )
		{
			Fly();
			return;
		}
		if ( !Renderer.IsValid() || Clips.Count == 0 ) return;
		var (clip, loops) = Plan.Kind switch
		{
			RideKind.Lift => !(Mode?.IsLiftOn( this ) ?? true) ? ("v_zombie_elevator_doors_close", false)
				: _state.Phase == RidePhase.Warns ? ($"v_zombie_elevator_doors_{Voice}_banging_before_leaving", true)
				: IsMoving ? ($"v_zombie_elevator_doors_{Voice}_trying_to_close", true) : ("v_zombie_elevator_doors_open", false),
			RideKind.Pod => (IsMoving ? "fxanim_zm_highrise_elevator_prestine_drop_anim" : _state.Stop == 1 ? "fxanim_zm_highrise_elevator_prestine_impact_anim" : "fxanim_zm_highrise_elevator_prestine_idle_anim", _state.Stop == 0),
			RideKind.Bus => (IsMoving ? "v_zombie_bus_all_doors_close" : "v_zombie_bus_all_doors_open", false),
			_ => (null, false)
		};
		if ( clip is null || !Clips.TryGetValue( clip, out float length ) ) return;
		if ( clip != _clip )
		{
			_sinceClip = _clip is null && !loops ? 100 : 0;
			_clip = clip;
			Renderer.UseAnimGraph = false;
			Renderer.Sequence.Name = clip;
			Renderer.Sequence.Looping = false;
			Renderer.PlaybackRate = 0;
		}
		Renderer.Sequence.TimeNormalized = loops ? _sinceClip % length / length : MathF.Min( _sinceClip / length, 0.9999f );
	}

	/// <summary>How long each of its moves is.</summary>
	internal Dictionary<string, float> Clips { get; set; } = [];

	/// <summary>Every machine bangs on the doors in its own way.</summary>
	string Voice => Mode?.MachineOn( this ) switch
	{
		"whos_who" => "whoswho",
		"double_tap" => "doubletap",
		"quick_revive" => "marathon",
		"mule_kick" => "mulekick",
		"pack_a_punch" => "pap",
		"speed_cola" => "speed",
		_ => "jugg"
	};

	protected override void OnDestroy() => _hum?.Stop();
}
