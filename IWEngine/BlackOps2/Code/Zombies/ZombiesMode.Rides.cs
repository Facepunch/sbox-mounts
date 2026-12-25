namespace BlackOps2;

enum RidePhase { Waits, Warns, Moves, Cools }

/// <summary>What something that takes players along is doing.</summary>
/// <param name="Since">When it began, by the clock that everyone shares.</param>
struct RideState
{
	internal int Stop { get; init; }
	internal RidePhase Phase { get; init; }
	internal float Since { get; init; }

	// Only the engine's own types can be sent to other players
	internal Vector3 Packed => new( Stop, (int)Phase, Since );
	internal static RideState From( Vector3 packed ) => new() { Stop = (int)packed.x, Phase = (RidePhase)(int)packed.y, Since = packed.z };
}

// Lifts, a cable car, a bus and a tank, on the host
public sealed partial class ZombiesMode
{
	const float LiftBang = 5, LiftPatience = 5, PodPatience = 3, PodShake = 2.6f, PodRest = 12, GondolaRest = 10;
	const float BusGrace = 10, BusNear = 512, BusPatience = 20, TankLeastRest = 2, TankMostRest = 120, RideReach = 190;

	[Sync( SyncFlags.FromHost )] NetDictionary<string, Vector3> Rides { get; set; } = new();

	sealed class RideWatch
	{
		public TimeUntil Leaves, Early;
		public bool HasTime, HasPassengers;
		public float Used;
	}

	readonly Dictionary<string, RideWatch> _rides = [];
	int _rideStart;

	internal RideState StateOf( RidePlan plan ) => Rides.TryGetValue( plan.Id, out var packed ) && RideState.From( packed ) is var state && state.Stop < plan.Legs.Length ? state : new() { Stop = plan.Firsts[0] };
	internal int CostOf( RideCounter counter ) => Phase == RoundPhase.Off ? 0 : counter.Cost;
	internal string WhyNot( PlayerController player, RideCounter counter ) =>
		Phase == RoundPhase.Over ? "The game is over" : counter.Title.Contains( "gondola" ) && !IsRidePowered || counter.Title.StartsWith( "ride to the" ) && !IsRidePowered ? "The gondola needs a shock from Afterlife" : Points.GetValueOrDefault( IdOf( player ) ) < CostOf( counter ) ? "Not enough points" : null;

	/// <summary>The machine that's in a lift, by its name here.</summary>
	internal string MachineOn( Ride ride ) => Scene.GetAllComponents<Machine>().Where( x => x.WorldPosition.Distance( ride.WorldPosition ) < 60 ).Select( x => x.KindId ).FirstOrDefault();

	/// <summary>Lifts need power, but not the one with Quick Revive for those who play alone.</summary>
	internal bool IsLiftOn( Ride ride ) => Phase == RoundPhase.Off || HasMainPower || IsSolo && MachineOn( ride ) == "quick_revive";

	void ResetRides()
	{
		Rides.Clear();
		_rides.Clear();
		Seats.Clear();
		_rideStart = Game.Random.Int( 0, 1 );
		foreach ( var plan in Map?.Layout.Rides ?? [] ) Rides[plan.Id] = new RideState { Stop = plan.Firsts[_rideStart % plan.Firsts.Length], Since = Time.Now }.Packed;
	}

	[Rpc.Host]
	internal static void StartRide( PlayerController player, string id )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( mode.Scene.GetAllComponents<Ride>().FirstOrDefault( x => x.Plan?.Id == id ) is not { } ride || IsDown( player ) || IsGhost( player ) ) return;
		if ( ride.Plan.Kind == RideKind.Plane && !ride.IsMoving && ride.Plan.Counters[0].At.Distance( player.WorldPosition ) < RideReach )
		{
			mode.Board( player, ride );
			return;
		}
		if ( ride.State.Phase != RidePhase.Waits ) return;
		if ( ride.CounterOf( player ) is not { } counter || ride.WhereIs( counter ).Distance( player.WorldPosition ) > RideReach || mode.WhyNot( player, counter ) is not null ) return;
		if ( mode.CostOf( counter ) is > 0 and var cost ) mode.Points[IdOf( player )] -= cost;
		mode.Set( ride, RidePhase.Moves );
	}

	void Set( Ride ride, RidePhase phase, int? stop = null )
	{
		Rides[ride.Plan.Id] = new RideState { Stop = stop ?? StateOf( ride.Plan ).Stop, Phase = phase, Since = Time.Now }.Packed;
		if ( _rides.TryGetValue( ride.Plan.Id, out var watch ) ) watch.HasTime = watch.HasPassengers = false;
	}

	void TendRides( PlayerController[] players )
	{
		foreach ( var ride in Scene.GetAllComponents<Ride>() )
		{
			if ( ride.Plan is not { } plan ) continue;
			if ( !_rides.TryGetValue( plan.Id, out var watch ) ) _rides[plan.Id] = watch = new();
			var state = StateOf( plan );
			float since = Time.Now - state.Since;
			if ( state.Phase == RidePhase.Moves )
			{
				RunOver( ride, players );
				if ( plan.Kind == RideKind.Tank ) watch.Used += EventStep * players.Count( x => ride.Has( x.WorldPosition ) );
				if ( since < plan.Legs[state.Stop].Length ) continue;
				if ( plan.Kind == RideKind.Plane )
				{
					if ( state.Stop == 0 ) Set( ride, RidePhase.Moves, 1 );
					else Land( ride );
					continue;
				}
				Set( ride, plan.Kind is RideKind.Gondola or RideKind.Tank ? RidePhase.Cools : RidePhase.Waits, plan.Legs[state.Stop].To );
				continue;
			}
			if ( state.Phase == RidePhase.Cools )
			{
				if ( since < (plan.Kind == RideKind.Tank ? Math.Clamp( watch.Used, TankLeastRest, TankMostRest ) : GondolaRest) ) continue;
				watch.Used = 0;
				Set( ride, RidePhase.Waits );
				continue;
			}
			if ( !IsPlaying ) continue;
			int inside = players.Count( x => ride.Has( x.WorldPosition ) );
			switch ( plan.Kind )
			{
				case RideKind.Lift: TendLift( ride, watch, state.Phase, since, inside ); break;
				case RideKind.Pod: TendPod( ride, watch, state, since, inside, players.Length ); break;
				case RideKind.Plane: TendPlane( ride, state, since, players ); break;
				case RideKind.Bus: TendBus( ride, watch, state, since, inside, players ); break;
			}
		}
	}

	void TendLift( Ride ride, RideWatch watch, RidePhase phase, float since, int inside )
	{
		if ( !IsLiftOn( ride ) ) return;
		if ( phase == RidePhase.Warns )
		{
			if ( watch.Leaves ) Set( ride, RidePhase.Moves );
			return;
		}
		if ( !watch.HasTime )
		{
			watch.HasTime = true;
			watch.Leaves = MachineOn( ride ) == "quick_revive" ? Game.Random.Float( 15, 25 ) : Game.Random.Float( 5, 20 );
		}
		// It doesn't wait when someone is in it already
		if ( inside > 0 != watch.HasPassengers )
		{
			watch.HasPassengers = inside > 0;
			watch.Early = LiftPatience;
		}
		if ( !watch.Leaves && !(watch.HasPassengers && watch.Early) ) return;
		Set( ride, RidePhase.Warns );
		watch.Leaves = Game.Random.Float( 1, 3 ) + LiftBang;
	}

	void TendPod( Ride ride, RideWatch watch, RideState state, float since, int inside, int everyone )
	{
		if ( state.Phase == RidePhase.Warns )
		{
			if ( since > (state.Stop == 0 ? PodShake : 0.5f) ) Set( ride, RidePhase.Moves );
			return;
		}
		// Everyone has to get in for it to fall, and out for it to go back up
		bool ready = state.Stop == 0 ? inside > 0 && inside == everyone : inside == 0;
		if ( ready != watch.HasPassengers )
		{
			watch.HasPassengers = ready;
			watch.Early = state.Stop == 0 ? PodPatience : PodRest;
		}
		if ( ready && watch.Early ) Set( ride, RidePhase.Warns );
	}

	void TendBus( Ride ride, RideWatch watch, RideState state, float since, int inside, PlayerController[] players )
	{
		if ( state.Phase == RidePhase.Warns )
		{
			if ( since > BusGrace ) Set( ride, RidePhase.Moves );
			return;
		}
		// It drives up to the station when a game starts
		if ( state.Stop == 0 )
		{
			Set( ride, RidePhase.Moves );
			return;
		}
		if ( !watch.HasTime )
		{
			watch.HasTime = true;
			watch.Leaves = Game.Random.Float( 40, 180 );
		}
		bool ready = inside > 0 && inside == players.Count( x => x.WorldPosition.Distance( ride.WorldPosition ) < BusNear );
		if ( ready != watch.HasPassengers )
		{
			watch.HasPassengers = ready;
			watch.Early = MathF.Max( 5, BusPatience - since );
		}
		if ( watch.Leaves || ready && watch.Early ) Set( ride, RidePhase.Warns );
	}

	/// <summary>Whoever is in its way.</summary>
	void RunOver( Ride ride, PlayerController[] players )
	{
		if ( ride.Plan.Kind == RideKind.Plane ) return;
		foreach ( var hunter in _horde.ToArray() )
			if ( hunter.Zombie.IsValid() && ride.Hits( hunter.Zombie.WorldPosition ) ) hunter.Zombie.Perish();
		if ( ride.Plan.Kind is not (RideKind.Lift or RideKind.Tank) ) return;
		foreach ( var player in players.Where( x => x.IsOnGround && !IsDown( x ) && ride.Hits( x.WorldPosition ) ) )
			((Component.IDamageable)player.GetComponent<Component.IDamageable>())?.OnDamage( new DamageInfo { Damage = 10000, Position = player.WorldPosition } );
	}
}
