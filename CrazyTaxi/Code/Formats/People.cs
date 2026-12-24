using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// The people on a city's pavements: where groups of them stand, what they're built of and how they move. From
/// FUN_004DE9A0 (groups), FUN_004DE4E0 (each person), FUN_004BC4A0 (the figure) and FUN_004DDDB0 (jumping aside).
/// </summary>
sealed class People
{
	/// <summary>A group: its middle, the way it faces, how far apart its people stand, and how many there are.</summary>
	public readonly record struct Group( Vector3 At, int Heading, int Scatter, int Count );

	/// <summary>Characters of the exe's sixteen that are used: 0 to 8, and 12 to 15 in some places of the Arcade.</summary>
	public const int Everyday = 9;
	/// <summary>Movements 0 to 19 are standing about; these four are jumping aside, by turns one way and the other.</summary>
	public const int Dives = 20;

	public Group[] Groups { get; private init; }
	/// <summary>By place (a point of the Arcade's road, or a district): the groups that may be there, in order.</summary>
	public List<int>[] Places { get; private init; }
	/// <summary>How many there are at once.</summary>
	public int Most { get; private init; }

	/// <summary>What each character cries jumping aside (0x013A26E8); some of the sounds aren't there.</summary>
	public uint[] Screams { get; private init; }

	readonly GameExe _exe;
	readonly Figures _figures;

	People( GameExe exe, byte[] motion ) { _exe = exe; _figures = new Figures( exe, motion ); }

	/// <summary>A city's people. The challenges have none.</summary>
	public static People Read( GameExe exe, int stage, int places, byte[] motion )
	{
		int Word( uint at ) => (int)exe.ReadU32( at );
		const uint ArcadeEnds = 0x0056C408, OriginalEnds = 0x0056C490;
		int count = stage == 1 ? 573 : Word( OriginalEnds + 4 * 95 ) + 1;
		var groups = Enumerable.Range( 0, count ).Select( i =>
		{
			uint at = (stage == 1 ? 0x0138FDB8u : 0x01392A68u) + (uint)(20 * i), facing = exe.ReadU32( at + 12 );
			// The Arcade's records have a distance too, but it scatters them all over 100 units
			return new Group( exe.ReadVector( at ), (int)(facing & 0xFFFF), stage == 1 ? 100 : (int)(facing >> 16), (int)(exe.ReadU32( at + 16 ) & 0xFFFF) );
		} ).ToArray();

		var lists = new List<int>[places];
		for ( int p = 0; p < places; p++ )
		{
			var list = lists[p] = new();
			if ( stage == 1 )
			{
				// The road is in 33 stretches; the one it's on, the one before and the one after
				int stretch = 0;
				while ( stretch < 33 && Word( 0x0056C380 + (uint)(4 * stretch) ) < p ) stretch++;
				int first = (Word( ArcadeEnds + (uint)(4 * ((stretch + 31) % 33)) ) + 1) % 572, last = Word( ArcadeEnds + (uint)(4 * ((stretch + 1) % 33)) );
				int n = last < first ? last - first + 573 : last - first + 1;
				for ( int i = 0; i < n; i++ ) list.Add( (first + i) % 572 );
			}
			else
				for ( uint k = 0; k < 50 && Word( 0x01396C80 + (uint)(200 * p) + 4 * k ) is >= 0 and var run; k++ )
					for ( int i = run == 0 ? 0 : Word( OriginalEnds + (uint)(4 * (run - 1)) ) + 1; i <= Word( OriginalEnds + (uint)(4 * run) ); i++ ) list.Add( i );
		}
		return new People( exe, motion ) { Groups = groups, Places = lists, Most = stage == 1 ? 70 : 50, Screams = Enumerable.Range( 0, 16 ).Select( i => exe.ReadU32( 0x013A26E8 + (uint)(4 * i) ) ).ToArray() };
	}

	/// <summary>The parts of a character: each a model and the joint it's on.</summary>
	public List<(int Joint, uint Model)> Parts( int character ) => _figures.Parts( character + 5 );

	/// <summary>What stands in for a character from far off: one flat model, turned to the viewer.</summary>
	public uint Far( int character ) => _exe.ReadU32( 0x013A26A8 + (uint)(4 * character) );

	uint Motion( int movement ) => _exe.ReadU32( movement < Dives ? 0x0056A9E0 + (uint)(4 * movement) : 0x0056AA30 + (uint)(4 * (movement - Dives)) );

	/// <summary>A movement, frame by frame. Jumping aside, only the root's height is used.</summary>
	public Figures.Pose[][] Movement( int movement ) => _figures.Frames( Motion( movement ), movement >= Dives );
}
