namespace IWEngine.WorldAtWar;

// Who everyone is
public sealed partial class ZombiesMode
{
	/// <summary>Who everyone wants to be. Those who leave it to the game aren't here.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Characters { get; set; } = new();

	RealTimeUntil _nextTell;

	/// <summary>Let the host know who this player wants to be, whenever that isn't what it thinks.</summary>
	void TellCharacter()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !_nextTell ) return;
		_nextTell = 0.25f;
		if ( (Survivor)Characters.GetValueOrDefault( MyId ) != SurvivorSystem.MyCharacter ) BeCharacter( (int)SurvivorSystem.MyCharacter );
	}

	[Rpc.Host]
	static void BeCharacter( int who )
	{
		if ( Current is not { } mode || !Enum.IsDefined( (Survivor)who ) ) return;
		mode.Characters[Rpc.Caller?.Id ?? MyId] = who;
	}

	/// <summary>Who someone wants to be.</summary>
	Survivor WishOf( Guid id ) => (Survivor)Characters.GetValueOrDefault( id );

	/// <summary>Who somebody is on the map that they are on.</summary>
	internal Survivor CharacterOf( PlayerController player )
	{
		var id = IdOf( player );
		if ( WishOf( id ) is not Survivor.Original and var wish ) return wish;
		var everyone = Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray();
		return SurvivorKind.Deal( Map?.Map, Array.FindIndex( everyone, x => x.Id == id ) );
	}

	/// <summary>Who somebody in the lobby will be, in words.</summary>
	string CharacterTitle( Guid id ) => WishOf( id ) is not Survivor.Original and var wish ? SurvivorKind.Find( wish )?.Title : "Like the Original";

	/// <summary>The characters of this installation, with the original's own choice first.</summary>
	static Survivor[] LobbyPeople => [Survivor.Original, .. SurvivorKind.All.Where( x => Mount?.Survivors.Contains( x.Who ) == true ).Select( x => x.Who )];

	LobbyChoice CharacterRow => new( "Character", SurvivorSystem.Enabled ? "Pick who you are. Everyone picks their own." : "The host has everyone play as their own s&box avatar.", ShowPeople, CharacterTitle( MyId ), SurvivorSystem.Enabled && LobbyPeople.Length > 1 );

	void ShowPeople() => Show( LobbyPage.People, Math.Max( 0, Array.IndexOf( LobbyPeople, SurvivorSystem.MyCharacter ) ) );

	LobbyChoice PersonRow( Survivor who )
	{
		var kind = SurvivorKind.Find( who );
		return new( kind?.Title ?? "Like the Original", kind?.About ?? "The four Marines on Nacht der Untoten and Verrückt, and Dempsey, Nikolai, Takeo and Richtofen on the other maps, in the order that players came.", () =>
		{
			SurvivorSystem.MyCharacter = who;
			_nextTell = 0;
			Show( LobbyPage.Main, CharacterChoice );
		}, who == SurvivorSystem.MyCharacter ? "*" : null );
	}

	/// <summary>Where the way to the characters is on the first page.</summary>
	static int CharacterChoice => Networking.IsHost ? 3 : 1;

	/// <summary>Who the lobby shows: whoever is pointed at, or the player's own choice.</summary>
	Survivor PersonInLobby()
	{
		var who = _lobbyPage == LobbyPage.People ? LobbyPeople.ElementAtOrDefault( _lobbyChoice ) : SurvivorSystem.MyCharacter;
		return who != Survivor.Original ? who : SurvivorKind.Deal( LobbyMap, Array.FindIndex( Connection.All.OrderByDescending( x => x.IsHost ).ThenBy( x => x.ConnectionTime ).ToArray(), x => x.Id == MyId ) );
	}
}
