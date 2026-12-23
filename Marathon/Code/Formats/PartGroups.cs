namespace Marathon.Formats;

/// <summary>
/// Which of a model's parts to draw. An enemy's model holds its pieces several times over: whole, broken and torn
/// off, and for each rank. Every part belongs to a group (u16 at +0x14 of the part), and the gear part that owns the
/// model lists for each group (class 0x8080BACC) the states it is drawn in, as pairs of hashed names (class
/// 0x8080BAD0): a kind of state and a value. A kind can be named with several values; any of them will do.
/// </summary>
public static class PartGroups
{
	const uint GroupClass = 0x8080BACC;
	const uint Damage = 0x6A807A1A, Region = 0x51E7A18D, Permutation = 0x4C58EF8F, State = 0x5266EA90; // the names of the kinds
	const uint None = 0x2CA33BDB, Destroyed = 0x51033A3A, Helmet = 0x9D4305AE; // of values

	/// <summary>The groups an unhurt enemy doesn't show.</summary>
	/// <param name="size">How many triangles each group has.</param>
	/// <param name="version">The hashed name of the version to show, such as uesc_elite_ghost; 0 for the one with the most triangles.</param>
	public static HashSet<int> Hidden( byte[] owner, Func<int, int> size, uint version = 0 )
	{
		var groups = Read( owner );
		// One value of these goes for the whole body. A robot's helmet only comes in its own ones, its body in everyone's.
		uint Choose( uint kind )
		{
			var own = groups.Where( g => g.TryGetValue( Region, out var r ) && r.Contains( Helmet ) && g.ContainsKey( kind ) ).SelectMany( g => g[kind] ).ToHashSet();
			var all = new Dictionary<uint, int>();
			for ( int i = 0; i < groups.Count; i++ )
				if ( groups[i].TryGetValue( kind, out var values ) )
					foreach ( var v in values ) if ( v != Destroyed && (own.Count == 0 || own.Contains( v )) ) all[v] = all.GetValueOrDefault( v ) + size( i );
			return all.Count == 0 ? 0 : all.MaxBy( x => x.Value ).Key;
		}
		var wanted = new Dictionary<uint, uint> { [Damage] = None, [Permutation] = version != 0 ? version : Choose( Permutation ), [State] = Choose( State ) };
		return Enumerable.Range( 0, groups.Count ).Where( i => groups[i].Any( c => wanted.TryGetValue( c.Key, out var v ) && !c.Value.Contains( v ) ) ).ToHashSet();
	}

	/// <summary>The game's hash of a name (FNV-1, 32 bits).</summary>
	public static uint Hash( string name )
	{
		uint h = 0x811C9DC5;
		foreach ( var c in name ) h = unchecked(h * 0x01000193) ^ c;
		return h;
	}

	static List<Dictionary<uint, HashSet<uint>>> Read( byte[] d )
	{
		var found = new List<Dictionary<uint, HashSet<uint>>>();
		int list = -1;
		for ( int o = 8; d is not null && o + 8 <= d.Length && list < 0; o += 4 )
			if ( BitConverter.ToUInt32( d, o ) == GroupClass && BitConverter.ToUInt32( d, o + 4 ) == 0 ) list = o + 8;
		if ( list < 0 ) return found;
		long count = BitConverter.ToInt64( d, list - 16 );
		for ( int i = 0; i < count && list + i * 24 + 24 <= d.Length; i++ )
		{
			var group = new Dictionary<uint, HashSet<uint>>();
			found.Add( group );
			int o = list + i * 24;
			long pairs = BitConverter.ToInt64( d, o + 8 ), at = o + 16 + BitConverter.ToInt64( d, o + 16 ) + 16;
			for ( int k = 0; k < pairs && at >= 0 && at + k * 8 + 8 <= d.Length; k++ )
			{
				uint kind = BitConverter.ToUInt32( d, (int)at + k * 8 );
				if ( !group.TryGetValue( kind, out var values ) ) group[kind] = values = [];
				values.Add( BitConverter.ToUInt32( d, (int)at + k * 8 + 4 ) );
			}
		}
		return found;
	}
}
