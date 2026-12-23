namespace Marathon.Formats;

/// <summary>Reads the engine's inline arrays: {u64 count, u64 offset from here}, pointing at {u64 count, u32 class, u32 0} and the elements.</summary>
internal static class TigerArray
{
	/// <returns>Where the elements start, and how many there are; none if the field holds no array.</returns>
	public static (int Count, int At) Of( byte[] d, int field )
	{
		if ( field + 16 > d.Length ) return default;
		long count = BitConverter.ToInt64( d, field ), at = field + 8 + BitConverter.ToInt64( d, field + 8 );
		if ( count <= 0 || at < 0 || at + 16 > d.Length || BitConverter.ToInt64( d, (int)at ) != count ) return default;
		return ((int)count, (int)at + 16);
	}

	public static uint U32( byte[] d, int at ) => BitConverter.ToUInt32( d, at );
	public static float F( byte[] d, int at ) => BitConverter.ToSingle( d, at );
	public static Vector3 Vector( byte[] d, int at ) => new( F( d, at ), F( d, at + 4 ), F( d, at + 8 ) );
	public static Rotation Turn( byte[] d, int at ) => new( F( d, at ), F( d, at + 4 ), F( d, at + 8 ), F( d, at + 12 ) );
}

/// <summary>
/// A map (class 8080A7BB): containers (8080A7C1), each a list of tables (8080B1A7), each a list of rows.
/// A row places an object, a block of data (scenery, terrain, lights, collision, ...), or both.
/// </summary>
internal static class MapTable
{
	/// <summary>The kinds of data block.</summary>
	public const uint Scenery = 0x808085B0, Terrain = 0x80808563, Lights = 0x80808335, Collision = 0x8080A66A;
	const int RowSize = 0x90;

	/// <param name="Entity">The placed object's 64-bit name.</param>
	/// <param name="Data">Class of the row's data block, or 0.</param>
	/// <param name="At">Where the data block starts in the table.</param>
	public readonly record struct Row( ulong Entity, Rotation Rotation, Vector3 Position, float Scale, uint Data, int At, byte[] Table );

	public static IEnumerable<uint> Containers( byte[] map, IReadOnlyDictionary<ulong, uint> names )
	{
		var (count, at) = TigerArray.Of( map, 8 );
		for ( int i = 0; i < count; i++, at += 16 )
		{
			uint tag = TigerArray.U32( map, at );
			if ( tag is not (0 or 0xFFFFFFFF) || names.TryGetValue( BitConverter.ToUInt64( map, at + 8 ), out tag ) ) yield return tag;
		}
	}

	public static IEnumerable<uint> Tables( byte[] container )
	{
		var (count, at) = TigerArray.Of( container, 0x28 );
		for ( int i = 0; i < count; i++ ) yield return TigerArray.U32( container, at + i * 4 );
	}

	public static IEnumerable<Row> Rows( byte[] table )
	{
		var (count, at) = TigerArray.Of( table, 8 );
		for ( int i = 0; i < count; i++, at += RowSize )
		{
			long to = BitConverter.ToInt64( table, at + 0x78 );
			int data = to > 0 && at + 0x78 + to < table.Length ? (int)(at + 0x78 + to) : 0;
			yield return new Row( BitConverter.ToUInt64( table, at + 0x30 ), TigerArray.Turn( table, at ), TigerArray.Vector( table, at + 0x10 ), TigerArray.F( table, at + 0x1C ),
				data > 0 ? TigerArray.U32( table, data - 4 ) : 0, data, table );
		}
	}
}

/// <summary>The scenery of one area (class 8080A7F1): meshes, and every place each of them stands.</summary>
internal sealed class StaticScenery
{
	public readonly record struct Place( Rotation Rotation, Vector3 Position, float Scale );

	public readonly List<(uint Mesh, Place[] Places)> Meshes = new();

	public static StaticScenery Read( byte[] d )
	{
		const int PlaceSize = 0x60, GroupSize = 0x10;
		var scenery = new StaticScenery();
		var (placeCount, places) = TigerArray.Of( d, 0x40 );
		var (meshCount, meshes) = TigerArray.Of( d, 0x78 );
		var (groupCount, groups) = TigerArray.Of( d, 0x88 );
		for ( int g = 0; g < groupCount; g++ )
		{
			int first = BitConverter.ToInt32( d, groups + g * GroupSize ), count = BitConverter.ToInt32( d, groups + g * GroupSize + 4 ), mesh = BitConverter.ToInt32( d, groups + g * GroupSize + 8 );
			if ( mesh < 0 || mesh >= meshCount || first < 0 || first + count > placeCount ) continue;
			var list = new Place[count];
			for ( int i = 0; i < count; i++ )
			{
				int at = places + (first + i) * PlaceSize;
				list[i] = new Place( TigerArray.Turn( d, at ), TigerArray.Vector( d, at + 0x10 ), TigerArray.F( d, at + 0x1C ) );
			}
			scenery.Meshes.Add( (TigerArray.U32( d, meshes + mesh * 4 ), list) );
		}
		return scenery;
	}
}

/// <summary>
/// A piece of scenery (class 80808635, with its geometry in 80808620). Its parts come in up to eight levels of
/// detail; <see cref="Distances"/> says how far away, in metres, each one ends. Past the last it isn't drawn.
/// </summary>
internal sealed class StaticMesh
{
	public readonly record struct Part( uint Material, int Stage, uint IndexBuffer, uint Vertices, uint TexCoords, int First, int Count, int Levels, int Primitive );

	public readonly List<Part> Parts = new();
	public Vector3 Offset;
	public float Scale, UvScale;
	public Vector2 UvOffset;
	public readonly float[] Distances = new float[8];

	/// <param name="geometry">Reads the geometry tag.</param>
	public static StaticMesh Read( byte[] d, Func<uint, byte[]> geometry )
	{
		if ( d is null || geometry( TigerArray.U32( d, 8 ) ) is not { } g ) return null;
		var mesh = new StaticMesh
		{
			Offset = TigerArray.Vector( g, 0x50 ),
			Scale = TigerArray.F( g, 0x5C ),
			UvScale = TigerArray.F( g, 0x60 ),
			UvOffset = new Vector2( TigerArray.F( g, 0x64 ), TigerArray.F( g, 0x68 ) ),
		};
		for ( int i = 0; i < 8; i++ ) mesh.Distances[i] = TigerArray.F( d, 0x44 + i * 4 );

		var (materialCount, materials) = TigerArray.Of( d, 0x10 );
		var (groupCount, groups) = TigerArray.Of( g, 0x08 );
		var (partCount, parts) = TigerArray.Of( g, 0x30 );
		var (bufferCount, buffers) = TigerArray.Of( g, 0x40 );
		for ( int i = 0; i < Math.Min( groupCount, materialCount ); i++ )
		{
			int part = BitConverter.ToUInt16( g, groups + i * 6 );
			if ( part >= partCount ) continue;
			int at = parts + part * 12, buffer = BitConverter.ToUInt16( g, at + 8 );
			if ( buffer >= bufferCount ) continue;
			int b = buffers + buffer * 16;
			mesh.Parts.Add( new Part( TigerArray.U32( d, materials + i * 4 ), g[groups + i * 6 + 2], TigerArray.U32( g, b ), TigerArray.U32( g, b + 4 ), TigerArray.U32( g, b + 8 ),
				(int)TigerArray.U32( g, at ), (int)TigerArray.U32( g, at + 4 ), g[at + 10], g[at + 11] ) );
		}

		// Markings and glass, laid over the solid parts.
		var (overlayCount, overlays) = TigerArray.Of( d, 0x20 );
		for ( int i = 0; i < overlayCount; i++ )
		{
			int at = overlays + i * 0x20;
			mesh.Parts.Add( new Part( TigerArray.U32( d, at + 0x1C ), d[at], TigerArray.U32( d, at + 4 ), TigerArray.U32( d, at + 8 ), TigerArray.U32( d, at + 12 ),
				(int)TigerArray.U32( d, at + 0x14 ), (int)TigerArray.U32( d, at + 0x18 ), d[at + 2], d[at + 3] ) );
		}
		return mesh;
	}
}

/// <summary>A tile of ground (class 80808567), already in map coordinates.</summary>
internal sealed class TerrainTile
{
	/// <param name="Group">Which of the tile's groups, each with a blend map of its own.</param>
	/// <param name="Level">Level of detail, 0 the finest.</param>
	public readonly record struct Part( uint Material, int First, int Count, int Group, int Level );

	public uint Vertices, Normals, Indices;
	public readonly List<Part> Parts = new();
	public readonly List<(uint BlendMap, Vector4 Uv)> Groups = new();
	Vector4 _origin;

	public static TerrainTile Read( byte[] d )
	{
		var tile = new TerrainTile { Vertices = TigerArray.U32( d, 0x58 ), Normals = TigerArray.U32( d, 0x5C ), Indices = TigerArray.U32( d, 0x60 ), _origin = new( TigerArray.F( d, 0x30 ), TigerArray.F( d, 0x34 ), TigerArray.F( d, 0x38 ), TigerArray.F( d, 0x3C ) ) };
		var (groupCount, groups) = TigerArray.Of( d, 0x48 );
		for ( int i = 0; i < groupCount; i++ )
		{
			int at = groups + i * 0x60;
			tile.Groups.Add( (TigerArray.U32( d, at + 0x50 ), new Vector4( TigerArray.F( d, at + 0x20 ), TigerArray.F( d, at + 0x24 ), TigerArray.F( d, at + 0x28 ), TigerArray.F( d, at + 0x2C ) )) );
		}
		var (partCount, parts) = TigerArray.Of( d, 0x70 );
		for ( int i = 0; i < partCount; i++ )
		{
			int at = parts + i * 12;
			tile.Parts.Add( new Part( TigerArray.U32( d, at ), (int)TigerArray.U32( d, at + 4 ), BitConverter.ToUInt16( d, at + 8 ), d[at + 10], d[at + 11] ) );
		}
		return tile;
	}

	/// <summary>
	/// A vertex in metres. Across the ground a step is 1/64 m. Height needs 17 bits: 16 in z and the
	/// top one in w, in steps of 1/8192 m, from an origin that is split the same way.
	/// </summary>
	public Vector3 Position( byte[] vertices, int i )
	{
		int at = i * 8;
		return new Vector3( (BitConverter.ToInt16( vertices, at ) + _origin.x) / 64f, (BitConverter.ToInt16( vertices, at + 2 ) + _origin.y) / 64f,
			(BitConverter.ToInt16( vertices, at + 4 ) + _origin.z + (BitConverter.ToInt16( vertices, at + 6 ) + _origin.w) * 65536f) / 8192f );
	}
}
