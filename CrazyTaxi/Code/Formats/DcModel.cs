using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// One vertex: position, normal, texture coordinate (game space). A mode -3 draw stores a packed ARGB colour where the
/// normal's y would be; <see cref="Color"/> is white elsewhere.
/// </summary>
readonly record struct DcVertex( Vector3 Position, Vector3 Normal, Vector2 Uv, uint Color = 0xFFFFFFFF );

/// <summary>
/// One draw of a model: a PowerVR TA polygon header (the parameter control word, ISP/TSP and TSP instruction words,
/// texture control word), the game's texture number and lighting mode, its colours, then triangle strips.
/// </summary>
sealed class DcMesh
{
	public uint Pcw, Isp, Tsp, Tcw;
	/// <summary>Bounding sphere (game space): centre and radius.</summary>
	public Vector3 Center;
	public float Radius;
	/// <summary>Texture number within the model's texture table (the stage's or the common one), or -1 for none.</summary>
	public int Texture;
	/// <summary>
	/// Lighting mode (FUN_00497A30, FUN_00407770): 0 lit; above 0 lit with a specular power of ten times it; -1 the face
	/// colour alone; -3 the vertices' own colours alone.
	/// </summary>
	public int Mode;
	/// <summary>Nine floats after the mode: [0] ambient factor, [1..4] face colour A,R,G,B, [5..8] specular colour A,R,G,B.</summary>
	public float[] Colors = new float[9];
	/// <summary>Triangles as (a, b, c, doubleSided), wound so that a, b, c turn clockwise seen from the front in game space.</summary>
	public List<(DcVertex A, DcVertex B, DcVertex C, bool DoubleSided)> Triangles = new();

	/// <summary>TA list type: 0 opaque, 2 translucent, 4 punch-through.</summary>
	public int ListType => (int)(Pcw >> 24) & 7;
	public bool Textured => (Pcw & 8) != 0;
	/// <summary>TSP flip and clamp bits: flip U, flip V, clamp U, clamp V.</summary>
	public bool FlipU => (Tsp & (1u << 18)) != 0;
	public bool FlipV => (Tsp & (1u << 17)) != 0;
	public bool ClampU => (Tsp & (1u << 16)) != 0;
	public bool ClampV => (Tsp & (1u << 15)) != 0;
	/// <summary>TSP filter mode 0: point sampling (1 is bilinear, 2-3 trilinear).</summary>
	public bool PointFilter => ((Tsp >> 13) & 3) == 0;
	/// <summary>
	/// TSP texture mode: 0 the texture alone, 1 and 3 times the colour, 2 over the colour by its alpha (a car's glass and
	/// trim over its paint). In 0 and 2 the texture's alpha doesn't make the draw see-through.
	/// </summary>
	public int TextureMode => (int)(Tsp >> 6) & 3;
	public int SrcBlend => (int)(Tsp >> 29);
	public int DstBlend => (int)(Tsp >> 26) & 7;
}

/// <summary>
/// A Crazy Taxi model, as stored in polDC*.bin (back to back) and in each Binc*.afs entry. Read from the data and
/// checked against the GameCube release's named shapes (vertex counts and texture lists agree):
///
/// <code>
/// u32 1, u32 ?, f32 centre[3], f32 radius
/// meshes until a zero word:
///   u32 pcw, isp, tsp, tcw          PowerVR TA polygon header
///   f32 centre[3], radius
///   i32 texture, i32 mode
///   f32 colours[9]
///   u32 size                        bytes of strips that follow
///   strips: u32 flags, u32 count, count items
///     flags &amp; 8: a triangle list, count triangles (3 items each); else a strip of count items
///     flags &amp; 0x40: smooth shaded; without it a strip's triangle has its last vertex's normal all over (FUN_00407770)
///     flags &amp; 3: 1 both sides, 2 front = even triangles clockwise, 3 the other way round
///     item: 32-byte vertex (f32 position[3], normal[3], uv[2]), or an 8-byte reference to an earlier vertex
///           (0x5....... then a byte offset from the end of the reference)
/// u32 0, u32 ?
/// </code>
/// </summary>
sealed class DcModel
{
	public Vector3 Center;
	public float Radius;
	public List<DcMesh> Meshes = new();
	/// <summary>Byte offset just past the model.</summary>
	public int End;

	public static DcModel Read( ReadOnlySpan<byte> data, int offset )
	{
		var m = new DcModel();
		int o = offset;
		m.Center = ReadVec( data, o + 8 );
		m.Radius = F( data, o + 20 );
		o += 24;
		while ( true )
		{
			uint pcw = U( data, o );
			if ( pcw == 0 ) { o += 8; break; }
			if ( pcw >> 29 != 4 ) throw new InvalidDataException( $"Bad polygon header 0x{pcw:X8} at 0x{o:X}" );
			var mesh = new DcMesh
			{
				Pcw = pcw,
				Isp = U( data, o + 4 ),
				Tsp = U( data, o + 8 ),
				Tcw = U( data, o + 12 ),
				Center = ReadVec( data, o + 16 ),
				Radius = F( data, o + 28 ),
				Texture = BinaryPrimitives.ReadInt32LittleEndian( data[(o + 32)..] ),
				Mode = BinaryPrimitives.ReadInt32LittleEndian( data[(o + 36)..] ),
			};
			for ( int i = 0; i < 9; i++ ) mesh.Colors[i] = F( data, o + 40 + 4 * i );
			int size = BinaryPrimitives.ReadInt32LittleEndian( data[(o + 76)..] );
			int p = o + 80, end = p + size;
			if ( size < 0 || end > data.Length ) throw new InvalidDataException( $"Mesh at 0x{o:X} runs past the data" );
			var items = new List<DcVertex>();
			while ( p < end )
			{
				uint flags = U( data, p );
				int count = (int)U( data, p + 4 );
				p += 8;
				bool list = (flags & 8) != 0;
				int n = list ? count * 3 : count;
				items.Clear();
				for ( int i = 0; i < n; i++ )
				{
					if ( p + 8 > end ) throw new InvalidDataException( $"Strip at 0x{p:X} runs past its mesh" );
					if ( U( data, p ) >> 28 == 5 )
					{
						int target = p + 8 + BinaryPrimitives.ReadInt32LittleEndian( data[(p + 4)..] );
						if ( target < offset || target + 32 > p ) throw new InvalidDataException( $"Vertex reference at 0x{p:X} points outside the model" );
						items.Add( ReadVertex( data, target, mesh.Mode ) );
						p += 8;
					}
					else
					{
						items.Add( ReadVertex( data, p, mesh.Mode ) );
						p += 32;
					}
				}
				int cull = (int)(flags & 3);
				bool flat = (flags & 0x40) == 0;
				if ( list )
				{
					for ( int i = 0; i + 2 < items.Count; i += 3 ) AddTriangle( mesh, items[i], items[i + 1], items[i + 2], cull );
				}
				else
				{
					for ( int i = 0; i + 2 < items.Count; i++ )
					{
						var (v0, v1, v2) = (items[i], items[i + 1], items[i + 2]);
						if ( flat ) { v0 = v0 with { Normal = v2.Normal }; v1 = v1 with { Normal = v2.Normal }; }
						// Every other triangle of a strip turns the other way
						if ( (i & 1) == 0 ) AddTriangle( mesh, v0, v1, v2, cull );
						else AddTriangle( mesh, v1, v0, v2, cull );
					}
				}
			}
			if ( p != end ) throw new InvalidDataException( $"Mesh at 0x{o:X} overruns its size" );
			m.Meshes.Add( mesh );
			o = end;
		}
		m.End = o;
		return m;
	}

	/// <summary>
	/// Cull mode 2 draws a triangle whose corners turn one way, 3 the other; 1 draws both sides. Stored here as
	/// clockwise-from-the-front (mode 2's order).
	/// </summary>
	static void AddTriangle( DcMesh mesh, DcVertex a, DcVertex b, DcVertex c, int cull )
	{
		if ( a.Position == b.Position || b.Position == c.Position || a.Position == c.Position ) return;
		if ( cull == 3 ) (b, c) = (c, b);
		else if ( cull != 2 )
		{
			// Both sides: face the side the normals give
			var n = a.Normal + b.Normal + c.Normal;
			if ( Vector3.Dot( Vector3.Cross( b.Position - a.Position, c.Position - a.Position ), n ) > 0 ) (b, c) = (c, b);
		}
		mesh.Triangles.Add( (a, b, c, cull != 2 && cull != 3) );
	}

	static DcVertex ReadVertex( ReadOnlySpan<byte> d, int o, int mode )
	{
		var uv = new Vector2( F( d, o + 24 ), F( d, o + 28 ) );
		return mode == -3 ? new( ReadVec( d, o ), new Vector3( 0, 1, 0 ), uv, U( d, o + 16 ) ) : new( ReadVec( d, o ), ReadVec( d, o + 12 ), uv );
	}

	static Vector3 ReadVec( ReadOnlySpan<byte> d, int o ) => new( F( d, o ), F( d, o + 4 ), F( d, o + 8 ) );
	static float F( ReadOnlySpan<byte> d, int o ) => BinaryPrimitives.ReadSingleLittleEndian( d[o..] );
	static uint U( ReadOnlySpan<byte> d, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( d[o..] );

	/// <summary>Every model in a polDC file, by byte offset.</summary>
	public static List<int> ListOffsets( ReadOnlySpan<byte> data )
	{
		var list = new List<int>();
		int o = 0;
		while ( o + 24 <= data.Length )
		{
			if ( BinaryPrimitives.ReadUInt32LittleEndian( data[o..] ) == 0 ) break;
			list.Add( o );
			o = Read( data, o ).End;
		}
		return list;
	}
}
