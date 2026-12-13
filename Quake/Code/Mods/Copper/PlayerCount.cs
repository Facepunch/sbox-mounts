namespace Quake.Mods.Copper;

internal static class PlayerCount
{
	internal static int ForMode( bool cooperative )
	{
		int players = cooperative ? System.Math.Max( 1, Connection.All.Count ) : 1;
		return players switch { <= 4 => players, < 6 => 4, < 8 => 5, < 10 => 6, < 12 => 7, < 16 => 8, < 20 => 9, _ => 10 };
	}
}
