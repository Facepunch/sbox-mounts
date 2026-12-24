using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// A stage's traffic: the roads of its splDC with how they join, its traffic lights, and which cars drive where
/// (FUN_004A9B80, FUN_004A9A10 and FUN_00523EE0).
/// </summary>
sealed class Traffic
{
	/// <summary>
	/// A road: points one after another, and a header that says how it's driven and where it leads (0: nowhere). Beside is
	/// the next lane, for changing into.
	/// </summary>
	public sealed class Road
	{
		public Vector3[] Points;
		public uint Header;
		public int Forward, Fork, Before, Beside;
		public float Speed;
		/// <summary>Which mix of vehicles drives it, and how close together.</summary>
		public int Mix => (int)(Header >> 4 & 15);
		public int Spacing;
		/// <summary>Which way it turns at its end, onto Forward or Fork: 1, 2 or straight on.</summary>
		public int Turns( bool fork ) => (int)(Header >> (fork ? 18 : 16) & 3);
		/// <summary>Its lane change goes the other way.</summary>
		public bool BesideOther => (Header & 0x4000) != 0;
	}

	/// <summary>A place on a road that's closed on red.</summary>
	public readonly record struct Stop( int Road, int Point );

	/// <summary>One part of a vehicle: a model, and where it goes on it (game units).</summary>
	public readonly record struct Part( uint Model, Vector3 At );

	/// <summary>
	/// A vehicle's 0xA8-byte record at 0x0059C500. Lamps: blinker, brakes, both; for each side. Paints: 32 to draw from.
	/// </summary>
	public sealed class Kind
	{
		public uint Body, Shadow, Extra;
		public uint[] Left, Right;
		public List<Part> Wheels = new();
		public float Mass, Wheelbase;
		/// <summary>As something to run into (0x013E8FC8): what it weighs then, its bounce, and how easily it turns.</summary>
		public float Weight, Bounce, Rub;
		/// <summary>Its box (0x013E9228): half as wide and as long, how high, where along it the middle is, and how far its corners reach.</summary>
		public float Wide, High, Long, Middle, Radius;
		public Color[] Paints;
	}

	/// <summary>
	/// A car park (FUN_004A93F0): its cars are there within the traffic's distance and Extra of its middle. Rule says how full it is and of
	/// what: see <see cref="Space"/>. Road is the one they pull out onto; 0 is none.
	/// </summary>
	public sealed record Lot( int Rule, Vector3 Middle, float Extra, int Road, (Vector3 At, int Heading)[] Spaces );

	/// <summary>By a car's number: what it honks with, and what it sounds like passing close by (0x0056AA54, 0x0056AA64).</summary>
	public uint[] Horns { get; private init; }
	public uint[] Passes { get; private init; }
	/// <summary>Being run into, harder and harder (0x0056AA74).</summary>
	public uint[] Crashes { get; private init; }
	/// <summary>How much of the speed it's hit with counts: both bounces, by its share of the weight (0x013E8FC8, FUN_00510400).</summary>
	public float Give { get; private init; }
	/// <summary>The player's taxi, as something to run into.</summary>
	public float TaxiWeight { get; private init; }
	public float TaxiBounce { get; private init; }
	/// <summary>A car falling on its side or back on its wheels (0x0059D4F0).</summary>
	public uint[] Tumbles { get; private init; }

	public Road[] Roads { get; private init; }
	public List<Lot> Lots { get; private init; }
	/// <summary>Which roads have traffic: ordinary cars are only put on these.</summary>
	public int First { get; private init; }
	public int End { get; private init; }
	/// <summary>Crossings: the stops of one direction, then of the other.</summary>
	public List<Stop[][]> Lights { get; private init; } = new();
	public Kind[] Kinds { get; private init; }
	/// <summary>By a road's mix and a throw of eight: the first kind, and how many follow it.</summary>
	public (int First, int Count)[,] Mixes { get; private init; }
	/// <summary>What's on the side of the bus.</summary>
	public uint[] Adverts { get; private init; }

	/// <summary>Which roads carry traffic in a stage (0x00597D20); null when none do. The challenges' entries follow the cities'.</summary>
	static (int First, int Count)? Range( GameExe exe, int stage, int challenge )
	{
		uint at = 0x00597D20 + (uint)(12 * (challenge >= 0 ? challenge + 2 : stage - 1));
		return exe.ReadU32( at ) == 1 ? ((int)exe.ReadU32( at + 4 ), (int)exe.ReadU32( at + 8 )) : null;
	}

	public static bool Any( GameExe exe, int stage, int challenge ) => Range( exe, stage, challenge ) is not null || LotTable( stage, challenge ).Count > 0;

	/// <summary>The car parks: 32-byte records, and twenty 16-byte spaces for each. The cities, Crazy Parking and Crazy Party have some.</summary>
	static (uint Records, uint Spaces, int Count) LotTable( int stage, int challenge ) => (stage, challenge) switch
	{
		(1, _ ) => (0x01350C58, 0x0134EBD8, 16),
		(2, _ ) => (0x01350E58, 0x0134FFD8, 10),
		(3, 13 ) => (0x01351258, 0x01351378, 9),
		(3, 14 ) => (0x01350F98, 0x01350FD8, 2),
		_ => default,
	};

	static List<Lot> ReadLots( GameExe exe, int stage, int challenge )
	{
		var (records, spaces, count) = LotTable( stage, challenge );
		return Enumerable.Range( 0, count ).Select( i =>
		{
			uint at = records + (uint)(32 * i), first = spaces + (uint)(20 * 16 * i);
			return new Lot( (int)exe.ReadU32( at + 4 ), exe.ReadVector( at + 12 ), exe.ReadF32( at + 24 ), (int)exe.ReadU32( at + 28 ), Enumerable.Range( 0, (int)exe.ReadU32( at + 8 ) )
				.Select( k => (exe.ReadVector( first + (uint)(16 * k) ), (int)exe.ReadU32( first + (uint)(16 * k) + 12 )) ).ToArray() );
		} ).ToList();
	}

	/// <summary>
	/// What stands in a space of a car park: the mix to draw a vehicle from or the one kind it always is, how many out of
	/// eight spaces are taken, and whether it may stand either way round.
	/// </summary>
	public static (int Mix, int Type, int Eighths, bool EitherWay) Space( int rule, int lot, int space ) => rule switch
	{
		1 => (3, -1, 2, true),
		2 or 4 => (1, -1, 6, true),
		3 => (1, -1, 8, true),
		5 => (0, 0, 8, true),
		6 => (0, 11, 8, true),
		7 when lot == 0 => (0, space < 11 ? 4 : 5, 8, false),
		7 => (0, space < 7 ? 5 : 6, 8, false),
		_ => (0, 0, 0, false),
	};

	public static Traffic Read( GameExe exe, int stage, int challenge, byte[] spl )
	{
		if ( !Any( exe, stage, challenge ) ) return null;
		var range = Range( exe, stage, challenge ) ?? (0, 0);
		var (table, count) = stage switch { 1 => (0x013E6D80u, 290), 2 => (0x013E7B18u, 319), _ => (0x013E8A78u, 106) };
		const uint Base = 0x0C328000;

		var roads = new Road[count];
		for ( int i = 0; i < count; i++ )
		{
			uint at = table + (uint)(12 * i), header = exe.ReadU32( at + 8 );
			int points = (int)(exe.ReadU32( at ) - Base), n = BinaryPrimitives.ReadInt32LittleEndian( spl.AsSpan( (int)(exe.ReadU32( at + 4 ) - Base) ) );
			var road = roads[i] = new Road { Points = new Vector3[n], Header = exe.ReadU32( header ) };
			for ( int k = 0; k < n; k++ )
			{
				var p = spl.AsSpan( points + 12 * k );
				road.Points[k] = new Vector3( BinaryPrimitives.ReadSingleLittleEndian( p ), BinaryPrimitives.ReadSingleLittleEndian( p[4..] ), BinaryPrimitives.ReadSingleLittleEndian( p[8..] ) );
			}
			uint near = exe.ReadU32( header + 4 ), far = exe.ReadU32( header + 8 );
			(road.Forward, road.Fork, road.Before, road.Beside) = ((int)(near & 0xFFFF), (int)(near >> 16), (int)(far & 0xFFFF), (int)(far >> 16));
			road.Speed = exe.ReadF32( 0x00597434 + 4 * (road.Header & 15) );
			road.Spacing = (int)exe.ReadU32( 0x00597ED8 + 4 * (road.Header >> 8 & 15) );
		}

		var mixes = new (int, int)[16, 8];
		for ( uint m = 0; m < 7; m++ )
			for ( uint k = 0; k < 8; k++ )
			{
				uint at = 0x0059BF70 + 8 * exe.ReadU32( 0x00597DF8 + 4 * (8 * m + k) );
				mixes[m, k] = ((int)exe.ReadU32( at ), (int)exe.ReadU32( at + 4 ));
			}

		// Each crossing: twelve stops, six a direction; a negative one is a point of the cable cars' tracks, 0 none
		var lights = new List<Stop[][]>();
		uint crossings = stage switch { 1 => exe.ReadU32( 0x01351F38 ), 2 => exe.ReadU32( 0x01351F3C ), _ => 0 };
		for ( uint c = 0; c < (stage switch { 1 => 0x22, 2 => 0x2C, _ => 0 }); c++ )
			lights.Add( Enumerable.Range( 0, 2 ).Select( side => Enumerable.Range( 6 * side, 6 ).Select( k =>
			{
				int road = (int)exe.ReadU32( crossings + 0x30 * c + 4 * (uint)k );
				return road < 0 ? new Stop( k & 1 | 0x120, -road ) : new Stop( road, road == 0 ? 0 : roads[road].Points.Length - 2 );
			} ).Where( s => s.Road != 0 && s.Road < count ).ToArray() ).ToArray() );

		uint[] Words( uint at, int n ) => Enumerable.Range( 0, n ).Select( i => exe.ReadU32( at + (uint)(4 * i) ) ).ToArray();
		return new Traffic
		{
			Roads = roads,
			Lots = ReadLots( exe, stage, challenge ),
			First = range.First,
			End = Math.Min( range.First + range.Count, count ),
			Lights = lights,
			Mixes = mixes,
			Kinds = Enumerable.Range( 0, 16 ).Select( i => ReadKind( exe, i ) ).ToArray(),
			Horns = Words( 0x0056AA54, 4 ),
			Passes = Words( 0x0056AA64, 2 ),
			Crashes = Words( 0x0056AA74, 7 ),
			Give = (exe.ReadF32( 0x013E8FD4 ) + exe.ReadF32( 0x013E8FF0 )) * exe.ReadF32( 0x013E8FEC ) / (exe.ReadF32( 0x013E8FD0 ) + exe.ReadF32( 0x013E8FEC )),
			TaxiWeight = exe.ReadF32( 0x013E8FD0 ),
			TaxiBounce = exe.ReadF32( 0x013E8FD4 ),
			Tumbles = Words( 0x0059D4F0, 7 ),
			Adverts = Enumerable.Range( 0, 4 ).Select( i => exe.ReadU32( 0x013EA898 + (uint)(4 * i) ) ).ToArray(),
		};
	}

	/// <summary>A vehicle's record, as FUN_0051C180 draws it.</summary>
	public static Kind ReadKind( GameExe exe, int type )
	{
		uint at = 0x0059C500 + (uint)(0xA8 * type);
		uint Word( uint o ) => exe.ReadU32( at + o );
		var kind = new Kind
		{
			Body = Word( 0 ),
			Shadow = Word( 8 ),
			Extra = Word( 0x10 ),
			Left = [Word( 0x1C ), Word( 0x20 ), Word( 0x24 )],
			Right = [Word( 0x3C ), Word( 0x40 ), Word( 0x44 )],
			Mass = exe.ReadF32( at + 0x94 ),
			Wheelbase = exe.ReadF32( at + 0x98 ),
		};
		uint body = 0x013E8FC8 + 28 * Word( 0xA0 ), box = 0x013E9228 + 16 * Word( 0xA0 );
		if ( Word( 0xA0 ) < 15 )
		{
			(kind.Weight, kind.Bounce, kind.Rub) = (exe.ReadF32( body + 8 ), exe.ReadF32( body + 12 ), exe.ReadF32( body + 20 ));
			(float front, float rear) = (exe.ReadF32( box + 8 ), exe.ReadF32( box + 12 ));
			(kind.Wide, kind.High, kind.Long, kind.Middle) = (exe.ReadF32( box ), exe.ReadF32( box + 4 ), (front - rear) / 2, (front + rear) / 2);
			// To the furthest of its corners, which are two units in (FUN_0050FD70)
			kind.Radius = new Vector3( kind.Wide - 2, kind.High, kind.Long - 2 + MathF.Abs( kind.Middle ) ).Length;
		}
		// Three axles, each a model and perhaps its other side's
		for ( uint a = 0; a < 3; a++ )
		{
			var p = exe.ReadVector( at + 0x70 + 12 * a );
			if ( Word( 0x58 + 8 * a ) is var model and not 0 ) kind.Wheels.Add( new( model, p ) );
			if ( Word( 0x5C + 8 * a ) is var other and not 0 ) kind.Wheels.Add( new( other, p.WithX( -p.x ) ) );
		}
		if ( Word( 0x9C ) is var paints and not 0 )
			kind.Paints = Enumerable.Range( 0, 32 ).Select( i =>
			{
				var c = exe.ReadVector( 0x0059D370 + 12 * exe.ReadU32( paints + (uint)(4 * i) ) );
				return new Color( c.x, c.y, c.z );
			} ).ToArray();
		return kind;
	}
}
