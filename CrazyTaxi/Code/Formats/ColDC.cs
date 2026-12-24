using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>A wall of the 2D layer: a vertical strip along a line, from Start for Length, between MinY and MaxY.</summary>
readonly record struct ColWall( Vector2 Normal, Vector2 Start, float Length, float MinY, float MaxY );

/// <summary>A post of the 2D layer: a vertical cylinder.</summary>
readonly record struct ColCircle( Vector2 Center, float Radius, float MinY, float MaxY );

/// <summary>
/// colDC1-3.bin, a memory image loaded at 0x0CB40000:
/// <list type="bullet">
/// <item>The 3D layer the taxi stands on: 76-byte polygons from the start (f32 normal[3], f32 plane distance, f32
/// bounding radius, f32 point[4][3], u32 surface type, u32 vertex count 3 or 4), ending at surface type -1 with count 0.
/// A triangle's first point is its bounding circle's centre and its corners are the other three (checked against the
/// 3D grid's cells and the drawn roads: with its first three points as corners, 38% of the roads had no floor); a quad's
/// four points are its corners, in order. Corners turn against the normal, like the models' triangles.</item>
/// <item>The 2D layer (FUN_0050E6F0 loads it, FUN_0050DAE0 queries it): a table of cell pointers; a cell holds s16 wall
/// count, s16 circle count, then pointers to 32-byte records. A wall is f32 normalX, normalZ, startX, startZ, lineD,
/// maximumY, minimumY, length, running along (-normalZ, normalX) from its start (FUN_0050D990); a circle has centreX,
/// centreZ, radius, maximumY, minimumY at +0x08..+0x18 (FUN_0050D8E0). The heights' low mantissa bit is a flag.</item>
/// </list>
/// </summary>
static class ColDC
{
	const uint Base = 0x0CB40000;

	/// <summary>
	/// The 3D layer's polygons that one grid's cells point at (Crazy Box has a grid per challenge). A cell holds s16
	/// polygon count at +8 and pointers from +0x0C (FUN_0050D050).
	/// </summary>
	public static List<Vector3[]> ReadPolygons( ReadOnlySpan<byte> data, uint table, int cellCount ) => ReadGround( data, table, cellCount ).Select( p => p.Corners ).ToList();

	/// <summary>The same with what each is made of (its surface type), for finding the ground under something.</summary>
	public static List<(Vector3[] Corners, int Surface)> ReadGround( ReadOnlySpan<byte> data, uint table, int cellCount )
	{
		var seen = new HashSet<uint>();
		var list = new List<(Vector3[], int)>();
		for ( int i = 0; i < cellCount; i++ )
		{
			uint cell = U( data, Offset( data, table + (uint)(4 * i), 4 ) );
			if ( cell == 0 ) continue;
			int count = BinaryPrimitives.ReadInt16LittleEndian( data[Offset( data, cell + 8, 2 )..] );
			for ( int k = 0; k < count; k++ )
			{
				uint polygon = U( data, Offset( data, cell + 12 + (uint)(4 * k), 4 ) );
				if ( !seen.Add( polygon ) ) continue;
				int o = Offset( data, polygon, 76 );
				list.Add( (Polygon( data, o ), BinaryPrimitives.ReadInt32LittleEndian( data[(o + 68)..] )) );
			}
		}
		return list;
	}

	/// <summary>The 3D layer's polygons from the start of the image, as corner lists (game space).</summary>
	public static List<Vector3[]> ReadPolygons( ReadOnlySpan<byte> data )
	{
		var list = new List<Vector3[]>();
		for ( int o = 0; o + 76 <= data.Length; o += 76 )
		{
			uint type = BinaryPrimitives.ReadUInt32LittleEndian( data[(o + 68)..] );
			uint count = BinaryPrimitives.ReadUInt32LittleEndian( data[(o + 72)..] );
			if ( type == 0xFFFFFFFF && count == 0 ) return list;
			list.Add( Polygon( data, o ) );
		}
		throw new InvalidDataException( "colDC has no end to its polygon block" );
	}

	/// <summary>The same with what each is made of (its surface type), for finding the ground under something.</summary>
	public static List<(Vector3[] Corners, int Surface)> ReadGround( ReadOnlySpan<byte> data )
	{
		var polygons = ReadPolygons( data );
		var list = new List<(Vector3[], int)>( polygons.Count );
		for ( int i = 0; i < polygons.Count; i++ ) list.Add( (polygons[i], BinaryPrimitives.ReadInt32LittleEndian( data[(76 * i + 68)..] )) );
		return list;
	}

	static Vector3[] Polygon( ReadOnlySpan<byte> data, int o )
	{
		uint count = BinaryPrimitives.ReadUInt32LittleEndian( data[(o + 72)..] );
		if ( count is not (3 or 4) ) throw new InvalidDataException( $"colDC polygon at 0x{o:X} has {count} corners" );
		var corners = new Vector3[count];
		int first = count == 3 ? 1 : 0;
		for ( int k = 0; k < count; k++ )
		{
			int p = o + 20 + 12 * (first + k);
			corners[k] = new Vector3( F( data, p ), F( data, p + 4 ), F( data, p + 8 ) );
		}
		return corners;
	}

	/// <summary>Every wall and circle the 2D layer's cells point at, each once.</summary>
	public static (List<ColWall> Walls, List<ColCircle> Circles) Read2D( ReadOnlySpan<byte> data, uint table, int cellCount )
	{
		var walls = new HashSet<uint>();
		var circles = new HashSet<uint>();
		for ( int i = 0; i < cellCount; i++ )
		{
			uint cell = U( data, Offset( data, table + (uint)(4 * i), 4 ) );
			if ( cell == 0 ) continue;
			int o = Offset( data, cell, 4 );
			int n1 = BinaryPrimitives.ReadInt16LittleEndian( data[o..] );
			int n2 = BinaryPrimitives.ReadInt16LittleEndian( data[(o + 2)..] );
			for ( int k = 0; k < n1 + n2; k++ )
			{
				uint record = U( data, Offset( data, cell + 4 + (uint)(4 * k), 4 ) );
				(k < n1 ? walls : circles).Add( record );
			}
		}

		var wallList = new List<ColWall>();
		foreach ( var w in walls )
		{
			int o = Offset( data, w, 32 );
			var normal = new Vector2( F( data, o ), F( data, o + 4 ) );
			float length = F( data, o + 28 );
			// Records with no direction or length (a few, in stage 2) aren't walls
			if ( MathF.Abs( normal.Length - 1 ) > 0.01f || length <= 0 ) continue;
			wallList.Add( new ColWall( normal, new Vector2( F( data, o + 8 ), F( data, o + 12 ) ), length, F( data, o + 24 ), F( data, o + 20 ) ) );
		}
		var circleList = new List<ColCircle>();
		foreach ( var c in circles )
		{
			int o = Offset( data, c, 32 );
			float radius = F( data, o + 16 );
			if ( radius <= 0 ) continue;
			circleList.Add( new ColCircle( new Vector2( F( data, o + 8 ), F( data, o + 12 ) ), radius, F( data, o + 24 ), F( data, o + 20 ) ) );
		}
		return (wallList, circleList);
	}

	static int Offset( ReadOnlySpan<byte> data, uint address, int length )
	{
		long o = (long)address - Base;
		if ( o < 0 || o + length > data.Length ) throw new InvalidDataException( $"colDC pointer 0x{address:X8} is outside the image" );
		return (int)o;
	}

	static float F( ReadOnlySpan<byte> d, int o ) => BinaryPrimitives.ReadSingleLittleEndian( d[o..] );
	static uint U( ReadOnlySpan<byte> d, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( d[o..] );
}
