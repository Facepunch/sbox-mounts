namespace IWEngine.CallOfDuty;

// What everyone wants: a side, a soldier and a gun. Kept on the computer of whoever wants it
public sealed partial class Match
{
	[ConVar( "cod.my_team", ConVarFlags.Saved, Help = "The side you want to be on: 0 for the one that needs you, 1 for the Allies and 2 for the Axis." )]
	public static int MyTeam { get; set; }
	[ConVar( "cod.my_soldier", ConVarFlags.Saved, Help = "The sort of soldier you want to be, by its place in the lobby's list. 0 is whoever fights on the map." )]
	public static int MyLook { get; set; }
	[ConVar( "cod.my_gun", ConVarFlags.Saved, Help = "The gun you want to start with, by its place in the list of your side." )]
	public static int MyGun { get; set; }

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> TeamWishes { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> LookWishes { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> GunWishes { get; set; } = new();
	RealTimeUntil _nextTell;

	/// <summary>Every sort of soldier, each with several faces.</summary>
	static SoldierKind[][] Sorts => (Mount?.Soldiers ?? []).GroupBy( x => (x.Nation, x.Type, x.IsWinter) ).Select( x => x.ToArray() ).ToArray();
	static SoldierKind[] SortOf( int wish ) => wish > 0 ? Sorts.ElementAtOrDefault( wish - 1 ) : null;
	static string TitleOf( SoldierKind[] sort ) => sort is null ? "Like the Map" : sort[0].SortTitle;

	/// <summary>Let the host know what this player wants, whenever that isn't what it thinks.</summary>
	void TellWishes()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !_nextTell ) return;
		_nextTell = 0.25f;
		if ( TeamWishes.GetValueOrDefault( MyId ) != MyTeam || LookWishes.GetValueOrDefault( MyId ) != MyLook || GunWishes.GetValueOrDefault( MyId ) != MyGun ) Wish( MyTeam, MyLook, MyGun );
	}

	[Rpc.Host]
	static void Wish( int team, int look, int gun )
	{
		if ( Current is not { } match ) return;
		var id = Rpc.Caller?.Id ?? MyId;
		team = Math.Clamp( team, 0, 2 );
		bool moves = match.TeamWishes.GetValueOrDefault( id ) != team && team != 0 && (int)match.TeamOf( id ) != team, changes = match.LookWishes.GetValueOrDefault( id ) != look;
		(match.TeamWishes[id], match.LookWishes[id], match.GunWishes[id]) = (team, look, gun);
		if ( match.Phase != MatchPhase.Play || !match.Teams.ContainsKey( id ) || !moves && !changes ) return;
		// They start over on their new side, without anyone having killed them
		match.Enlist( id, moves ? (Team)team : match.TeamOf( id ) );
		if ( moves && match._entries.TryGetValue( id, out var entry ) ) entry.Body = null;
	}

	static string[] TeamTitles => ["Auto-Assign", "Allies", "Axis"];

	/// <summary>What a choice of gun means for each side of a map.</summary>
	static string GunTitle( int choice, bool newer, params string[] nations ) => string.Join( " / ", nations.Select( x => GunKind.ChoicesOf( x, newer ) ).Select( x => Mount?.GetGun( x[Math.Clamp( choice, 0, x.Length - 1 )] )?.Title ) );
}
