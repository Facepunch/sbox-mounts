namespace BlackOps2;

// The way off the island, and what's at the end of it
public sealed partial class ZombiesMode
{
	/// <summary>How long the plane waits for the others, and for nobody else.</summary>
	const float SeatTime = 10, LeastSeatTime = 2;
	/// <summary>Zombies further away than this stay behind.</summary>
	const float LeftBehind = 3000;

	/// <summary>Who sits where on the plane.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Seats { get; set; } = new();

	internal static bool IsAboard( PlayerController player ) => player.IsValid() && Current is { Seats.Count: > 0 } mode && mode.Seats.ContainsKey( IdOf( player ) );
	internal int? SeatOf( PlayerController player ) => Seats.TryGetValue( IdOf( player ), out int seat ) ? seat : null;
	bool IsFuelled => Builds.FirstOrDefault( x => x.Id == BuildKind.Fuel ) is not { } fuel || IsBuilt( fuel );
	/// <summary>Whether it's put together and has fuel.</summary>
	internal bool CanFly => IsPlaying && IsThere( BuildKind.Plane ) && IsFuelled;
	internal bool IsPlaneAway => Map?.Layout.Rides.FirstOrDefault( x => x.Kind == RideKind.Plane ) is { } plan && StateOf( plan ).Phase == RidePhase.Moves;

	void Board( PlayerController player, Ride ride )
	{
		if ( !CanFly || IsAboard( player ) || IsGhost( player ) ) return;
		int seat = Enumerable.Range( 0, ride.Seats.Length ).FirstOrDefault( x => Seats.All( y => y.Value != x ), -1 );
		if ( seat < 0 ) return;
		Seats[IdOf( player )] = seat;
		HearAt( "zmb_buildable_pickup_complete", player.WorldPosition );
		if ( ride.State.Phase == RidePhase.Waits ) Set( ride, RidePhase.Warns );
	}

	void TendPlane( Ride ride, RideState state, float since, PlayerController[] players )
	{
		foreach ( var id in Seats.Keys.Where( x => Find( x ) is null ).ToArray() ) Seats.Remove( id );
		if ( state.Phase != RidePhase.Warns ) return;
		if ( Seats.Count == 0 ) Set( ride, RidePhase.Waits );
		else if ( since > SeatTime || since > LeastSeatTime && players.All( x => IsAboard( x ) || IsDown( x ) || IsGhost( x ) ) ) Set( ride, RidePhase.Moves );
	}

	/// <summary>It comes down on the bridge, and nothing is left of it.</summary>
	void Land( Ride ride )
	{
		Set( ride, RidePhase.Waits, 0 );
		if ( Builds.FirstOrDefault( x => x.Id == BuildKind.Fuel ) is { } fuel )
			foreach ( var part in fuel.Parts ) Lay( fuel.KeyOf( part ), new PartState { Spot = 0 } );
		ReachBridge( Seats.Keys.Select( Find ).Where( x => x.IsValid() ).ToArray() );
		Seats.Clear();
	}

	void ReachBridge( PlayerController[] players )
	{
		if ( Map?.Layout.Wakes is not { Length: > 0 } wakes ) return;
		for ( int i = 0; i < players.Length; i++ )
		{
			var place = wakes[i % wakes.Length];
			HealthOf( players[i] ).Safe = SafeTime;
			players[i].WorldPosition = place.Position + Vector3.Up;
			Move( players[i], place.Position + Vector3.Up );
			Face( players[i], place.Rotation.Yaw() );
			ShowCrash( players[i] );
		}
		ReleaseFar();
	}

	/// <summary>Zombies that everyone has flown away from get another chance right away.</summary>
	void ReleaseFar()
	{
		var players = Alive( Scene ).ToArray();
		foreach ( var hunter in _horde.ToArray() )
		{
			if ( !hunter.Zombie.IsValid() || players.Any( x => x.WorldPosition.Distance( hunter.Zombie.WorldPosition ) < LeftBehind ) ) continue;
			hunter.Zombie.GameObject.Destroy();
			_horde.Remove( hunter );
			_left++;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowCrash( PlayerController player )
	{
		if ( Current is not { } mode || mode.Me != player ) return;
		mode.Fade( Color.Black, 1.8f, 1.5f );
		Mount?.Sounds?.PlayFlat( "zmb_plane_explode" );
	}

	/// <summary>Go there without a plane, for testing.</summary>
	internal void GoToBridge( PlayerController me ) => ReachBridge( [me] );
	internal bool HasBridge => Map?.Layout.Wakes.Length > 0;
}
