namespace CrazyTaxi.Formats;

/// <summary>
/// What the game draws of a stage from where. It never shows a whole city: the place the camera is at has its own list of
/// world pieces, and each piece a distance it's seen from. FUN_004DCF10 (Arcade) goes by the nearest point of route 0,
/// FUN_004DCA60 (Original) by the district, one of 96 quads, and FUN_004DC660 (Crazy Box) by the challenge.
/// The PC game doubles the distances of the two cities (0x01B7A748, set to 2 by FUN_00489450).
/// </summary>
sealed class Sight( GameExe exe )
{
	/// <summary>A world piece as the game counts them: its Binc entry, and the sphere it's judged by.</summary>
	public readonly record struct Piece( int Entry, Vector3 Center, float Radius );

	/// <summary>A piece seen from a place (by its number), and how far off. Below: only from under the ground (y below -500).</summary>
	public readonly record struct Seen( int Piece, float Limit, bool Below = false );

	/// <summary>Seen from any distance.</summary>
	public const float Always = 1e9f;
	const float PcScale = 2;

	/// <summary>Pieces that come first: the ground (the rest are what stands on it), which each have a table.</summary>
	static int GroundCount( int stage ) => stage switch { 1 => 255, 2 => 236, _ => 130 };

	/// <summary>The stage's pieces, ground first: 20-byte records (radius, centre, pages) and Binc entries (FUN_005049F0).</summary>
	public List<Piece> Pieces( int stage )
	{
		var (ground, groundIds, rest, restIds, count) = stage switch
		{
			1 => (0x013E15A0u, 0x00594918u, 0x013E29A0u, 0x00594D20u, 495),
			2 => (0x013E3C90u, 0x005950E0u, 0x013E4F38u, 0x00595490u, 400),
			_ => (0x013E5C58u, 0x00595720u, 0u, 0u, 130),
		};
		int first = GroundCount( stage );
		return Enumerable.Range( 0, count ).Select( i =>
		{
			var (table, ids, n) = i < first ? (ground, groundIds, (uint)i) : (rest, restIds, (uint)(i - first));
			return new Piece( (int)exe.ReadU32( ids + 4 * n ), exe.ReadVector( table + 20 * n + 4 ), exe.ReadF32( table + 20 * n ) );
		} ).ToList();
	}

	// --- Arcade ------------------------------------------------------------------------------------------------------

	/// <summary>What's seen from a point of route 0.</summary>
	public List<Seen> Arcade( int point )
	{
		var seen = new List<Seen>();
		// Which stretch between the twenty marks along the route
		int mark = 0;
		while ( mark < 20 && exe.ReadU32( 0x013AF6E8 + (uint)(4 * mark) ) < point ) mark++;

		bool listed = point < 0x33 || point is > 0x39 and < 0x4F or > 0x74 and < 0x7B or > 0x89 and < 0x17C;
		foreach ( int i in listed ? List( 0x0136BCD0, point ) : Run( 0x013AF788, mark, 255 ) )
		{
			if ( !listed && point is >= 0x7F and <= 0x86 && i >= 0x5E ) continue;
			seen.Add( new Seen( i, GroundLimit( point, i ) * PcScale ) );
		}

		listed = point < 0x35 || point is > 0x95 and < 0x9C or > 0x9E and < 0xAC or > 0xCC and < 0x12D or > 0x14B and < 0x163;
		foreach ( int i in listed ? List( 0x013786B0, point ) : Run( 0x013AF7D8, mark, 240 ) )
		{
			if ( !listed && (point is >= 0x3E and <= 0x4C && i <= 0x27 || point is >= 0x133 and <= 0x13C && i >= 0xCE || point is >= 0x8F and <= 0x95 && i <= 0x6A) ) continue;
			float limit = RestLimit( point, i );
			if ( limit > 0 ) seen.Add( new Seen( 255 + i, limit * PcScale, point == 0xF4 ) );
		}
		return seen;
	}

	/// <summary>A route point's own list: up to 34 numbers, ended by -1.</summary>
	IEnumerable<int> List( uint table, int point )
	{
		for ( uint k = 0; k < 34; k++ )
		{
			int i = (int)exe.ReadU32( table + (uint)(0x88 * point) + 4 * k );
			if ( i < 0 ) yield break;
			yield return i;
		}
	}

	/// <summary>The pieces from two marks back to one ahead, round the end of the numbers.</summary>
	IEnumerable<int> Run( uint ends, int mark, int count )
	{
		int first = ((int)exe.ReadU32( ends + (uint)(4 * ((mark + 18) % 20)) ) + 1) % count;
		int last = (int)exe.ReadU32( ends + (uint)(4 * ((mark + 1) % 20)) );
		int n = last < first ? last - first + count + 1 : last - first + 1;
		return Enumerable.Range( first, n ).Select( i => i % count );
	}

	/// <summary>FUN_004DBF90 for the ground: how far a piece is seen from a route point, before the PC's doubling.</summary>
	static float GroundLimit( int at, int piece ) => at switch
	{
		>= 0x2B and <= 0x31 => 4000,
		>= 0x3A and <= 0x4E => piece == 0x23 ? 4500 : piece is >= 0x33 and <= 0x35 or 0x1C ? 4000 : 3000,
		>= 0x50 and <= 0x5F => 2500,
		>= 0x6B and <= 0x89 => piece is >= 0x45 and <= 0x47 ? 3500 : 2500,
		>= 0x8A and <= 0x9F => piece is 0x5F or 0x60 or 0x62 or 0x64 or 0x68 or 0x6E or 0x74 ? 7000 : 4100,
		>= 0xA0 and <= 0xCC => piece switch
		{
			0x8D or 0x8E or 0x84 => 4500,
			0x85 => 5500,
			0x97 when at > 0xBC => 3800,
			0x91 or 0x93 or 0x94 or 0x95 when at > 0xB4 => 3700,
			_ => 3000,
		},
		>= 0xCD and <= 0xEE => 4500,
		>= 0xEF and <= 0xF4 => at is 0xF0 or 0xF1 && piece == 0x99 ? 6000 : 4500,
		>= 0x10C and <= 0x13A => 3500,
		>= 0x14F and <= 0x162 => at is >= 0x156 and <= 0x15B && piece is >= 0xDC and <= 0xDE or 0xE0 ? 4500 : 2500,
		// The game also narrows these to 800 units either side of the view, for its own 4:3 picture
		>= 0x163 and <= 0x182 => piece == 0xEB ? 3500 : 2800,
		_ => 3000,
	};

	/// <summary>FUN_004DBF90 for what stands on the ground.</summary>
	static float RestLimit( int at, int piece ) => at switch
	{
		>= 0x2A and <= 0x2D => 4200,
		>= 0x50 and <= 0x5F or >= 0x6B and <= 0x89 => 2500,
		>= 0x8A and <= 0x9F => piece is 0x6C or 0x6E ? 6000 : 3000,
		>= 0xA0 and <= 0xCC => piece == 0x73 ? 3000 : 2500,
		>= 0xCD and <= 0xEE => 0,
		>= 0x10C and <= 0x13A => 3500,
		>= 0x14F and <= 0x162 => at is >= 0x156 and <= 0x15B && piece == 0xCF ? Always : 2500,
		>= 0x163 and <= 0x182 => 2800,
		_ => 3000,
	};

	// --- Original ----------------------------------------------------------------------------------------------------

	public const int Districts = 96;

	/// <summary>A district's four corners (x, z): 0x0059A3C0.</summary>
	public Vector2[] District( int i ) => Enumerable.Range( 0, 4 ).Select( c =>
		new Vector2( exe.ReadF32( 0x0059A3C0 + (uint)(32 * i + 8 * c) ), exe.ReadF32( 0x0059A3C0 + (uint)(32 * i + 8 * c + 4) ) ) ).ToArray();

	/// <summary>
	/// What's seen from a district: 96 bytes at 0x01388E48, ground pieces, 0xFF, the others, 0xFE. Some districts also always
	/// show the far skyline.
	/// </summary>
	public List<Seen> Original( int district )
	{
		var seen = new List<Seen>();
		float limit = district is 0x14 or 0x18 ? 2200 : 2500 * PcScale;
		int first = 0;
		for ( uint k = 0; k < 96; k++ )
		{
			int b = exe.ReadU8( 0x01388E48 + (uint)(0x60 * district) + k );
			if ( b == 0xFE ) break;
			if ( b == 0xFF && first == 0 ) { first = GroundCount( 2 ); continue; }
			seen.Add( new Seen( first + b, limit ) );
		}
		if ( district is 5 or 6 or 0x32 or 0x33 or 0x3E or >= 0xD and <= 0xF or >= 0x19 and <= 0x1C or >= 0x24 and <= 0x28 )
			for ( uint k = 0; k < 12; k++ )
			{
				int piece = (int)exe.ReadU32( 0x0138FD48 + 4 * k );
				if ( district is >= 0x25 and <= 0x28 && piece is 0x6D or 0x6E ) continue;
				seen.Add( new Seen( piece, Always ) );
			}
		if ( district is >= 0x43 and <= 0x46 ) seen.Add( new Seen( GroundCount( 2 ) + 111, Always ) );
		return seen;
	}

	// --- Crazy Box ---------------------------------------------------------------------------------------------------

	/// <summary>What's seen in a challenge: its pieces, each to the challenge's distance (0x0138FD78) or, in Crazy Jam, its own.</summary>
	public List<Seen> Challenge( int slot )
	{
		int first = (int)exe.ReadU32( 0x0056C2F8 + (uint)(4 * slot) ), count = (int)exe.ReadU32( 0x013AF830 + (uint)(4 * slot) );
		return Enumerable.Range( 0, count ).Select( i => new Seen( first + i, slot switch
		{
			1 or 6 or 13 => Always,
			9 => exe.ReadF32( 0x0056C338 + (uint)(4 * i) ),
			_ => exe.ReadF32( 0x0138FD78 + (uint)(4 * slot) ),
		} ) ).ToList();
	}
}
