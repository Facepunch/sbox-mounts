namespace IWEngine.WorldAtWar;

// Doors, windows, power and shops: the host has the last word on all of them
public sealed partial class ZombiesMode
{
	/// <summary>How far someone can stand from where something is bought, with some room for a slow connection.</summary>
	const float ShopReach = 170;
	/// <summary>What a board pays, and the most that someone can earn with them in a round: this much for every round so far, up to a limit.</summary>
	const int BoardPoints = 10, BoardPointsPerRound = 50, MostBoardPoints = 500;
	const float BoardTime = 1, BoardSlack = 0.15f;
	/// <summary>So many windows have to be broken for a Carpenter to be worth it.</summary>
	const int CarpenterWindows = 5;

	/// <summary>The doors that are open, and guns on the wall that someone has bought.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, bool> Opened { get; set; } = new();
	/// <summary>The boards that are still there, for windows that have lost any.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, int> Boards { get; set; } = new();
	/// <summary>Someone has thrown the switch.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsPowered { get; private set; }

	/// <summary>What everyone has earned with boards in this round.</summary>
	readonly Dictionary<Guid, int> _boardPay = [];
	readonly Dictionary<Guid, TimeSince> _sinceBoard = [];
	MapFiller _map;

	/// <summary>The map that everyone is on, once it's all there.</summary>
	MapFiller Map
	{
		get
		{
			if ( !_map.IsValid() || _map.Layout is null ) _map = Scene.GetAllComponents<MapFiller>().FirstOrDefault( x => x.Layout is not null );
			return _map;
		}
	}

	/// <summary>Where the loudspeakers of the map are.</summary>
	internal static Vector3[] Speakers => Current?.Map?.Layout?.Speakers ?? [];
	bool IsMapReady => Scene.GetAllComponents<MapFiller>().All( x => x.IsFilled );
	/// <summary>The ways that zombies go by on this map, or null.</summary>
	internal PathNodes Nodes => Map?.Nodes;
	/// <summary>Maps without a switch always have power.</summary>
	internal bool HasPower => IsPowered || Map is { Layout.Power: null };

	internal bool IsOpen( string id ) => Opened.ContainsKey( id );

	internal bool Open( string id )
	{
		if ( !IsOpen( id ) ) Opened[id] = true;
		return true;
	}

	internal bool TurnOn()
	{
		if ( IsPowered ) return false;
		IsPowered = true;
		Announce( "perks_power_on" );
		Announce( "turn_on" );
		if ( Map?.Layout is not { Speakers.Length: > 0 } ) return true;
		Announce( "power_up_2d" );
		TellAll( "pa_power_on", 0 );
		return true;
	}

	/// <summary>Let the map's loudspeakers say something, after a buzz.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellAll( string sound, float delay ) => _ = Speak( sound, delay );

	static async Task Speak( string sound, float delay )
	{
		const float Buzz = 1.2f;
		await GameTask.DelaySeconds( delay );
		foreach ( var place in Current?.Map?.Layout?.Speakers ?? [] ) Mount?.Sounds?.PlayAt( "pa_buzz", place );
		await GameTask.DelaySeconds( Buzz );
		foreach ( var place in Current?.Map?.Layout?.Speakers ?? [] ) Mount?.Sounds?.PlayAt( sound, place );
	}

	void ResetMap()
	{
		Opened.Clear();
		Boards.Clear();
		IsPowered = false;
		ResetBox();
		ResetPads();
		ResetVoices();
		Traps.Clear();
		ResetZip();
		ResetSecrets();
	}

	/// <summary>Bring everyone to where the game starts.</summary>
	void GoToStart()
	{
		var starts = StartPoint.Mix( StartPoint.For( Scene, GameMount.Id, Team.None, false ), Map?.Layout?.Starts ?? [] );
		if ( starts.Length == 0 ) return;
		int next = Game.Random.Int( 0, starts.Length - 1 );
		foreach ( var player in Alive( Scene ).ToArray() )
		{
			var start = starts[next++ % starts.Length];
			Move( player, start.Position + Vector3.Up, start.Rotation.Yaw() );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Move( PlayerController player, Vector3 place, float? yaw )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.WorldPosition = place;
		player.GameObject.Transform.ClearInterpolation();
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		if ( yaw is { } turn ) player.EyeAngles = new Angles( 0, turn, 0 );
	}

	/// <summary>What something costs here and now. Everything is free without rounds.</summary>
	internal int CostNow( int cost ) => Phase == RoundPhase.Off ? 0 : cost;

	string WhyNot( PlayerController player, int cost, string problem ) => problem ?? (Phase == RoundPhase.Over ? "The game is over" : Points.GetValueOrDefault( IdOf( player ) ) < CostNow( cost ) ? NoMoney : null);
	const string NoMoney = "Not enough points";

	/// <summary>Buy or use something, from the computer of whoever does.</summary>
	void Ask( PlayerController me, IShop shop )
	{
		if ( shop.Offer( me ) is not { } offer ) return;
		if ( WhyNot( me, offer.Cost, offer.Problem ) is not { } problem )
		{
			Trade( me, shop.Id );
			return;
		}
		if ( problem == NoMoney ) Miss( me, shop.Id );
		Mount?.Sounds?.PlayFlat( Mount.Sounds.FirstOf( "no_cha_ching", "deny" ) );
	}

	[Rpc.Host]
	static void Trade( PlayerController player, string id )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller || IsDown( player ) ) return;
		if ( mode.Scene.GetAllComponents<IShop>().FirstOrDefault( x => x.Id == id ) is not { } shop || shop.Offer( player ) is not { } offer || mode.WhyNot( player, offer.Cost, offer.Problem ) is not null ) return;
		if ( !shop.Counters.Any( x => x.Distance( player.WorldPosition ) < ShopReach ) || !shop.Sell( player ) ) return;
		if ( mode.CostNow( offer.Cost ) is not (> 0 and var cost) ) return;
		mode.Points[IdOf( player )] -= cost;
		AnnounceAt( "cha_ching", player.WorldPosition + Vector3.Up * 40 );
	}

	internal int BoardsOf( string window ) => Boards.TryGetValue( window, out int left ) ? left : int.MaxValue;

	/// <summary>A board comes off, on the host.</summary>
	internal void Tear( BarredWindow window, int board ) => Boards[window.Plan.Id] = BoardsOf( window.Plan.Id ) & window.Whole & ~(1 << board);

	static float BoardTimeOf( PlayerController player ) => BoardTime * (Has( player, Perk.SpeedCola ) ? 0.5f : 1);

	/// <summary>Put a board back.</summary>
	internal bool Rebuild( PlayerController player, BarredWindow window )
	{
		var (who, id) = (IdOf( player ), window.Plan.Id);
		if ( _sinceBoard.TryGetValue( who, out var since ) && since < BoardTimeOf( player ) - BoardSlack ) return false;
		_sinceBoard[who] = 0;
		int left = BoardsOf( id ) & window.Whole;
		var gone = Enumerable.Range( 0, window.Plan.Boards.Length ).Where( x => (left & 1 << x) == 0 ).ToArray();
		if ( gone.Length == 0 ) return false;
		Boards[id] = left | 1 << Game.Random.FromArray( gone );
		if ( !IsPlaying || _boardPay.GetValueOrDefault( who ) >= Math.Min( MostBoardPoints, BoardPointsPerRound * Round ) ) return true;
		_boardPay[who] = _boardPay.GetValueOrDefault( who ) + BoardPoints;
		Pay( player, BoardPoints );
		AnnounceAt( "cha_ching", player.WorldPosition + Vector3.Up * 40 );
		return true;
	}

	int BrokenWindows => Scene.GetAllComponents<BarredWindow>().Count( x => x.Plan is not null && !x.IsWhole );
}
