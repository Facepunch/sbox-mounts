using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// The Hunter as the game's bot plays it: it runs survivors down, crouches screeching once one is in reach, pounces,
/// and shreds the survivor it lands on until a teammate shoves it off or it dies. Up close it claws instead.
/// The pounce itself is <see cref="HunterPounce"/>.
/// </summary>
[Title( "L4D Hunter" )]
[Category( "Left 4 Dead" )]
public sealed class Hunter : SpecialInfected
{
	private protected override bool Crouched => GetComponent<HunterPounce>() is { State: HunterPounce.Phase.Crouch };

	private protected override void Swung() => GetComponent<HunterPounce>()?.Swing();

	/// <summary>A shove knocks it off a survivor it has pinned, and stops a pounce in mid-air.</summary>
	private protected override bool Shoved( Vector3 away, bool forward )
	{
		if ( GetComponent<HunterPounce>()?.Shoved() != true ) return false;
		PlayFullFlinch( $"ACT_TERROR_HUNTER_POUNCE_KNOCKOFF_{(forward ? away.x < 0 ? "BACKWARD" : "FORWARD" : away.y > 0 ? "L" : "R")}", 0 );
		return true;
	}
}

/// <summary>
/// The Hunter bot's pounce, as L4D2's HunterAttack and HunterLeapToCover behaviours run it, with the defaults read from
/// its server.dll. Ranges run from its feet to the nearest point of the survivor's body, as INextBot::IsRangeLessThan measures:
/// <list type="bullet">
/// <item>it crouches for a survivor within hunter_pounce_ready_range (500) and not over 500 above it, or one in view
/// within z_hunter_lunge_distance (750);</item>
/// <item>crouched it keeps closing in, at z_crouch_speed (75): the bot's chase path still updates on every turn it doesn't launch;</item>
/// <item>after z_pounce_crouch_delay (1 s) crouched, with them within 750, in view and its hull's path to them clear, it
/// fixes its aim (HunterPounce): at their feet, led by their velocity times 0.002 a unit of distance, raised by the tangent
/// of hunter_pounce_loft_rate (0.035) degrees a unit, up to hunter_pounce_max_loft_angle (45), times the distance; after a
/// Normal difficulty reaction of 0.1 to 0.33 s it lunges from its eyes that way at z_lunge_power (600) plus z_lunge_up
/// (200) straight up, in place of the speed it had. Under sv_gravity (800) that carries at most about 670 over level
/// ground, so lunges from near 750 come down short; z_hunter_lunge_pitch, meant for that, is registered but never read;</item>
/// <item>landing on a survivor pins them: z_pounce_damage (5) every z_pounce_damage_interval (0.5 s) after
/// z_pounce_damage_delay (1 s), until a shove knocks it off, it dies or they do. The long-pounce bonus only counts
/// where players control the infected (Versus), so the bot's coop pounce has none;</item>
/// <item>in a lunge its ground is anything flatter than z_hunter_ground_normal (0.2): it lands there, and a steeper wall
/// clips its velocity, as Source's air move does, so it slides along it. L4D2 registers ACT_TERROR_HUNTER_LUNGE_ONTO_WALL
/// but neither server nor client ever plays it;</item>
/// <item>z_pounce_damage_interrupt (50) damage taken while crouched or in the air calls the pounce off;</item>
/// <item>within 50 it claws instead;</item>
/// <item>hurt, not by fire, from beyond hunter_committed_attack_range (75), or with its survivor pinned by another, it
/// leaps away to cover, until it lands, no survivor is within hunter_leap_away_give_up_range (1000) or one comes within 75;</item>
/// <item>with no one left to hunt it stays where it lost them.</item>
/// </list>
/// </summary>
[Title( "L4D Hunter Pounce" )]
[Category( "Left 4 Dead" )]
public sealed class HunterPounce : CreatureBehaviour, INpcPart, Component.ICollisionListener
{
	internal const float ClawRange = SpecialInfected.ClawRange;
	const float ReadyRange = 500, LungeRange = 750, CommittedRange = 75, GiveUpRange = 1000, CrouchDelay = 1, LoftRate = 0.035f, MaxLoft = 45;
	/// <summary>z_crouch_speed (75): it creeps on toward the survivor while crouched.</summary>
	const float CrouchSpeed = 75;
	/// <summary>Source's sv_gravity, for the arc of its leaps; the scene's may differ.</summary>
	const float SvGravity = 800;
	/// <summary>CTerrorGameRules' ducked view height: the crouched bot lunges from its eyes.</summary>
	const float DuckEye = 44;
	/// <summary>z_hunter_ground_normal: a lunging hunter stands on any surface whose normal is this far up.</summary>
	const float GroundNormal = 0.2f;
	const float LungePower = 600, LungeUp = 200, PinDamage = 5, PinInterval = 0.5f, PinDelay = 1, DamageInterrupt = 50, LungeInterval = 0.1f, MaxAirTime = 4;
	/// <summary>Where Melee_Pounce's claws come down, from the hunter's origin (measured in game).</summary>
	static readonly Vector3 ShredReach = new( -12, 9, 0 );

	public enum Phase { None, Crouch, Flight, Landing, Pinning }

	[Sync( SyncFlags.FromHost )] public Phase State { get; private set; }
	/// <summary>Since the phase began, for clients too: the flight shows the pounce clip, then its loop.</summary>
	[Sync( SyncFlags.FromHost )] TimeSince Since { get; set; }

	string _crouchIdle, _crouchWalk, _pounce, _pounceIdle, _shred, _land;
	string[] _swings = [];
	GameObject _victim;
	Vector3 _cover;
	Vector3? _aim;
	float _hurt, _gravityScale;
	TimeSince _launched;
	TimeUntil _nextLunge, _nextWarn, _nextVoice, _nextShred, _nextFlee, _nextPath, _reaction;
	Hl2.Leap.Flight? _flight;
	bool _hunting, _motion, _fleeing;

	public override string Animation => State switch
	{
		Phase.Crouch => _crouchWalk is not null && Npc.Animation.MoveVelocity.WithZ( 0 ).Length > 10 ? _crouchWalk : _crouchIdle,
		Phase.Flight => Since < Duration( _pounce, 0 ) ? _pounce : _pounceIdle,
		Phase.Landing => _land,
		Phase.Pinning => _shred,
		_ => null
	};

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(_crouchIdle, true), (_crouchWalk, true), (_pounce, false), (_pounceIdle, true), (_shred, true), (_land, false)];

	public override IEnumerable<string> GestureChoices => _swings;

	public override bool AllowsRun => State == Phase.None;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_crouchIdle = sequences.FindActivity( "ACT_CROUCHIDLE" );
		_crouchWalk = sequences.FindActivity( "ACT_RUN_CROUCH" );
		_pounce = sequences.FindActivity( "ACT_TERROR_HUNTER_POUNCE" );
		_pounceIdle = sequences.FindActivity( "ACT_TERROR_HUNTER_POUNCE_IDLE" );
		_shred = sequences.FindActivity( "ACT_TERROR_HUNTER_POUNCE_MELEE" );
		_land = sequences.FindActivity( "ACT_TERROR_HUNTER_LANDING_HARD" );
		// Each Melee_0N swing has a Melee_0N_Delta that poses the arms alone
		_swings = [.. sequences.WithActivity( "ACT_TERROR_ATTACK" ).Select( s => sequences.Get( s.Name + "_Delta" ) )
			.Where( s => s is { Delta: true } && model.AnimationClips().ContainsKey( s.Name ) ).Select( s => s.Name )];
	}

	/// <summary>Host: a claw swing the creature has just started.</summary>
	public void Swing()
	{
		if ( _swings.Length > 0 ) PlayGesture( Game.Random.FromArray( _swings ) );
	}

	public override bool Think( GameObject target )
	{
		var npc = Npc;
		switch ( State )
		{
			case Phase.Crouch: return _fleeing ? CrouchingToFlee() : Crouching( target );
			case Phase.Flight: return Flying( target );
			case Phase.Landing:
				if ( Since < Duration( _land, 0 ) ) return true;
				Enter( Phase.None );
				return false;
			case Phase.Pinning: return Pinning();
		}

		// L4D2's infected never head back to where they spawned: with no one left to chase it stands where it lost them
		if ( !target.IsValid() )
		{
			if ( !_hunting ) return false;
			npc.Movement?.Stop();
			return true;
		}
		_hunting = true;

		// The stalking snarl while it runs a survivor down
		if ( _nextVoice <= 0 )
		{
			_nextVoice = Game.Random.Float( 2, 4 );
			PlaySound( "HunterZombie.Voice" );
		}

		// "Let the survivor get back up!": another hunter has them, so it leaps off rather than wait over them
		if ( Npcs.IsPlayer( target ) && SpecialInfected.IsHeld( target ) )
		{
			if ( _nextFlee <= 0 ) StartFlee();
			if ( State == Phase.None ) npc.Movement?.Stop();
			return true;
		}
		if ( !CanPounce( target ) || !npc.IsOnGround || Range( WorldPosition, target ) < ClawRange || !WantsCrouch( target ) )
			return false;

		npc.Movement?.Stop();
		_victim = target;
		_hurt = 0;
		_nextWarn = 0;
		_nextPath = 0;
		Enter( Phase.Crouch );
		return true;
	}

	void Enter( Phase phase )
	{
		State = phase;
		Since = 0;
		_aim = null;
	}

	/// <summary>From a point to the nearest point of the target's body.</summary>
	internal static float Range( Vector3 from, GameObject target ) => SpecialInfected.Range( from, target );

	/// <summary>A survivor it can pin: a living player no special infected holds.</summary>
	static bool CanPounce( GameObject target ) => Npcs.IsPlayer( target ) && Npcs.HealthOf( target ) is { Health: > 0 } && !SpecialInfected.IsHeld( target );

	/// <summary>Near enough and not far above it, or in view and within a lunge.</summary>
	bool WantsCrouch( GameObject target )
	{
		var range = Range( WorldPosition, target );
		return range <= ReadyRange && WorldPosition.z + ReadyRange >= target.WorldPosition.z || range <= LungeRange && ClearView( target );
	}

	bool Crouching( GameObject target )
	{
		// HunterPounce: it holds the crouch and the aim it fixed, then lunges; only losing its victim calls that off
		if ( _aim is { } aim && _victim.IsValid() )
		{
			if ( _reaction <= 0 ) Lunge( aim );
			return true;
		}
		if ( target != _victim || !CanPounce( target ) || Range( WorldPosition, target ) < ClawRange || !WantsCrouch( target ) )
		{
			Enter( Phase.None );
			return false;
		}

		Turn( target.WorldPosition );
		if ( _nextPath <= 0 )
		{
			_nextPath = 0.4f;
			Npc.Movement?.MoveTo( target.WorldPosition, ClawRange, CrouchSpeed );
		}
		// The screech that tells the survivors it is ready
		if ( _nextWarn <= 0 )
		{
			_nextWarn = Game.Random.Float( 2, 3 );
			PlaySound( "HunterZombie.Warn" );
		}
		var to = Npcs.CapturePoint( target );
		if ( Since >= CrouchDelay && _nextLunge <= 0 && Range( WorldPosition, target ) <= LungeRange && ClearView( target ) && HullClear( to, target ) )
		{
			Npc.Movement?.Stop();
			_aim = Lofted( target.WorldPosition, target.GetComponent<PlayerController>()?.Velocity ?? default );
			// The bot's reaction by z_difficulty: Easy 0.2 to 0.66 s, Normal 0.1 to 0.33 s, Hard and Expert 0.1 s
			_reaction = SpecialInfected.Skill switch { 0 => Game.Random.Float( 0.2f, 0.66f ), 1 => Game.Random.Float( 0.1f, 0.33f ), _ => 0.1f };
		}
		return true;
	}

	/// <summary>The bot's aim point for a lunge at a spot: led by how the spot moves, raised by the loft for its distance.</summary>
	Vector3 Lofted( Vector3 spot, Vector3 velocity )
	{
		var distance = spot.Distance( WorldPosition );
		// The lead is level: the look-at point keeps the spot's own height plus the loft
		return spot + velocity.WithZ( 0 ) * distance * 0.002f + Vector3.Up * MathF.Tan( MathF.Min( distance * LoftRate, MaxLoft ).DegreeToRadian() ) * distance;
	}

	/// <summary>CLunge: off from its eyes toward the aim point.</summary>
	void Lunge( Vector3 aimPoint )
	{
		var npc = Npc;
		var aim = Rotation.LookAt( aimPoint - (WorldPosition + Vector3.Up * DuckEye) ).Angles();
		npc.Movement?.Stop();
		WorldRotation = Rotation.FromYaw( aim.yaw );

		// Up a unit first so it leaves the ground cleanly
		if ( !Trace( Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Up * 2 ) ).Hit )
			WorldPosition += Vector3.Up;
		if ( _flight is null && GetComponent<Rigidbody>() is { } body && body.IsValid() )
		{
			_gravityScale = body.GravityScale;
			body.GravityScale = SvGravity / MathF.Max( Scene.PhysicsWorld.Gravity.Length, 1 );
		}
		_flight ??= Hl2.Leap.TakeOff( npc, aim.Forward * LungePower + Vector3.Up * LungeUp );
		_launched = 0;
		PlaySound( "HunterZombie.Pounce" );
		Enter( Phase.Flight );
	}

	bool Flying( GameObject target )
	{
		var npc = Npc;
		var body = GetComponent<Rigidbody>();
		var velocity = body.IsValid() ? body.Velocity.WithZ( 0 ) : default;
		// Only on a real turn: writing a flying body's transform every frame throws away its physics substeps
		if ( velocity.Length > 10 && Rotation.LookAt( velocity ) is var facing && WorldRotation.Distance( facing ) > 1 ) WorldRotation = facing;

		foreach ( var prey in new[] { _victim, target } )
		{
			if ( prey.IsValid() && CanPin( prey ) && Npcs.Touches( GameObject, prey, Center, Hull.Size.x * 0.5f + 8, out _ ) )
			{
				Pin( prey );
				return true;
			}
		}

		// Source's air move clips its velocity off a wall it runs into: what drove it in is gone, the rest slides it along
		if ( body.IsValid() && Surface( velocity ) is { z: < GroundNormal } wall )
			body.Velocity -= wall * MathF.Min( body.Velocity.Dot( wall ), 0 );

		// Down on anything flatter than z_hunter_ground_normal, once it no longer rises faster than Source's 140 jump speed
		var grounded = npc.IsOnGround || body.IsValid() && body.Velocity.z <= 140 && Surface( Vector3.Down ) is { z: >= GroundNormal };
		if ( !(_launched > 0.1f && grounded) && _launched < MaxAirTime )
			return true;
		return Landed();
	}

	void Component.ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( IsProxy || State != Phase.Flight || collision.Other.GameObject?.Root is not { } other ) return;
		if ( CanPin( other ) ) Pin( other );
	}

	/// <summary>The normal of the world its hull touches, within a couple of units that way.</summary>
	Vector3? Surface( Vector3 direction )
	{
		if ( direction.Length < 1 ) return null;
		var half = Hull.Size * 0.5f - Vector3.One;
		var tr = Trace( Scene.Trace.Box( new BBox( -half, half ), Center, Center + direction.Normal * 3 ).WithoutTags( "npc", "ragdoll", "player" ) );
		return tr.Hit && !tr.StartedSolid ? tr.Normal : null;
	}

	/// <summary>Down from a lunge that pinned nobody: a missed pounce, or the end of a leap to cover ("Escaped!").</summary>
	bool Landed()
	{
		EndFlight();
		if ( !_fleeing ) PlaySound( "HunterZombie.Pounce.Miss" );
		_fleeing = false;
		Npc.Movement?.Stop();
		_nextLunge = LungeInterval;
		Enter( _land is null ? Phase.None : Phase.Landing );
		return _land is not null;
	}

	bool CanPin( GameObject other ) => Npcs.IsPlayer( other ) && Npcs.HealthOf( other ) is { Health: > 0 }
		&& !SpecialInfected.IsHeld( other ) && Npc.GetDisposition( other ) == Disposition.Hostile;

	void Pin( GameObject victim )
	{
		EndFlight();
		_fleeing = false;
		_victim = victim;
		_nextShred = PinDelay;
		var body = GetComponent<Rigidbody>();
		// Knocked over the way it flew: the survivor's head that way
		var along = body.IsValid() ? body.Velocity.WithZ( 0 ) : default;
		if ( along.Length < 1 ) along = WorldRotation.Forward;
		if ( body.IsValid() )
		{
			_motion = body.MotionEnabled;
			body.Velocity = Vector3.Zero;
			body.MotionEnabled = false;
		}
		Npc.Movement?.Stop();
		HunterPinned.Apply( victim, GameObject, along.Normal );
		Straddle( victim.GetComponent<HunterPinned>() );
		PlaySound( "HunterZombie.Pounce.Hit" );
		Enter( Phase.Pinning );
	}

	bool Pinning()
	{
		var victim = _victim;
		if ( !victim.IsValid() || Npcs.HealthOf( victim ) is not { Health: > 0 } || victim.GetComponent<HunterPinned>()?.By != GameObject )
		{
			Release();
			return false;
		}
		Straddle( victim.GetComponent<HunterPinned>() );
		if ( _nextShred <= 0 )
		{
			_nextShred = PinInterval;
			PlaySound( "HunterZombie.Pounce.shred" );
			Npc.Damage( victim, Center, Npcs.CapturePoint( victim ), DamageTags.Melee, PinDamage );
		}
		return true;
	}

	/// <summary>Crouched over the survivor lying on their back, facing their head, claws on their chest.</summary>
	void Straddle( HunterPinned pinned )
	{
		var rotation = Rotation.FromYaw( Rotation.LookAt( pinned.Facing ).Yaw() );
		WorldRotation = rotation;
		WorldPosition = pinned.Chest.WithZ( pinned.Spot.z ) - rotation * ShredReach;
	}

	/// <summary>
	/// HunterLeapToCover: crouched, it lunges for cover from the threat, re-aiming as it waits; it gives up with no survivor
	/// within 1000 ("Far away") or one within 75 ("Very close - attack!").
	/// </summary>
	bool StartFlee()
	{
		_nextFlee = 1;
		if ( !SurvivorsAllowFlee() || Infected.Cover( LungeRange ) is not { } cover ) return false;
		_cover = cover;
		_fleeing = true;
		Npc.Movement?.Stop();
		if ( State != Phase.Crouch ) Enter( Phase.Crouch );
		return true;
	}

	bool CrouchingToFlee()
	{
		if ( !SurvivorsAllowFlee() )
		{
			_fleeing = false;
			Enter( Phase.None );
			return false;
		}
		Turn( _cover );
		if ( Since >= CrouchDelay && _nextLunge <= 0 && Npc.IsOnGround ) Lunge( Lofted( _cover, default ) );
		return true;
	}

	bool SurvivorsAllowFlee()
	{
		var nearest = Infected.Survivors().Select( p => Range( WorldPosition, p.GameObject ) ).DefaultIfEmpty( float.MaxValue ).Min();
		return nearest <= GiveUpRange && nearest >= CommittedRange;
	}

	SpecialInfected Infected => (SpecialInfected)Npc;

	/// <summary>Host: a shove; true when it knocked the hunter off its victim. One in mid-air stops the pounce dead.</summary>
	public bool Shoved()
	{
		var state = State;
		if ( state == Phase.Pinning ) PlaySound( "HunterZombie.Pounce.Cancel" );
		if ( state is Phase.Flight && GetComponent<Rigidbody>() is { } body && body.IsValid() )
			body.Velocity = body.Velocity.WithX( 0 ).WithY( 0 );
		Release();
		_nextLunge = CrouchDelay;
		return state == Phase.Pinning;
	}

	/// <summary>Host: lets its victim go, or comes out of the air, and stands.</summary>
	void Release()
	{
		EndFlight();
		if ( _victim.IsValid() && _victim.GetComponent<HunterPinned>() is { } pinned && pinned.By == GameObject )
			pinned.Free();
		if ( State == Phase.Pinning && GetComponent<Rigidbody>() is { } body && body.IsValid() )
			body.MotionEnabled = _motion;
		_victim = null;
		_fleeing = false;
		Enter( Phase.None );
	}

	void EndFlight()
	{
		if ( _flight is not { } flight ) return;
		Hl2.Leap.Land( Npc, flight );
		if ( GetComponent<Rigidbody>() is { } body && body.IsValid() ) body.GravityScale = _gravityScale;
		_flight = null;
	}

	void INpcPart.OnNpcHurt( Component.IDamageable.DamageEvent damage )
	{
		// Enough damage while it crouches or flies calls the pounce off: it stands, or falls out of the air unable to pin
		if ( State is Phase.Crouch or Phase.Flight && !_fleeing )
		{
			_hurt += damage.AcceptedDamage;
			if ( _hurt >= DamageInterrupt )
			{
				PlaySound( "HunterZombie.PainShort" );
				_nextLunge = CrouchDelay;
				if ( State == Phase.Flight ) Release();
				else Enter( Phase.None );
				return;
			}
		}

		// "Ouch! Fleeing to cover!": hurt from beyond arm's reach, and not by fire
		var info = damage.DamageInfo;
		if ( State is not (Phase.None or Phase.Crouch) || _fleeing || info.Tags.Contains( DamageTags.Burn ) || info.Tags.Contains( "fire" ) ) return;
		var attacker = info.Attacker;
		// shortcut: the bot tries on every hit; a second's wait after a scan spares rapid fire the 128-spot search, check if a hunter ignores a second shot
		if ( _nextFlee <= 0 && (!attacker.IsValid() || Range( attacker.WorldPosition, GameObject ) > CommittedRange) )
			StartFlee();
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death ) => Release();

	protected override void OnDestroy()
	{
		if ( Networking.IsHost ) Release();
	}

	void Turn( Vector3 point )
	{
		if ( (point - WorldPosition).WithZ( 0 ) is { Length: > 1 } toward )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( toward ), Time.Delta * 10 );
	}

	BBox Hull => GetComponentInChildren<BoxCollider>() is { } box && box.IsValid() ? box.GetWorldBounds() : GameObject.GetBounds();
	Vector3 Center => Hull.Center;

	/// <summary>Nothing solid between its eyes and the survivor's chest.</summary>
	bool ClearView( GameObject target )
	{
		var tr = Trace( Scene.Trace.Ray( WorldPosition + Vector3.Up * 40, Npcs.CapturePoint( target ) ).WithoutTags( "npc", "ragdoll" ) );
		return !tr.Hit || tr.GameObject?.Root == target.Root;
	}

	/// <summary>Its body's path to the survivor clear, above what it would step over (Source's 18 unit step).</summary>
	bool HullClear( Vector3 to, GameObject target )
	{
		var half = Hull.Size * 0.5f - Vector3.One * 2;
		var tr = Trace( Scene.Trace.Box( new BBox( -half.WithZ( half.z - 18 ), half ), Center, to ).WithoutTags( "npc", "ragdoll" ) );
		return !tr.Hit || tr.GameObject?.Root == target.Root;
	}

	SceneTraceResult Trace( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
}

/// <summary>
/// A survivor a Hunter has pounced: pinned where it landed, unable to move, fight or shove, until the Hunter is
/// knocked off or killed. Added once and kept, as <see cref="Bgt.Stun"/> is: the host writes who holds them, the
/// survivor's own client holds them down.
/// </summary>
[Hide]
public sealed class HunterPinned : Component
{
	[Sync( SyncFlags.FromHost )] public GameObject By { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Spot { get; private set; }
	/// <summary>Which way their head lies: the way the hunter flew.</summary>
	[Sync( SyncFlags.FromHost )] public Vector3 Facing { get; private set; }

	/// <summary>Their chest, lying on their back.</summary>
	public Vector3 Chest => Spot + Facing * 36 + Vector3.Up * 8;

	bool Held => By.IsValid();
	IDisposable _fixed, _update;
	bool _lying, _wasThirdPerson;
	Transform _bodyLocal;

	internal static bool IsPinned( GameObject victim ) => victim.GetComponent<HunterPinned>() is { Held: true };

	internal static void Apply( GameObject victim, GameObject hunter, Vector3 facing )
	{
		var pinned = victim.GetComponent<HunterPinned>();
		var first = !pinned.IsValid();
		if ( first ) pinned = victim.AddComponent<HunterPinned>();
		pinned.By = hunter;
		pinned.Spot = victim.WorldPosition;
		pinned.Facing = facing;
		if ( first ) victim.Network.Refresh( pinned );
	}

	/// <summary>Host: lets the survivor go.</summary>
	internal void Free() => By = null;

	protected override void OnStart()
	{
		if ( GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		_fixed = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, Hold, nameof( HunterPinned ), "Pinned survivor movement" );
		_update = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, Disarm, nameof( HunterPinned ), "Pinned survivor actions" );
	}

	void Hold()
	{
		if ( !Held ) return;
		Disarm();
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() ) return;
		player.WorldPosition = Spot;
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
	}

	void Disarm()
	{
		if ( !Held ) return;
		Input.AnalogMove = Vector3.Zero;
		foreach ( var action in Actions ) Input.Clear( action );
	}

	static readonly string[] Actions = ["jump", "duck", "attack1", "attack2", "reload", "use", "run"];

	/// <summary>On every client: knocked flat on their back, and seen from behind on their own screen, as the game shows a pinned survivor.</summary>
	protected override void OnPreRender()
	{
		var player = GetComponent<PlayerController>();
		var body = player?.Renderer;
		if ( !body.IsValid() ) return;
		if ( Held )
		{
			if ( !_lying )
			{
				_lying = true;
				_bodyLocal = body.GameObject.LocalTransform;
				if ( !player.IsProxy )
				{
					_wasThirdPerson = player.ThirdPerson;
					player.ThirdPerson = true;
					// Looking down along their own body, at the hunter on top of them
					player.EyeAngles = new Angles( 35, Rotation.LookAt( Facing ).Yaw(), 0 );
				}
			}
			body.GameObject.WorldPosition = Spot + Vector3.Up * 6;
			body.GameObject.WorldRotation = Rotation.LookAt( Vector3.Up, Facing );
		}
		else if ( _lying )
		{
			_lying = false;
			body.GameObject.LocalTransform = _bodyLocal;
			if ( !player.IsProxy ) player.ThirdPerson = _wasThirdPerson;
		}
	}

	protected override void OnFixedUpdate()
	{
		// The hunter is gone without letting go (removed, or its host left): free the survivor
		if ( Networking.IsHost && Held && By.GetComponent<HunterPounce>() is not { State: HunterPounce.Phase.Pinning } )
			Free();
	}

	protected override void OnDestroy()
	{
		_fixed?.Dispose();
		_update?.Dispose();
	}
}
