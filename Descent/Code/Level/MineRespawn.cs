namespace Descent;

public sealed partial class DescentLevel
{
	RetailMine.Placement[] _starts;
	int[] _arenaOrder;
	PyroGX[] _guests;
	RetailMine.Placement AssignedStart( int slot ) => _starts[_arenaOrder == null ? slot : _arenaOrder[slot]];

	Transform StartPose( RetailMine.Placement obj ) =>
		new( WorldTransform.PointToWorld( obj.Position.Position ),
			WorldRotation * Rotation.LookAt( obj.Forward.Direction, obj.Up.Direction ) );

	// GAMESEQ.C retains player zero and OBJ_COOP for co-op, or the eight
	// player/ghost records for Anarchy. Keep only references to mine records.
	void PrepareStarts()
	{
		bool Include( int type, int index ) => TotalChaos ? type is 4 or 12 : type == 14 || (index == 0 && type == 4);
		int count = 0;
		foreach ( var obj in Mine.Objects.Span ) if ( Include( obj.Type, count ) ) count++;
		if ( count == 0 || (TotalChaos && count != 8) )
			throw new System.IO.InvalidDataException( $"Invalid starts in {Mine.Name}" );
		_starts = new RetailMine.Placement[count];
		int next = 0;
		foreach ( var obj in Mine.Objects.Span ) if ( Include( obj.Type, next ) ) _starts[next++] = obj;
		if ( !TotalChaos || !Networking.IsHost ) return;
		// NETWORK.C network_send_sync seeds with the BIOS time of day.
		_random.State = (uint)(System.DateTime.Now.TimeOfDay.TotalDays * 0x1800b0);
		if ( Networking.IsActive && Networking.MaxPlayers > 0 ) count = System.Math.Min( count, Networking.MaxPlayers );
		_arenaOrder = TotalChaosMission.AssignSlots( count, _random );
	}

	// Keep the controller's slot until disconnect, including while on foot.
	void UpdateGuests()
	{
		if ( !Standalone || !Networking.IsHost || !Networking.IsActive || !_levelShip.IsValid() ) return;
		if ( _guests == null )
		{
			if ( Connection.All.Count <= 1 ) return;
			_guests = new PyroGX[(_arenaOrder?.Length ?? _starts.Length) - 1];
		}
		int occupied = 0;
		for ( int i = 0; i < _guests.Length; i++ )
		{
			var ship = _guests[i];
			if ( !ship.IsValid() ) continue;
			if ( Connection.All.Contains( ship.AssignedPilot ) ) { occupied++; continue; }
			RelinkGenerator( ship.GameObject, FindSegment( ship.WorldPosition ), -1 );
			ship.GameObject.Destroy();
			_guests[i] = null;
		}
		if ( _roundEnding || occupied >= _guests.Length || occupied + 1 >= Connection.All.Count ) return;
		foreach ( var pilot in Scene.GetAllComponents<PlayerController>() )
		{
			var owner = pilot.Network.Owner;
			if ( !pilot.Active || owner == null || owner == Connection.Local ) continue;
			bool assigned = false;
			foreach ( var ship in _guests )
				if ( ship.IsValid() && ship.AssignedPilot == owner ) { assigned = true; break; }
			if ( assigned ) continue;
			// Keep matrix rows attached to the same connection even if the
			// controllers arrive in a different order after changing scenes.
			int first = 0;
			if ( _guestCarry != null && _guestCarry.TryGetValue( owner.Id, out var saved )
				&& saved.Slot > 0 && saved.Slot <= _guests.Length ) first = saved.Slot - 1;
			for ( int offset = 0; offset < _guests.Length; offset++ )
			{
				int slot = (first + offset) % _guests.Length;
				if ( _guests[slot].IsValid() ) continue;
				var start = StartPose( AssignedStart( slot + 1 ) );
				var guest = SpawnPilotShip( start, owner );
				guest.PlayerSlot = slot + 1;
				if ( _guestCarry != null && _guestCarry.Remove( owner.Id, out var incoming ) ) guest.RestorePilot( incoming );
				_guests[slot] = guest;
				guest.Sit( pilot );
				break;
			}
		}
	}

	PyroGX SpawnPilotShip( Transform pose, Connection owner )
	{
		var go = GameObject.Clone( PrefabFile.Load( "mount://descent/items/pyro-gx.prefab" ), pose );
		_actors.Add( go );
		var ship = go.GetComponent<PyroGX>();
		ship.SimulationOwner = this;
		ship.AssignedPilot = owner;
		ship.Callsign = owner?.DisplayName ?? "";
		ship.PlayerStart = pose;
		if ( Networking.IsActive ) go.NetworkSpawn();
		return ship;
	}

	internal bool BeginDeath( PyroGX ship )
	{
		if ( !Standalone || ship.SimulationOwner != this || Result != null || !ship.GetOccupant().IsValid() ) return false;
		ship.StartDeath();
		return true;
	}

	// OBJECT.C dead_player_frame waits for new input after the explosion.
	void TickDeath( PyroGX ship )
	{
		if ( !ship.IsValid() || ship.FinishState != 0 || !ship.PilotDying || Result != null ) return;
		if ( !ship.PilotExploded )
		{
			if ( ship.AdvanceDeath() )
				DescentEffects.PlayClip( _pig.Ship.Explosion, ship.WorldPosition, ship.MineRadius );
			else SmallFireball( ship.WorldPosition, ship.MineRadius, 1, MineClock.Frame );
			return;
		}
		if ( !ship.FinishDeath() ) return;
		bool multi = TotalChaos || GeneratorMultiplayer;
		if ( ReactorDestroyed && RoundMode ) { PlayerExit( ship, false, true ); return; }
		if ( ReactorDestroyed || (!multi && Lives( ship, false ) <= 1) )
		{
			ResolveExit( ship, false, true );
			if ( Result is { } result ) FinishLevel( result );
			return;
		}

		if ( !multi ) _initialLives--;
		ship.PlayerRescues = 0;
		if ( TotalChaos ) ship.PlayerStart = ArenaRespawn( ship );
		ship.NewLife( this );
		// Only the master runs robotmaker_proc. MULTI.C multi_do_reappear
		// restores the remote ship without calling StartLevel on the master.
		if ( ship == _levelShip )
		{
			HostagesOnBoard = 0;
			ResetGenerators();
			ClearTransientShots();
		}
		var pos = ship.WorldPosition + ship.WorldRotation.Forward * (ship.MineRadius * (58982 / 65536f));
		DescentEffects.PlayClip( 61, pos, ship.MineRadius );
		int sound = _pig.ClipSound( 61 );
		if ( sound >= 0 ) DescentEffects.PlayGameSound( sound, pos );
	}

	// GAMESEQ.C InitPlayerPosition samples the original order, independently
	// of NETWORK.C's initial permutation. Ignore unreachable pilots.
	Transform ArenaRespawn( PyroGX pilot )
	{
		_random.State = (uint)(RealTime.Now * 1000);
		System.Func<int, int, bool> fly = CanFly;
		bool Near( PyroGX other, RetailMine.Placement start )
		{
			if ( !other.IsValid() || other == pilot || other.PilotExploded || !other.GetOccupant().IsValid() ) return false;
			var p = LocalPoint( other.WorldPosition );
			int segment = Mine.FindSegment( p );
			return segment >= 0 && Mine.ConnectedDistance( p, segment, start.Position, start.Segment, 5, fly ) is >= 0 and < 200 * 65536;
		}
		for ( int attempt = 1; ; attempt++ )
		{
			var start = _starts[Random15() % _starts.Length];
			bool near = Near( _levelShip, start );
			if ( _guests != null ) foreach ( var guest in _guests ) near |= Near( guest, start );
			if ( !near || attempt == 16 ) return StartPose( start );
		}
	}

	// GAMESEQ.C StartLevel calls disable_matcens, not init_all_matcens.
	// The loop covers Station[0..Num_robot_centers), including non-makers.
	void ResetGenerators()
	{
		if ( _morphEnd != null ) System.Array.Clear( _morphEnd );
		if ( _network.IsValid() ) _network.MorphLights.Clear();
		if ( _makers == null ) return;
		for ( int i = 0; i < _makers.Length; i++ )
		{
			if ( Mine.Generators.Span[i].Station >= _makers.Length || !_makers[i].Enabled ) continue;
			_makers[i].Life = 0;
			_enabledMakers--;
		}
		if ( _enabledMakers == 0 ) _generatorPilot = null;
	}

	internal void SmallFireball( Vector3 origin, float radius, int scale, int frame )
	{
		if ( Random15() >= frame * 4 ) return;
		int Signed() => Random15() - 16384;
		var delta = new RetailMine.Point( Signed() | 1, Signed(), Signed() ).QuickUnit();
		var position = origin + WorldRotation * delta.Scale( (int)(radius * 32768 / PolyModelLoader.UnitScale) ).Position;
		float size = scale * PolyModelLoader.UnitScale * (1 + Random15() / 16384f);
		if ( FindSegment( position ) < 0 ) return;
		DescentEffects.PlayClip( 2, position, size );
		if ( Random15() < 8192 ) DescentEffects.PlayGameSound( 31, origin );
	}
}

public sealed partial class PyroGX
{
	internal Transform PlayerStart;
	internal Connection AssignedPilot;
	int _deathTick;
	bool _continueDeath;
	[Sync( SyncFlags.FromHost )] private int DeathPhase { get; set; }
	internal bool PilotDying => DeathPhase != 0;
	internal bool PilotExploded => DeathPhase == 2;

	internal void StartDeath()
	{
		_deathTick = 0;
		_continueDeath = false;
		DeathPhase = 1;
	}

	internal bool AdvanceDeath()
	{
		if ( ++_deathTick <= 2 * MineClock.Hz ) return false;
		DeathPhase = 2;
		return true;
	}

	internal bool FinishDeath()
	{
		if ( !_continueDeath && GetOccupant().IsValid() ) return false;
		DeathPhase = 0;
		_continueDeath = false;
		return true;
	}

	[Rpc.Host]
	void ContinueFlight()
	{
		var pilot = GetOccupant();
		if ( !PilotExploded || !pilot.IsValid() ) return;
		if ( pilot.Network.Owner != Rpc.Caller && !(Rpc.Caller == Connection.Local && !pilot.IsProxy) ) return;
		_continueDeath = true;
	}

	static bool ContinueAfterDeath()
	{
		if ( Input.Keyboard.Pressed( "E" ) || Input.Keyboard.Pressed( "Enter" ) || Input.EscapePressed ) return true;
		foreach ( var action in Input.ActionNames )
			if ( Input.Pressed( action ) ) return true;
		return false;
	}

	internal void NewLife( DescentLevel level )
	{
		// Keep the same player, keys, score and earned lives.
		Energy = Shields = 100;
		_owned = 1;
		Primary = Secondary = LaserLevel = Vulcan = 0;
		Quad = false;
		System.Array.Clear( _ammo );
		Missiles = _ammo[0] = 7 - Difficulty;
		_primaryAt = _secondaryAt = _pulse = _invulnerableUntil = HudInvulnerableUntil = Charge = 0;
		_charging = _fireHeld = _fire = _missile = false;
		_velocity = _spin = _move = _turn = default;
		_pendingLook = default;
		_rollUnits = 0;
		WorldPosition = PlayerStart.Position;
		WorldRotation = PlayerStart.Rotation;
		int start = level.FindSegment( WorldPosition );
		level.RelinkGenerator( GameObject, _segment, start );
		_segment = start;
		_mineLevel = level;
	}
}
