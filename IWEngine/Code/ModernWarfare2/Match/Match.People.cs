namespace IWEngine.ModernWarfare2;

// What everyone wants: a side, a soldier and a class. Kept on the computer of whoever wants it
public sealed partial class Match
{
	[ConVar( "mw2.my_team", ConVarFlags.Saved, Help = "The side you want to be on: 0 for the one that needs you, 1 for the Rangers, Task Force 141 or the SEALs and 2 for the Spetsnaz, OpFor or the Militia." )]
	public static int MyTeam { get; set; }
	[ConVar( "mw2.my_soldier", ConVarFlags.Saved, Help = "The sort of soldier you want to be, by its place in the lobby's list. 0 is whoever fights on the map." )]
	public static int MyLook { get; set; }

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> TeamWishes { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> LookWishes { get; set; } = new();
	/// <summary>The class of everyone as text, see <see cref="Kit.Text"/>.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> KitWishes { get; set; } = new();
	RealTimeUntil _nextTell;

	/// <summary>Every set of soldiers, with one for each thing they can be good at.</summary>
	static SoldierKind[][] Sorts => (Mount?.Soldiers ?? []).GroupBy( x => x.Set ).Select( x => x.ToArray() ).ToArray();
	static SoldierKind[] SortOf( int wish ) => wish > 0 ? Sorts.ElementAtOrDefault( wish - 1 ) : null;
	static string TitleOf( SoldierKind[] sort ) => sort is null ? "Like the Map" : sort[0].SetTitle;

	/// <summary>Let the host know what this player wants, whenever that isn't what it thinks.</summary>
	void TellWishes()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !_nextTell ) return;
		_nextTell = 0.25f;
		if ( Mount is not { IsMounted: true } ) return;
		var (kit, level) = (MyKit.Text, Career.Level);
		if ( TeamWishes.GetValueOrDefault( MyId ) != MyTeam || LookWishes.GetValueOrDefault( MyId ) != MyLook || Cards.GetValueOrDefault( MyId ) != MyCard || KitWishes.GetValueOrDefault( MyId ) != kit || Levels.GetValueOrDefault( MyId ) != level ) Wish( MyTeam, MyLook, kit, level, MyCard );
	}

	[Rpc.Host]
	static void Wish( int team, int look, string kit, int level, string card )
	{
		if ( Current is not { } match ) return;
		var id = Rpc.Caller?.Id ?? MyId;
		team = Math.Clamp( team, 0, 2 );
		bool moves = match.TeamWishes.GetValueOrDefault( id ) != team && team != 0 && (int)match.TeamOf( id ) != team, changes = match.LookWishes.GetValueOrDefault( id ) != look;
		(match.TeamWishes[id], match.LookWishes[id], match.KitWishes[id], match.Cards[id], match.Levels[id]) = (team, look, kit, card?.Length < 100 ? card : null, Math.Clamp( level, 1, Math.Max( 1, Ranks.Most ) ));
		if ( match.Phase != MatchPhase.Play || !match.Teams.ContainsKey( id ) || !moves && !changes ) return;
		// They start over on their new side, without anyone having killed them
		match.Enlist( id, moves ? (Team)team : match.TeamOf( id ) );
		if ( moves && match._entries.TryGetValue( id, out var entry ) ) entry.Body = null;
	}

	static string[] TeamTitles => ["Auto-Assign", "Rangers / Task Force", "Spetsnaz / OpFor"];

	/// <summary>The class that someone wants to start as.</summary>
	Kit KitOf( Guid id ) => KitWishes.GetValueOrDefault( id ) is { } text ? Kit.Read( text ) : Kit.Standard( 0 );
	GunKind MainGunOf( Guid id ) => Mount?.GetGun( KitOf( id ).MainGun );
}
