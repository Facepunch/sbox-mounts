namespace BlackOps2;

// Playing on one of the game's own maps, where everything has its place
public sealed partial class ZombiesMode
{
	/// <summary>How far someone can stand from where a door is bought, with some room for a slow connection.</summary>
	const float DoorReach = 170;
	/// <summary>Zombies come out of the ground no closer than this, at one of so many places nearby.</summary>
	const float RiserNear = 100;
	const int RiserCount = 6;

	/// <summary>The doors that are open and the things that are out of the way.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, bool> Opened { get; set; } = new();

	MapFiller _map;

	/// <summary>The map that everyone is on, once it's all there.</summary>
	MapFiller Map
	{
		get
		{
			if ( !_map.IsValid() ) _map = Scene.GetAllComponents<MapFiller>().FirstOrDefault( x => x.Layout is not null );
			return _map;
		}
	}

	bool IsMapReady => Scene.GetAllComponents<MapFiller>().All( x => x.IsReady );

	internal bool IsOpen( string barrier ) => Opened.ContainsKey( barrier );
	internal int CostOf( BarrierPlan barrier ) => Phase == RoundPhase.Off ? 0 : barrier.Cost;

	internal string WhyNot( PlayerController player, BarrierPlan barrier ) =>
		Phase == RoundPhase.Over ? "The game is over" : barrier.NeedsShock && Phase != RoundPhase.Off ? "This door needs a shock from Afterlife" : barrier.NeedsTurbine && Phase != RoundPhase.Off ? "This door needs a Turbine" : Points.GetValueOrDefault( IdOf( player ) ) < CostOf( barrier ) ? "Not enough points" : null;

	[Rpc.Host]
	internal static void Open( PlayerController player, string id )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( mode.Map?.Layout.Barriers.FirstOrDefault( x => x.Id == id ) is not { StartsOpen: false } barrier || mode.IsOpen( id ) || IsDown( player ) || mode.WhyNot( player, barrier ) is not null ) return;
		if ( !barrier.Counters.Any( x => x.Distance( player.WorldPosition ) < DoorReach ) ) return;
		if ( mode.CostOf( barrier ) is > 0 and var cost ) mode.Points[IdOf( player )] -= cost;
		mode.Opened[id] = true;
	}

	/// <summary>Close every door and bring everyone to where the game starts.</summary>
	void StartMap()
	{
		Opened.Clear();
		_breaking.Clear();
		ResetRides();
		ResetBuilds();
		ResetSecrets();
		PlaceMannequins();
		if ( Map?.Layout is not { Starts.Length: > 0 } layout ) return;
		int next = Game.Random.Int( 0, layout.Starts.Length - 1 );
		foreach ( var player in Alive( Scene ).ToArray() )
		{
			var start = layout.Starts[next++ % layout.Starts.Length];
			Move( player, start.Position + Vector3.Up );
			Face( player, start.Rotation.Yaw() );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Face( PlayerController player, float yaw )
	{
		if ( player.IsValid() && !player.IsProxy ) player.EyeAngles = new Angles( 0, yaw, 0 );
	}

	readonly record struct Arrival( int Round, float Wait );

	/// <summary>When perk machines come down, and which one comes where.</summary>
	readonly Queue<Arrival> _arrivals = new();
	readonly List<(MachineKind Kind, LandingPlan Landing)> _coming = [];
	TimeUntil? _nextArrival;

	/// <summary>Put everything where the map's makers had it.</summary>
	void PlaceOriginals( MapLayout layout )
	{
		foreach ( var (ware, at) in layout.Walls )
			if ( MachineKind.All.FirstOrDefault( x => x.Hangs && x.Ware == ware ) is { } kind ) Put( kind, at, false, true );

		// Only the walls are left without magic
		_coming.Clear();
		_arrivals.Clear();
		if ( !HasMagic ) return;
		var boxes = layout.Boxes.OrderByDescending( x => x.First ).ThenBy( _ => Game.Random.Float() ).Select( x => x.At ).ToArray();
		_boxPlaces.AddRange( boxes.Skip( 1 ) );
		if ( boxes.Length > 0 && MachineKind.All.FirstOrDefault( x => x.Surprises ) is { } box ) Put( box, boxes[0] );
		foreach ( var (id, at) in layout.Machines )
			if ( MachineKind.Find( id ) is { } machine && !layout.Builds.Any( x => x.Machine?.Id == id && !IsBuilt( x ) ) ) Put( machine, at );
		foreach ( var (ids, places) in layout.Mixed )
			foreach ( var (id, at) in ids.OrderBy( _ => Game.Random.Float() ).Zip( places ) )
				if ( MachineKind.Find( id ) is { } machine ) Put( machine, at )?.Board();
		PlanArrivals( layout );
	}

	/// <summary>The game's own times. Those who play alone get Quick Revive right away.</summary>
	void PlanArrivals( MapLayout layout )
	{
		_arrivals.Clear();
		_coming.Clear();
		_nextArrival = null;
		if ( layout.Landings.Length == 0 ) return;
		var free = layout.Landings.OrderBy( _ => Game.Random.Float() ).ToList();
		foreach ( var id in new[] { "quick_revive", "speed_cola", "double_tap", "juggernog", "pack_a_punch" } )
		{
			if ( free.FirstOrDefault( x => id != "quick_revive" || x.IsForRevive ) is not { } landing || MachineKind.Find( id ) is not { } kind ) continue;
			free.Remove( landing );
			_coming.Add( (kind, landing) );
		}
		if ( IsSolo ) _arrivals.Enqueue( new( 0, Game.Random.Float( 5, 15 ) ) );
		foreach ( var (from, to, least, most) in new[] { (3, 4, 30, 60), (6, 8, 30, 60), (10, 13, 60, 120), (15, 18, 60, 120), (20, 24, 60, 120) } )
			_arrivals.Enqueue( new( Game.Random.Int( from, to ), Game.Random.Float( least, most ) ) );
	}

	void TendArrivals()
	{
		if ( _coming.Count == 0 || _arrivals.Count == 0 || !IsPlaying || _machines.Any( x => x.IsValid() && x.GetComponent<Machine>() is { Falls: true } ) ) return;
		var next = _arrivals.Peek();
		if ( _nextArrival is not { } wait )
		{
			if ( Round >= next.Round ) _nextArrival = next.Wait;
			return;
		}
		if ( !wait ) return;
		_arrivals.Dequeue();
		_nextArrival = null;
		// The first one for those who are alone is Quick Revive, and the rest are a surprise
		int chosen = next.Round == 0 ? 0 : Game.Random.Int( 0, _coming.Count - 1 );
		Drop( chosen );
	}

	void Drop( int chosen )
	{
		var (kind, landing) = _coming[chosen];
		_coming.RemoveAt( chosen );
		// Their models aren't all as deep
		var end = landing.At;
		end.Position -= end.Rotation.Right * (kind.Perk switch { Perk.DoubleTap => 20, Perk.SpeedCola => 5, Perk.QuickRevive or Perk.Juggernog => 10, _ => 0 });
		if ( Put( kind, landing.Path.Length > 1 ? end.WithPosition( landing.Path[0] ) : end ) is not { } machine || landing.Path.Length < 2 ) return;
		machine.Fall( [.. landing.Path[..^1], end.Position], landing.Speeds );
		Announce( "zmb_perks_incoming_quad_front" );
		Announce( "zmb_perks_incoming_alarm" );
	}

	/// <summary>Bring the next machine down now, for testing.</summary>
	internal bool DropNow()
	{
		if ( _coming.Count == 0 ) return false;
		Drop( 0 );
		return true;
	}

	/// <summary>A machine came down on them.</summary>
	internal void Crush( Vector3 at, float radius )
	{
		foreach ( var hunter in _horde.ToArray() )
			if ( hunter.Zombie.IsValid() && hunter.Zombie.WorldPosition.Distance( at ) < radius ) hunter.Zombie.Perish();
	}

	/// <summary>The ways that zombies go by on this map, or null.</summary>
	internal PathNodes Nodes => Map?.Nodes;

	/// <summary>The parts of the map that zombies come from: where someone is, and next to that.</summary>
	HashSet<string> ActiveZones( PlayerController[] players )
	{
		var active = new HashSet<string>();
		if ( Map is not { Layout: { } layout } map ) return active;
		foreach ( var zone in layout.Zones )
			if ( !active.Contains( zone.Name ) && players.Any( x => zone.Place.Contains( x.WorldPosition + Vector3.Up * 20 ) ) ) active.Add( zone.Name );
		foreach ( var next in map.Neighbors.Where( x => active.Contains( x.From ) ).Select( x => x.To ).ToArray() ) active.Add( next );
		return active;
	}

	/// <summary>One of the map's own places, that has a way to someone. As in the game, any of those around will do.</summary>
	Vector3? FindRiser( PlayerController[] players )
	{
		if ( Map is not { Layout: { Risers.Length: > 0 } layout, Nodes: { } nodes } ) return null;
		var ways = players.Select( x => nodes.To( x.WorldPosition, x.GameObject ) ).Where( x => x is not null ).ToArray();
		var zones = ActiveZones( players );
		// Shut doors can leave few of them
		var open = layout.Risers.Where( x => players.Min( y => y.WorldPosition.Distance( x.At ) ) > RiserNear ).Select( x => (x.At, IsActive: x.Zone is not null && zones.Contains( x.Zone ), Cost: ways.Select( y => nodes.CostFrom( y, x.At ) ).DefaultIfEmpty( float.PositiveInfinity ).Min()) )
			.Where( x => float.IsFinite( x.Cost ) && Scene.NavMesh.GetClosestPoint( x.At, 60 ) is not null ).ToArray();
		// Those around in any order, and then the nearest of the others
		foreach ( var place in open.Where( x => x.IsActive ).OrderBy( _ => Game.Random.Float() ).Concat( open.Where( x => !x.IsActive ).OrderBy( x => x.Cost ).Take( RiserCount ).OrderBy( _ => Game.Random.Float() ) ) )
			// Some are only near a way that's behind a wall or a shut door
			if ( Scene.NavMesh.GetClosestPoint( place.At, 60 ) is { } feet && ways.Any( x => nodes.Choose( x, feet, 0, out bool _ ) >= 0 ) ) return feet;
		return null;
	}
}
