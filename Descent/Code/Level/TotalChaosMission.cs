using System;
using System.IO;

namespace Descent;

// The five arenas in the Steam release's CHAOS.MSN. Validate the ordered
// manifest against the HOG before exposing any scene. No archive stays open.
internal static class TotalChaosMission
{
	internal const int Count = 5;

	internal static bool Matches( TextReader manifest, HogFile hog )
	{
		bool anarchy = false;
		while ( manifest.ReadLine() is { } line )
		{
			var pair = line.Split( ';' )[0].Split( '=' );
			if ( pair.Length != 2 ) continue;
			var key = pair[0].Trim();
			var value = pair[1].Trim();
			if ( key.Equals( "type", StringComparison.OrdinalIgnoreCase ) )
				anarchy = value.Equals( "anarchy", StringComparison.OrdinalIgnoreCase );
			if ( !key.Equals( "num_levels", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !anarchy || !int.TryParse( value, out int count ) || count != Count ) return false;
			for ( int i = 1; i <= count; i++ )
			{
				string name = $"chaos{i}.rdl";
				if ( !name.Equals( manifest.ReadLine()?.Split( ';' )[0].Trim(), StringComparison.OrdinalIgnoreCase )
					|| !hog.Entries.ContainsKey( name ) ) return false;
			}
			return true;
		}
		return false;
	}

	// NETWORK.C network_send_sync samples MaxNumNetPlayers and rejects duplicates.
	internal static int[] AssignSlots( int capacity, MineRandom random )
	{
		var order = new int[capacity];
		int used = 0;
		for ( int i = 0; i < capacity; i++ )
		{
			int slot;
			do slot = random.Next() % capacity; while ( (used & (1 << slot)) != 0 );
			used |= 1 << slot;
			order[i] = slot;
		}
		return order;
	}

	// GAMESEQ.C AdvanceLevel stops at Last_level. Anarchy skips campaign bonuses.
	internal static MineResult Result( int level, bool died, int lives, int points ) =>
		new( level, level == Count ? 0 : level + 1, false, died, lives, 0, points, default );
}
