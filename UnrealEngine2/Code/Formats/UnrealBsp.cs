using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed partial class UnrealBsp
{
	internal readonly record struct Node( int FirstVertex, int Surface, int VertexCount, int Section, int FirstRenderVertex, byte BackZone, byte FrontZone, Vector3 Normal, float Distance, int Back, int Front );
	internal readonly record struct RenderVertex( Vector3 Position, Vector2 UV, Vector2 LightmapUV, Vector3 Normal );
	internal sealed record Section( RenderVertex[] Vertices, int Material, uint Flags, int LightmapTexture );
	internal readonly record struct Surface( int Material, uint Flags, int Origin, int Normal, int TextureU, int TextureV );

	public Vector3[] Vectors { get; }
	public Vector3[] Points { get; }
	public Node[] Nodes { get; }
	public Surface[] Surfaces { get; }
	public int[] Vertices { get; }
	public Section[] Sections { get; }
	public LightmapAtlas[] Lightmaps { get; }
	readonly int[] zoneActors;

	public UnrealBsp( Stream stream, UnrealPackage package, UnrealPackage.Export model )
	{
		using var reader = new ExportReader( stream, package, model );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		reader.Skip( 41 ); // Primitive bounding box and sphere.
		Vectors = reader.ReadArray( 12, reader.ReadVector );
		Points = reader.ReadArray( 12, reader.ReadVector );
		Nodes = reader.ReadArray( 1, () => ReadNode( reader ) );
		Surfaces = reader.ReadArray( 1, () => ReadSurface( reader ) );
		Vertices = reader.ReadArray( 2, () =>
		{
			int point = reader.ReadIndex();
			reader.ReadIndex(); // Shared edge.
			return point;
		} );
		reader.ReadInt32(); // Number of shared sides.
		int zones = reader.ReadInt32();
		if ( zones < 0 || zones > 256 ) throw new InvalidDataException( "Invalid BSP zone count." );
		zoneActors = new int[zones];
		for ( int i = 0; i < zones; i++ )
		{
			zoneActors[i] = reader.ReadIndex();
			reader.Skip( reader.ReadInt32() ); // Connectivity.
			reader.Skip( reader.ReadInt32() ); // Visibility.
			reader.Skip( 4 );
		}
		reader.ReadIndex(); // Editor polygons.
		reader.SkipArray( 25 ); // Bounds.
		reader.SkipArray( 4 ); // Leaf hulls.
		int leaves = reader.ReadIndex();
		if ( leaves < 0 || leaves > (reader.End - stream.Position) / 11 ) throw new InvalidDataException( "Invalid BSP leaves." );
		for ( int i = 0; i < leaves; i++ )
		{
			reader.ReadIndex();
			reader.ReadIndex();
			reader.ReadIndex();
			reader.Skip( 8 );
		}
		int lights = reader.ReadIndex();
		if ( lights < 0 || lights > reader.End - stream.Position ) throw new InvalidDataException( "Invalid BSP lights." );
		for ( int i = 0; i < lights; i++ ) reader.ReadIndex();
		reader.Skip( 8 ); // Root outside and linked flags.
		Sections = reader.ReadArray( 18, () =>
		{
			var vertices = reader.ReadPackedArray( 40, b => new RenderVertex(
				new( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ), ReadSingleLittleEndian( b[8..] ) ),
				new( ReadSingleLittleEndian( b[12..] ), ReadSingleLittleEndian( b[16..] ) ),
				new( ReadSingleLittleEndian( b[20..] ), ReadSingleLittleEndian( b[24..] ) ),
				new( ReadSingleLittleEndian( b[28..] ), ReadSingleLittleEndian( b[32..] ), ReadSingleLittleEndian( b[36..] ) ) ) );
			reader.Skip( 4 ); // Stream revision.
			int material = reader.ReadIndex();
			uint flags = reader.ReadUInt32();
			reader.Skip( 4 ); // Node count.
			return new Section( vertices, material, flags, reader.ReadInt32() );
		} );
		Lightmaps = ReadLightmaps( reader, package );
	}

	internal sealed record LightmapAtlas( int Width, int Height, Mip Full, Mip Half )
	{
		public byte[] Generated { get; init; }

		public byte[] ReadPixels( Stream stream )
		{
			if ( Generated is not null ) return Generated;
			var bytes = new byte[checked(Full.Length + Half.Length)];
			// The texture builder takes the smallest mip first.
			stream.Position = Half.Offset;
			stream.ReadExactly( bytes.AsSpan( 0, Half.Length ) );
			stream.Position = Full.Offset;
			stream.ReadExactly( bytes.AsSpan( Half.Length ) );
			return bytes;
		}
	}

	internal readonly record struct Mip( long Offset, int Length );

	LightmapAtlas[] ReadLightmaps( ExportReader reader, UnrealPackage package )
	{
		int patches = reader.ReadIndex();
		if ( patches < 0 || patches > (reader.End - reader.BaseStream.Position) / 113 ) throw new InvalidDataException( "Invalid BSP lightmap count." );
		var offsets = new long[patches];
		for ( int i = 0; i < patches; i++ )
		{
			offsets[i] = reader.BaseStream.Position;
			for ( int j = 0; j < 7; j++ ) reader.ReadIndex();
			reader.Skip( 100 ); // Mapping matrix, base point and axes.
			int lights = reader.ReadIndex();
			if ( lights < 0 || lights > (reader.End - reader.BaseStream.Position) / 30 ) throw new InvalidDataException( "Invalid BSP light masks." );
			for ( int j = 0; j < lights; j++ )
			{
				reader.ReadIndex();
				reader.SkipArray( 1 );
				reader.Skip( 28 );
			}
			reader.ReadIndex(); // Level.
			reader.Skip( 4 );
		}
		PatchLighting lighting = null;
		return reader.ReadArray( 26, () =>
		{
			reader.ReadIndex(); // Level.
			long patchList = reader.BaseStream.Position;
			reader.SkipArray( 4 ); // Patch indices.
			reader.Skip( 12 ); // Cache ID and revision.
			var first = ReadMip();
			var second = ReadMip();
			byte format = reader.ReadByte();
			int width = reader.ReadInt32(), height = reader.ReadInt32();
			reader.Skip( 4 );
			if ( first.Length == 0 && second.Length == 0 )
			{
				long end = reader.BaseStream.Position;
				reader.BaseStream.Position = patchList;
				var indices = reader.ReadArray( 4, reader.ReadInt32 );
				lighting ??= new PatchLighting( this, package, zoneActors );
				var atlas = lighting.Build( reader, offsets, indices );
				reader.BaseStream.Position = end;
				return atlas;
			}
			if ( format != 3 || width < 4 || height < 4 || first.Length != BlockBytes( width, height ) || second.Length != BlockBytes( width / 2, height / 2 ) )
				throw new InvalidDataException( "Invalid static BSP lightmap texture." );
			return new LightmapAtlas( width, height, first, second );
		} );

		Mip ReadMip()
		{
			int end = reader.ReadInt32();
			int length = reader.ReadIndex();
			var mip = new Mip( reader.BaseStream.Position, length );
			reader.Skip( length );
			if ( reader.BaseStream.Position != end ) throw new InvalidDataException( "Invalid BSP lightmap mip boundary." );
			return mip;
		}

		static long BlockBytes( int w, int h ) => ((w + 3L) / 4) * ((h + 3L) / 4) * 8;
	}

	public byte ZoneAt( Vector3 point )
	{
		int index = 0;
		for ( int depth = 0; (uint)index < Nodes.Length && depth < Nodes.Length; depth++ )
		{
			ref readonly var node = ref Nodes[index];
			bool front = Vector3.Dot( node.Normal, point ) >= node.Distance;
			index = front ? node.Front : node.Back;
			if ( index == -1 ) return front ? node.FrontZone : node.BackZone;
		}
		return 0;
	}

	static Node ReadNode( ExportReader reader )
	{
		var normal = reader.ReadVector();
		float distance = reader.ReadSingle();
		reader.Skip( reader.ReadInt32() ); // Zone mask.
		reader.ReadByte(); // Node flags.
		int first = reader.ReadIndex();
		int surface = reader.ReadIndex();
		int backNode = reader.ReadIndex(), frontNode = reader.ReadIndex();
		for ( int i = 0; i < 3; i++ ) reader.ReadIndex(); // Coplanar node and bounds.
		reader.Skip( 32 ); // Two bounding spheres.
		byte back = reader.ReadByte(), front = reader.ReadByte();
		int count = reader.ReadByte();
		reader.Skip( 8 ); // Leaves.
		int section = reader.ReadInt32();
		int vertex = reader.ReadInt32();
		reader.Skip( 4 ); // Lightmap.
		return new( first, surface, count, section, vertex, back, front, normal, distance, backNode, frontNode );
	}

	static Surface ReadSurface( ExportReader reader )
	{
		var surface = new Surface( reader.ReadIndex(), reader.ReadUInt32(), reader.ReadIndex(),
			reader.ReadIndex(), reader.ReadIndex(), reader.ReadIndex() );
		reader.ReadIndex(); // Source brush polygon.
		reader.ReadIndex(); // Brush actor.
		reader.Skip( 20 ); // Plane and lightmap scale.
		return surface;
	}
}
