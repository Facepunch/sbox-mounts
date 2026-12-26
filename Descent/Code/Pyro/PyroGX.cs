using System;

namespace Descent;

// BaseChair owns mounting, network seat occupancy, exit clearance and the player's movement mode.
// The ship owns motion and inventory. Only the host simulates them.
public sealed partial class PyroGX : BaseChair
{
	const float Scale = PolyModelLoader.UnitScale;
	internal static PigFile Data => GameMount.Current?.Pig;
	float Radius => Data.Models[Data.Ship.Model].Radius * Scale;
	int Difficulty => Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 );
	Vector3 _velocity, _spin, _move, _turn;
	[Sync( SyncFlags.FromHost )] internal DescentLevel SimulationOwner { get; set; }
	MineClock _flightClock;
	int _flightTicks;
	float FlightTime => _flightTicks * MineClock.Seconds;
	Vector2 _pendingLook;
	bool _fireHeld;
	float _lastCommand;
	PlayerController _driver;
	IDisposable _hook;
	bool _entered, _fire, _missile;
	bool _sceneEnded;
	ModelRenderer _hull;
	PlayerController _seated;
	readonly List<ModelRenderer> _hidden = new();

	void UpdatePilot( PlayerController pilot )
	{
		if ( ReferenceEquals( _seated, pilot ) ) return;
		foreach ( var renderer in _hidden )
			if ( renderer.IsValid() && renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = true;
		_hidden.Clear();
		_seated = pilot;
		if ( !pilot.IsValid() ) return;
		// A human skeleton extends through the canopy. Only change local presentation, never the
		// networked component state or the character controller used by BaseChair.
		foreach ( var renderer in pilot.GameObject.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( !renderer.SceneObject.IsValid() || !renderer.SceneObject.RenderingEnabled ) continue;
			renderer.SceneObject.RenderingEnabled = false;
			_hidden.Add( renderer );
		}
	}

	protected override void OnStart()
	{
		base.OnStart();
		_hull = GetComponent<ModelRenderer>();
		if ( Networking.IsHost )
		{
			_ammo[0] = Math.Max( _ammo[0], 7 - Difficulty );
			Missiles = _ammo[Secondary];
		}
	}
	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( Application.IsDedicatedServer ) return;
		_hook = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -200, ReadControls, nameof( ReadControls ), "Pyro-GX controls" );
	}
	protected override void OnDisabled()
	{
		ReleaseHudProjection();
		ResetModelLight();
		_localThrust = default;
		if ( _refuelVoice.IsValid() ) _refuelVoice.Stop( 0 );
		_refuelVoice = null;
		_nextRefuelSound = 0;
		_hook?.Dispose();
		_hook = null;
		_flightClock = default;
		_pendingLook = default;
		_fireHeld = _fire = _missile = false;
		UpdatePilot( null );
		_entered = false;
		_pilotPage?.Dispose();
		_pilotPage = null;
		ExitRun = null;
		if ( _hull.IsValid() && _hull.SceneObject.IsValid() ) _hull.SceneObject.RenderingEnabled = true;
		if ( Networking.IsHost && GetOccupant() is { } pilot && pilot.IsValid() ) Eject( pilot );
		base.OnDisabled();
	}
	public override Transform CalculateEyeTransform( PlayerController player ) =>
		FinishState == 5 ? new( ExitEye, ExitRotation ) :
		_escapeLevel.IsValid() && _escapeLevel.TryGetExitView( out _, out var view ) ? view : new( WorldPosition, WorldRotation );

	// A guest can keep ticking the previous scene while the host builds the next
	// mine. Only retire the exact outgoing ship, never its replacement.
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable | NetFlags.SendImmediate )]
	internal static void SetSceneEnding( Guid shipId, bool ending )
	{
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( shipId ) is PyroGX ship && ship.IsValid() )
			ship._sceneEnded = ending;
	}

	void ReadControls()
	{
		if ( _sceneEnded ) return;
		var pilot = GetOccupant();
		UpdatePilot( pilot );
		bool local = pilot.IsValid() && !pilot.IsProxy;
		bool justEntered = local && !_entered;
		if ( local != _entered )
		{
			_entered = local;
			_chase = false;
			_localThrust = default;
			if ( !local )
			{
				ReleaseHudProjection();
				_hintEnd = 0;
				ShowHull( true );
			}
		}
		if ( !local && !(LocalWalker && FinishState != 0) ) return;
		if ( FinishState != 0 )
		{
			Input.Clear( "use" );
			if ( FinishState != 5 && (Input.Keyboard.Pressed( "E" ) || Input.Keyboard.Pressed( "Enter" ) ||
				Input.EscapePressed || (SimulationOwner.IsValid() && SimulationOwner.TotalChaos && Input.Pressed( "jump" ))) )
				AcceptResult();
			return;
		}
		if ( PilotDying )
		{
			if ( PilotExploded && ContinueAfterDeath() ) ContinueFlight();
			Input.Clear( "use" );
			return;
		}
		if ( !pilot.ThirdPerson && !_escapeLevel.IsValid() ) ReadHudKeys();
		// Handle the seat once. The press used to board must not also eject us.
		bool leave = !justEntered && Input.Keyboard.Pressed( "E" );
		Input.Clear( "use" );
		if ( _escapeLevel.IsValid() && (_escapeLevel.Standalone || _escapeLevel.ExitPhase != EscapePhase.Finished) )
		{
			if ( leave ) _escapeLevel.RequestScoreAdvance();
			return;
		}
		if ( leave )
		{
			AskToLeave( pilot );
			return;
		}
		// KCONFIG.C: default mouse sensitivity 8/8, independent per-axis limits.
		var mouse = Input.MouseDelta;
		int Key( string name ) => Input.Keyboard.Down( name ) ? 1 : 0;
		var move = new Vector3( Key( "W" ) - Key( "S" ), Key( "A" ) - Key( "D" ),
			(Input.Down( "jump" ) ? 1 : 0) - (Input.Down( "duck" ) ? 1 : 0) );
		// Mouse up is negative Y, which pitches the nose up in s&box.
		_localThrust = move;
		var turn = new Vector3( mouse.y / 25f, -mouse.x / 35f, Key( "C" ) - Key( "Z" ) );
		if ( Input.Keyboard.Down( "C" ) ) Input.Clear( "InspectMenu" );
		int slot = -1;
		for ( int i = 0; i < Keys.Length; i++ )
			if ( Input.Keyboard.Pressed( Keys[i] ) ) slot = i;
		bool fire = Input.Down( "attack1" );
		bool missile = Input.Down( "attack2" ) || Input.Pressed( "attack2" );
		if ( Networking.IsHost ) ApplyCommand( Connection.Local, move, turn, fire, missile, slot );
		else SendControls( Id, move, turn, fire, missile, slot );
		Input.Clear( "jump" );
	}
	static readonly string[] Keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"];

	// Instance RPCs fail in the engine before we can reject in-flight input
	// for a destroyed seat. Resolve the component in the current scene only.
	[Rpc.Host]
	static void SendControls( Guid shipId, Vector3 move, Vector3 turn, bool fire, bool missile, int slot )
	{
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( shipId ) is not PyroGX ship
			|| !ship.IsValid() || !ship.Active || ship._sceneEnded ) return;
		ship.ApplyCommand( Rpc.Caller, move, turn, fire, missile, slot );
	}

	void ApplyCommand( Connection caller, Vector3 move, Vector3 turn, bool fire, bool missile, int slot )
	{
		var pilot = GetOccupant();
		if ( FinishState != 0 || PilotDying || !pilot.IsValid() || (caller != Connection.Local && pilot.Network.Owner != caller) ) return;
		if ( !float.IsFinite( move.LengthSquared ) || !float.IsFinite( turn.LengthSquared ) ) return;
		if ( _driver != pilot )
		{
			_charging = _missile = false;
			_pendingLook = default;
			_fire = false;
			Charge = 0;
		}
		_driver = pilot;
		_lastCommand = Time.Now;
		_move = move.Clamp( -1, 1 );
		_pendingLook += new Vector2( turn.x, turn.y );
		_turn.z = Math.Clamp( turn.z, -1, 1 );
		_fireHeld = fire;
		_fire |= fire;
		_missile |= missile;
		SelectSlot( slot, true );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || SimulationOwner.IsValid() ) return;
		for ( int left = _flightClock.Advance( Time.Delta ); left > 0 && !GameObject.IsDestroyed; left-- )
			StepFlight( left + _flightClock.Fraction );
	}

	internal void StepFlight( float stepsLeft )
	{
		if ( _escapeLevel.IsValid() || PilotDying ) return;
		if ( !Networking.IsHost || Data?.Ship is not { } ship ) return;
		_flightTicks++;
		TickMessages();
		bool active = _driver.IsValid() && GetOccupant() == _driver && Time.Now - _lastCommand < 0.5f;
		if ( !active )
		{
			_move = _turn = default;
			_pendingLook = default;
			_fireHeld = _fire = _missile = _charging = false;
			Charge = 0;
			_driver = null;
			// The DOS signed shift can leave a negative subpixel remainder at rest.
			if ( _spin.Length < 2f / (One * ship.Drag) ) _spin = default;
			if ( _velocity.Length < 2f * Scale / (One * ship.Drag) ) _velocity = default;
			if ( _spin == Vector3.Zero && _velocity == Vector3.Zero && _rollUnits == 0 ) return;
		}
		const int frame = MineClock.Frame;
		if ( active )
		{
			// Mouse input is a displacement. Reserve the partial tick's share.
			var look = _pendingLook / stepsLeft;
			_pendingLook -= look;
			_turn.x = Math.Clamp( look.x, -0.5f, 0.5f );
			_turn.y = Math.Clamp( look.y, -1f, 1f );
			VisitMine( frame / (float)One );
			Weapons( frame / (float)One );
			_fire = _fireHeld;
			if ( GameObject.IsDestroyed ) return;
		}
		Fly( ship, frame, active );
	}

	void Slide( float dt )
	{
		if ( _mineLevel.IsValid() && (uint)_segment < _mineLevel.SegmentCount &&
			_mineLevel.Mine.SideMask( _mineLevel.LocalPoint( WorldPosition ), _segment ) == 0 )
		{
			SlideMine( Fixed( dt ) );
			return;
		}
		if ( _velocity == Vector3.Zero && _driver.IsValid() ) CollectAlong( WorldPosition, WorldPosition );
		// OBJECT.C uses the polymodel radius. PHYSICS.C retries a player's slide up to eight times.
		for ( int i = 0; i < 8 && dt > 0 && _velocity != Vector3.Zero; i++ )
		{
			var end = WorldPosition + _velocity * dt;
			var hit = Scene.Trace.Sphere( Radius, WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "pyro_mine" ).Run();
			if ( hit.StartedSolid ) { _velocity = default; break; }
			if ( _driver.IsValid() ) CollectAlong( WorldPosition, hit.EndPosition );
			WorldPosition = hit.EndPosition;
			if ( !hit.Hit ) break;
			// COLLIDE.C collide_player_and_wall, excluding actor contacts.
			float speed = -_velocity.Dot( hit.Normal );
			float damage = speed / (Scale * 128);
			var wall = hit.GameObject?.GetComponent<DescentWall>();
			wall?.Bump( _driver );
			if ( damage >= 1f / 3 && (wall.IsValid() || hit.GameObject?.GetComponentInParent<IDamageable>() is null) )
			{
				DescentEffects.PlayGameSound( 70, WorldPosition );
				if ( Shields > 10 ) DamageShip( damage );
			}
			_velocity += hit.Normal * speed;
			dt *= 1 - hit.Fraction;
		}
	}
}
