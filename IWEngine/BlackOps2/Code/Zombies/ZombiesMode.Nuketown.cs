namespace BlackOps2;

// Mannequins, the sign with the number of people and the clock tower
public sealed partial class ZombiesMode
{
	/// <summary>There are more places for mannequins than mannequins, so they stand somewhere else each time.</summary>
	const int MannequinCount = 28;
	const string ClockSong = "zmb_nuked_song_1", HeadSong = "zmb_nuked_song_3", ClockSung = "song clock", HeadSung = "song heads";
	const float ClockLength = 88, HeadLength = 80;
	const int ClockSongKills = 85;

	internal static string GoneName( int mannequin ) => $"mannequin {mannequin} gone";
	internal static string HeadName( int mannequin ) => $"mannequin {mannequin} head";

	internal int KillsOfAll => Phase == RoundPhase.Off ? 0 : Kills.Values.Sum();

	/// <summary>How often the clock has moved after so many kills: at 99, 66, 33 and 0 on the sign.</summary>
	internal static int ClockMoves( int kills ) => kills / 100 * 4 + (kills % 100 >= 1 ? 1 : 0) + (kills % 100 >= 34 ? 1 : 0) + (kills % 100 >= 67 ? 1 : 0);

	void PlaceMannequins()
	{
		if ( Map?.Layout.Mannequins is not { Length: > MannequinCount } all ) return;
		foreach ( int gone in Enumerable.Range( 0, all.Length ).OrderBy( _ => Game.Random.Float() ).Take( all.Length - MannequinCount ) ) Opened[GoneName( gone )] = true;
	}

	[Rpc.Host]
	internal static void Behead( PlayerController player, int index )
	{
		if ( Current is not { IsPlaying: true } mode || !IsFrom( player ) || mode.Map?.Layout.Mannequins is not { } all || index < 0 || index >= all.Length || mode.IsOpen( GoneName( index ) ) ) return;
		mode.Opened[HeadName( index )] = true;
	}

	void TendNuketown()
	{
		if ( !IsPlaying || IsSinging || Map?.Layout.Mannequins is not { Length: > 0 } all ) return;
		if ( !IsOpen( HeadSung ) && Enumerable.Range( 0, all.Length ).All( x => IsOpen( GoneName( x ) ) || IsOpen( HeadName( x ) ) ) )
		{
			Opened[HeadSung] = true;
			Sing( HeadSong, HeadLength );
		}
		else if ( !IsOpen( ClockSung ) && KillsOfAll >= ClockSongKills )
		{
			Opened[ClockSung] = true;
			Sing( ClockSong, ClockLength );
		}
	}
}
