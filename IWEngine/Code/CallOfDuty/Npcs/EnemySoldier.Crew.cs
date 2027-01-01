namespace IWEngine.CallOfDuty;

// Soldiers in tanks and cars, on the host
public sealed partial class EnemySoldier
{
	const float RideReach = 1600, BoardReach = 190, JoinReach = 450, TurnFirst = 60, StopReach = 160, FarTarget = 900;

	Vehicle _ride;
	TimeUntil _nextRide = 0, _leave, _nextRoute = 0, _backs = 0;
	TimeSince _sinceMoved = 0, _sinceDriver = 0;
	Vector3[] _route = [];
	int _corner, _stuckTimes;
	Vector3? _target;

	/// <summary>Whether he has time for other things than fighting.</summary>
	internal bool IsCalm => !IsGone && !_sees && !IsSeated && Reload <= 0;

	/// <summary>Someone behind a gun of a vehicle.</summary>
	bool StandsInSeat => IsSeated && Vehicle.SeatOf( GameObject ) is { Kind: SeatKind.Gunner };
	/// <summary>Where his seat is, which is higher than what the engine thinks of as his feet.</summary>
	Vector3 SeatAt => Vehicle.SeatOf( GameObject )?.WorldPosition ?? WorldPosition;
	internal override Vector3 Middle => Manned is not null ? SeatAt + Vector3.Up * MiddleOf( Stance ) : IsSeated && !StandsInSeat ? SeatAt + Vector3.Up * 16 : base.Middle;
	internal override Vector3 EyesAt => Manned is { } gun ? gun.EyesOf( gun.Seats[0] ) : IsSeated && !StandsInSeat ? SeatAt + Vector3.Up * 30 : base.EyesAt;

	private protected override GameObject Seat => Vehicle.SeatOf( GameObject )?.GameObject;
	private protected override Pose? SeatPose => Vehicle.PoseIn( Vehicle.SeatOf( GameObject ) );
	private protected override bool IsInside => Vehicle.Hides( Vehicle.SeatOf( GameObject ) );
	private protected override GameObject WholeOf( GameObject person ) => Vehicle.WholeOf( person );
	private protected override Vector3? SeatedChestOf( GameObject other ) => other.GetComponent<PlayerController>() is { } player && Vehicle.SeatOf( player ) is { } seat ? seat.WorldPosition + Vector3.Up * (seat.Vehicle?.Kind?.Post is { } post ? MiddleOf( post ) : seat.Kind == SeatKind.Gunner ? 42 : 16) : null;

	private protected override Vector3? Dodge()
	{
		if ( Scene.GetAllComponents<Vehicle>().FirstOrDefault( x => x.ComesAt( WorldPosition ) ) is not { } comes ) return null;
		return WorldPosition + comes.WorldRotation.Left * MathF.Sign( Vector3.Dot( WorldPosition - comes.WorldPosition, comes.WorldRotation.Left ) ) * 180;
	}

	/// <summary>Someone in a tank can't be hurt by what most carry.</summary>
	private protected override bool IsSafeFrom( GameObject other ) => Vehicle.SeatOf( other ) is { } seat && Vehicle.Hides( seat ) && Gun?.Launches != true && Vehicle.SeatOf( GameObject )?.Vehicle?.Kind?.MainGun is null;

	/// <summary>Look for something to ride in, and go there.</summary>
	/// <returns>Whether he's on his way to one.</returns>
	private protected override bool HasErrand()
	{
		if ( Match.IsRunning && Match.Current.HasWork( this ) )
		{
			(_ride, _post) = (null, null);
			return false;
		}
		if ( !_ride.IsValid() && TakesPost() ) return true;
		if ( _ride.IsValid() )
		{
			if ( !CanRide( _ride ) || _nextRide )
			{
				(_ride, _nextRide) = (null, Game.Random.Float( 10, 25 ));
				return false;
			}
			if ( WorldPosition.Distance( _ride.WorldPosition ) < BoardReach + (_ride.Kind.IsTank ? 40 : 0) )
			{
				var seat = SeatIn( _ride );
				(_goal, _nextRide) = (null, Game.Random.Float( 15, 40 ));
				Movement.Stop();
				if ( seat.IsValid() && EnterSeat( seat ) ) Board();
				_ride = null;
				return true;
			}
			if ( _goal is null ) SetGoal( _ride.WorldPosition );
			return true;
		}
		if ( !_nextRide || !Match.IsRunning || Match.HasVehicles == false ) return false;
		_nextRide = Game.Random.Float( 3, 8 );
		_ride = Scene.GetAllComponents<Vehicle>().Where( x => CanRide( x ) && x.WorldPosition.Distance( WorldPosition ) < (x.Driver.IsValid() ? JoinReach : RideReach) ).OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault();
		// Not everyone wants to
		if ( !_ride.IsValid() || Game.Random.Float() < (_ride.Kind.IsTank ? 0.25f : 0.5f) )
		{
			_ride = null;
			return false;
		}
		_nextRide = 20;
		return true;
	}

	bool CanRide( Vehicle vehicle ) => vehicle.IsValid() && !vehicle.IsWreck && vehicle.Kind is { IsFixed: false } && vehicle.Health > vehicle.MaxHealth * 0.4f && MathF.Abs( vehicle.Speed ) < 120 && SeatIn( vehicle ).IsValid() && vehicle.IsOpenTo( GameObject );

	/// <summary>The driver's place, or the gun when someone else drives.</summary>
	static VehicleSeat SeatIn( Vehicle vehicle ) => vehicle.Seats.Where( x => x.IsValid() && !x.IsOccupied && (vehicle.Driver.IsValid() || x.Kind == SeatKind.Driver) ).OrderBy( x => x.Kind ).FirstOrDefault();

	void Board()
	{
		_leave = Game.Random.Float( 60, 150 );
		(_sinceMoved, _sinceDriver, _stuckTimes, _route, _target) = (0, 0, 0, [], null);
		Stance = Stance.Standing;
		Aims = false;
	}

	void GetOut( VehicleSeat seat )
	{
		seat.FindExits();
		ExitSeat( null );
		(_goal, _nextRide) = (null, Game.Random.Float( 12, 30 ));
	}

	/// <summary>What he does in there.</summary>
	private protected override void Crew()
	{
		if ( Vehicle.SeatOf( GameObject ) is not { } seat || seat.Vehicle is not { Kind: { } kind } vehicle || Match.IsFrozen ) return;
		if ( kind.IsMounted )
		{
			Man( vehicle, seat );
			return;
		}
		LookAround();
		_velocity = Vector3.Zero;
		if ( vehicle.Driver.IsValid() ) _sinceDriver = 0;
		bool dull = seat.Kind == SeatKind.Driver ? _leave && !_sees || _stuckTimes > 3 : _sinceDriver > 5;
		if ( (dull || vehicle.Health < vehicle.MaxHealth * 0.2f) && MathF.Abs( vehicle.Speed ) < 60 )
		{
			GetOut( seat );
			return;
		}
		if ( _enemy.IsValid() && _nextWobble )
		{
			_nextWobble = 0.5f;
			_wobble = Vector3.Random;
		}
		Vector3? aim = null;
		bool hard = false;
		if ( _enemy.IsValid() && (_sees || _sinceSeen < 2) )
		{
			hard = Vehicle.SeatOf( _enemy ) is { } theirs && Vehicle.Hides( theirs );
			var at = hard ? Vehicle.SeatOf( _enemy ).Vehicle.WorldPosition + Vector3.Up * 55 : _sees ? ChestOf( _enemy ) : _seenAt + Vector3.Up * 40;
			aim = at + _wobble * ErrorAt( at.Distance( EyesAt ) );
		}
		else if ( seat.Kind == SeatKind.Driver && kind.MainGun is not null && Match.IsRunning ) aim = Match.Current.TargetFor( this );
		var ahead = vehicle.WorldPosition + vehicle.WorldRotation.Forward * 3000 + Vector3.Up * 80;
		if ( seat.Kind == SeatKind.Gunner )
		{
			vehicle.Take( seat.Number, default, aim ?? ahead, aim is not null && _sees && !hard && _sinceFound > Reaction && vehicle.IsOnTarget( SeatKind.Gunner, aim.Value, 5 ), false );
			return;
		}
		if ( seat.Kind != SeatKind.Driver ) return;
		var move = Steer( vehicle, kind, aim );
		bool ready = aim is { } spot && _sinceFound > Reaction && spot.Distance( vehicle.WorldPosition ) > 260;
		vehicle.Take( seat.Number, move, aim ?? ahead, ready && kind.MainGun is not null && vehicle.IsOnTarget( SeatKind.Driver, aim.Value, 2.5f ), ready && kind.SideGun is not null && _sees && !hard && vehicle.IsOnTarget( SeatKind.Driver, aim.Value, 4 ) );
	}

	/// <summary>Follow the way that people would take, as wide as that allows.</summary>
	Vector2 Steer( Vehicle vehicle, VehicleKind kind, Vector3? aim )
	{
		if ( MathF.Abs( vehicle.Speed ) > 25 ) _sinceMoved = 0;
		float off = 0;
		// Guns that don't turn need the whole tank to
		if ( aim is { } target && kind.MainGun is not null )
		{
			off = MathX.DeltaDegrees( vehicle.WorldRotation.Yaw(), (target - vehicle.WorldPosition).EulerAngles.yaw );
			_sinceMoved = 0;
			if ( kind.File.TurretLeft <= 0 && MathF.Abs( off ) > 0.6f ) return new( 0, Math.Clamp( off / 12, -1, 1 ) );
			if ( target.Distance( vehicle.WorldPosition ) < FarTarget * 2.5f || kind.File.TurretLeft <= 0 ) return default;
		}
		if ( !_backs ) return new( -1, _corner % 2 == 0 ? 0.7f : -0.7f );
		if ( _sinceMoved > 2.5f && _route.Length > 0 )
		{
			_stuckTimes++;
			(_backs, _sinceMoved, _nextRoute) = (1.6f, 0, 1.6f);
			_route = [];
			_target = null;
			return new( -1, 0 );
		}
		if ( _target is not { } goal || vehicle.WorldPosition.WithZ( 0 ).Distance( goal.WithZ( 0 ) ) < StopReach * 1.5f || _corner >= _route.Length )
		{
			if ( !_nextRoute ) return default;
			_nextRoute = 1.5f;
			if ( Match.Current?.PlaceToGo( this ) is not { } place ) return default;
			var path = Scene.NavMesh.CalculatePath( new() { Start = vehicle.WorldPosition, Target = place } );
			_route = path.IsValid ? path.Points.Select( x => x.Position ).ToArray() : [];
			(_target, _corner, _sinceMoved) = (_route.Length > 0 ? _route[^1] : null, 0, 0);
			// Close enough to do the rest on foot
			if ( _route.Length > 0 && _route[^1].Distance( vehicle.WorldPosition ) < 500 ) _leave = MathF.Min( _leave, 2 );
			return default;
		}
		while ( _corner < _route.Length && vehicle.WorldPosition.WithZ( 0 ).Distance( _route[_corner].WithZ( 0 ) ) < StopReach ) _corner++;
		if ( _corner >= _route.Length ) return default;
		off = MathX.DeltaDegrees( vehicle.WorldRotation.Yaw(), (_route[_corner] - vehicle.WorldPosition).EulerAngles.yaw );
		float turn = Math.Clamp( off / 25, -1, 1 );
		if ( kind.IsTank ) return new( MathF.Abs( off ) > TurnFirst ? 0 : 1 - MathF.Abs( off ) / TurnFirst * 0.6f, turn );
		return MathF.Abs( off ) > 120 ? new( -0.7f, -turn ) : new( MathF.Abs( off ) > 40 ? 0.45f : 0.85f, turn );
	}
}
