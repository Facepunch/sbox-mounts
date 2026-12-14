using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Quake.BSP;

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly struct Plane
{
	public readonly Vector3 Normal;
	public readonly float Distance;
	public readonly int Type;
}

internal readonly record struct MipTexture( string Name, int Width, int Height, byte[] Pixels );

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly struct TexInfo
{
	public readonly Vector3 S;
	public readonly float OffsetS;
	public readonly Vector3 T;
	public readonly float OffsetT;
	public readonly uint MipTex;
	public readonly uint Flags;
}

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly record struct Face(
	uint Plane, uint PlaneSide, uint FirstEdge, uint EdgeCount, uint TextureInfo,
	byte Style0, byte Style1, byte Style2, byte Style3, int LightmapOffset )
{
	public byte Style( int slot ) => slot switch { 0 => Style0, 1 => Style1, 2 => Style2, _ => Style3 };
}

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly record struct Edge( uint Vertex0, uint Vertex1 );

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly struct Model
{
	public readonly Vector3 Mins;
	public readonly Vector3 Maxs;
	public readonly Vector3 Origin;

	public readonly uint HeadNode0;
	public readonly uint HeadNode1;
	public readonly uint HeadNode2;
	public readonly uint HeadNode3;

	public readonly int VisLeafCount;
	public readonly int FirstFace;
	public readonly int FaceCount;
}

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly record struct Lump( long Offset, int Length )
{
	public int Count( int stride )
	{
		if ( Length % stride != 0 ) throw new InvalidDataException( $"Incomplete {stride}-byte BSP record at lump offset {Offset}." );
		return Length / stride;
	}
}

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal readonly struct Header
{
	public readonly int Version;

	public readonly Lump Entities;
	public readonly Lump Planes;
	public readonly Lump Textures;
	public readonly Lump Vertices;
	public readonly Lump Nodes;
	public readonly Lump TexInfo;
	public readonly Lump Faces;
	public readonly Lump Lighting;
	public readonly Lump Leafs;
	public readonly Lump Edges;
	public readonly Lump SurfEdges;
	public readonly Lump Models;

	public Header( BinaryReader reader, long length )
	{
		long start = reader.BaseStream.Position;
		if ( length < 124 ) throw new InvalidDataException( "Truncated BSP header." );
		Lump Read()
		{
			int offset = reader.ReadInt32(), size = reader.ReadInt32();
			if ( offset < 0 || size < 0 || (long)offset + size > length )
				throw new InvalidDataException( $"BSP lump at {offset} with length {size} exceeds the file." );
			return new( start + offset, size );
		}
		Version = reader.ReadInt32();
		Entities = Read();
		Planes = Read();
		Textures = Read();
		Vertices = Read();
		Read(); // Visibility
		Nodes = Read();
		TexInfo = Read();
		Faces = Read();
		Lighting = Read();
		Read(); // ClipNodes
		Leafs = Read();
		Read(); // MarkSurfaces
		Edges = Read();
		SurfEdges = Read();
		Models = Read();
	}
}

internal partial class File
{
	private Header Header { get; }
	public Plane[] Planes { get; private set; }
	public MipTexture[] Textures { get; private set; }
	public Vector3[] Vertices { get; private set; }
	public TexInfo[] TexInfos { get; private set; }
	public Face[] Faces { get; private set; }
	public Edge[] Edges { get; private set; }
	public int[] SurfEdges { get; private set; }
	public Model[] Models { get; private set; }
	public byte[] LightmapData { get; private set; }
	public List<Entity> Entities { get; private set; } = [];

	public File( Stream stream, long length, bool readLiquids )
	{
		using var reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );

		Header = new Header( reader, length );

		bool bsp2 = Header.Version switch
		{
			29 => false,
			Bsp2Magic or Bsp2psbMagic => true,
			_ => throw new ArgumentException( "Not a Quake 1 BSP file" )
		};

		Planes = ReadLump<Plane>( stream, Header.Planes );
		Vertices = ReadLump<Vector3>( stream, Header.Vertices );
		TexInfos = ReadLump<TexInfo>( stream, Header.TexInfo );
		Faces = bsp2 ? ReadLump<Face>( stream, Header.Faces ) : ReadClassicFaces( stream );
		Edges = bsp2 ? ReadLump<Edge>( stream, Header.Edges ) : ReadClassicEdges( stream );
		SurfEdges = ReadLump<int>( stream, Header.SurfEdges );
		Models = ReadLump<Model>( stream, Header.Models );
		if ( readLiquids && Models.Length > 0 ) ReadLiquids( stream );

		LoadTextures( reader );
		LightmapData = ReadBytes( stream, Header.Lighting );
		ParseEntities( Encoding.UTF8.GetString( ReadBytes( stream, Header.Entities ) ) );
	}

	private static byte[] ReadBytes( Stream stream, Lump lump )
	{
		var bytes = new byte[lump.Length];
		stream.Position = lump.Offset;
		stream.ReadExactly( bytes );
		return bytes;
	}

	private void LoadTextures( BinaryReader reader )
	{
		var lumpInfo = Header.Textures;

		reader.BaseStream.Seek( lumpInfo.Offset, SeekOrigin.Begin );
		if ( lumpInfo.Length == 0 ) { Textures = []; return; }
		if ( lumpInfo.Length < 4 ) throw new InvalidDataException( "Truncated BSP texture directory." );
		var textureCount = reader.ReadInt32();
		if ( textureCount < 0 || textureCount > (lumpInfo.Length - 4) / 4 )
			throw new InvalidDataException( "Invalid BSP texture directory." );

		var offsets = new int[textureCount];
		for ( int i = 0; i < offsets.Length; i++ ) offsets[i] = reader.ReadInt32();

		Textures = new MipTexture[textureCount];
		for ( int i = 0; i < offsets.Length; i++ )
		{
			var offset = offsets[i];
			if ( offset < 0 )
			{
				Textures[i] = new( $"__missing_{i}", 1, 1, [0] );
				continue;
			}
			if ( offset > lumpInfo.Length - 40 )
				throw new InvalidDataException( "BSP texture header exceeds texture lump." );

			reader.BaseStream.Position = (long)lumpInfo.Offset + offset;
			var bytes = reader.ReadBytes( 16 );
			var end = Array.IndexOf( bytes, (byte)0 );
			var name = Encoding.Latin1.GetString( bytes, 0, end < 0 ? bytes.Length : end );
			var width = reader.ReadInt32();
			var height = reader.ReadInt32();
			var pixelOffset = reader.ReadUInt32();
			long count = (long)width * height;
			if ( width <= 0 || height <= 0 || count > int.MaxValue / 4 || pixelOffset < 0 || (long)offset + pixelOffset + count > lumpInfo.Length )
				throw new InvalidDataException( $"Invalid BSP texture dimensions or offset for '{name}'." );

			reader.BaseStream.Position = (long)lumpInfo.Offset + offset + pixelOffset;
			var pixels = new byte[(int)count];
			reader.BaseStream.ReadExactly( pixels );
			Textures[i] = new( name, width, height, pixels );
		}
	}

	private const int Bsp2Magic = 0x32505342;   // "BSP2"
	private const int Bsp2psbMagic = 0x42535032; // "2PSB"

	private Edge[] ReadClassicEdges( Stream stream )
	{
		var lump = Header.Edges;
		var count = lump.Count( 4 );
		var edges = new Edge[count];

		using var bs = ByteStream.CreateReader( ReadBytes( stream, lump ) );

		for ( var i = 0; i < count; ++i )
		{
			edges[i] = new Edge( bs.Read<ushort>(), bs.Read<ushort>() );
		}

		return edges;
	}

	private Face[] ReadClassicFaces( Stream stream )
	{
		var lump = Header.Faces;
		var count = lump.Count( 20 );
		var faces = new Face[count];

		using var bs = ByteStream.CreateReader( ReadBytes( stream, lump ) );

		for ( var i = 0; i < count; ++i )
		{
			var plane = bs.Read<ushort>();
			var side = bs.Read<ushort>();
			var firstEdge = bs.Read<uint>();
			var edgeCount = bs.Read<ushort>();
			var texInfo = bs.Read<ushort>();

			var style0 = bs.Read<byte>();
			var style1 = bs.Read<byte>();
			var style2 = bs.Read<byte>();
			var style3 = bs.Read<byte>();
			var lightmapOffset = bs.Read<int>();

			faces[i] = new Face( plane, side, firstEdge, edgeCount, texInfo, style0, style1, style2, style3, lightmapOffset );
		}

		return faces;
	}

	private static T[] ReadLump<T>( Stream stream, Lump lump ) where T : unmanaged
	{
		var items = new T[lump.Count( Unsafe.SizeOf<T>() )];
		using var reader = ByteStream.CreateReader( ReadBytes( stream, lump ) );
		for ( int i = 0; i < items.Length; i++ ) items[i] = reader.Read<T>();
		return items;
	}

	private void ParseEntities( string content )
	{
		var text = content.AsSpan();
		var end = text.IndexOf( '\0' );
		if ( end >= 0 ) text = text[..end];

		var keys = new HashSet<string>( StringComparer.Ordinal ).GetAlternateLookup<ReadOnlySpan<char>>();
		var fields = new KeyValuePair<string, string>[text.Count( '"' ) / 4];
		int firstField = -1, nextField = 0;
		string key = null;
		while ( !(text = text.TrimStart()).IsEmpty )
		{
			switch ( text[0] )
			{
				case '{':
					firstField = nextField;
					key = null;
					break;
				case '}':
					if ( firstField >= 0 ) Entities.Add( new Entity( fields.AsMemory( firstField, nextField - firstField ) ) );
					firstField = -1;
					break;
				case '"':
					text = text[1..];
					var quote = text.IndexOf( '"' );
					if ( quote < 0 ) return;
					if ( firstField >= 0 )
					{
						if ( key is null )
						{
							var field = text[..quote].Trim();
							if ( !keys.TryGetValue( field, out key ) )
							{
								key = field.ToString();
								keys.Set.Add( key );
							}
						}
						else
						{
							fields[nextField++] = new( key, text[..quote].ToString() );
							key = null;
						}
					}
					text = text[quote..];
					break;
				case '/' when text.StartsWith( "//" ):
					var newline = text.IndexOfAny( '\r', '\n' );
					if ( newline < 0 ) return;
					text = text[newline..];
					continue;
			}
			text = text[1..];
		}
	}
}
