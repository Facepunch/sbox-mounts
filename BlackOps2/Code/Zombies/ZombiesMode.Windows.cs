namespace BlackOps2;

// The boards in front of windows
public sealed partial class ZombiesMode
{
	internal const int BoardCount = 6, AllBoards = (1 << BoardCount) - 1;
	/// <summary>What a board pays, and the most that someone can earn with them in a round: this much for every round so far, up to a limit.</summary>
	const int BoardPoints = 10, BoardPointsPerRound = 50, MostBoardPoints = 500, CarpenterPoints = 200;
	/// <summary>How long a board takes, with some room for a slow connection.</summary>
	const float BoardTime = 1.1f, BoardSlack = 0.15f, BoardReach = 110;
	/// <summary>So many windows have to be broken for a Carpenter to be worth it.</summary>
	const int CarpenterWindows = 5;

	/// <summary>The boards that are still there, for windows that have lost any.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, int> Boards { get; set; } = new();
	/// <summary>What everyone has earned with boards in this round.</summary>
	readonly Dictionary<Guid, int> _boardPay = [];
	readonly Dictionary<Guid, TimeSince> _sinceBoard = [];
	RealTimeUntil _nextBoard;

	internal int BoardsOf( string window ) => Boards.TryGetValue( window, out int left ) ? left : AllBoards;

	/// <summary>A board comes off, on the host.</summary>
	internal void Tear( BarredWindow window, int board ) => Boards[window.Plan.Id] = BoardsOf( window.Plan.Id ) & ~(1 << board);

	static float BoardTimeOf( PlayerController player ) => BoardTime * (Has( player, Perk.SpeedCola ) ? 0.5f : 1);

	/// <summary>Put boards back for as long as the key is held.</summary>
	/// <returns>Whether the key is taken.</returns>
	bool ReadBoards( PlayerController me )
	{
		if ( !(Input.Down( UseKey ) && Restricts || Input.Down( "use" )) || ShopOf( me ) is not BarredWindow window || ((IShop)window).Offer( me ) is null ) return false;
		if ( _nextBoard )
		{
			_nextBoard = BoardTimeOf( me );
			Rebuild( me, window.Plan.Id );
		}
		return true;
	}

	[Rpc.Host]
	static void Rebuild( PlayerController player, string id )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( IsDown( player ) || mode.Scene.GetAllComponents<BarredWindow>().FirstOrDefault( x => x.Plan?.Id == id ) is not { IsWhole: false, IsBusy: false } window || window.Plan.Counter.Distance( player.WorldPosition ) > BoardReach ) return;
		var who = IdOf( player );
		if ( mode._sinceBoard.TryGetValue( who, out var since ) && since < BoardTimeOf( player ) - BoardSlack ) return;
		mode._sinceBoard[who] = 0;
		int left = mode.BoardsOf( id );
		var gone = Enumerable.Range( 0, BoardCount ).Where( x => (left & 1 << x) == 0 ).ToArray();
		mode.Boards[id] = left | 1 << Game.Random.FromArray( gone );
		if ( !mode.IsPlaying || mode._boardPay.GetValueOrDefault( who ) >= Math.Min( MostBoardPoints, BoardPointsPerRound * mode.Round ) ) return;
		mode._boardPay[who] = mode._boardPay.GetValueOrDefault( who ) + BoardPoints;
		mode.Pay( player, BoardPoints );
	}

	int BrokenWindows => Boards.Count( x => x.Value != AllBoards );

	/// <summary>Every board back at once, except where someone is climbing in.</summary>
	void RebuildAll()
	{
		foreach ( var window in Scene.GetAllComponents<BarredWindow>().Where( x => x.Plan is not null && !x.IsBusy ).ToArray() ) Boards.Remove( window.Plan.Id );
	}

	void TearAll()
	{
		foreach ( var window in Scene.GetAllComponents<BarredWindow>().Where( x => x.Plan is not null ) ) Boards[window.Plan.Id] = 0;
	}
}
