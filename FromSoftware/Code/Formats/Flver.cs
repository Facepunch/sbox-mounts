using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>
/// FLVER2, the game's model format. Only the most detailed faces are read.
/// </summary>
sealed class Flver
{
	/// <summary>A texture, and the area of the game it was filed under if it belongs to one: m18</summary>
	public readonly record struct TextureSlot( string Type, string Name, string Area );
	public sealed record Material( string Name, string Shader, TextureSlot[] Textures );
	public sealed record Bone( string Name, int Parent, Numerics.Matrix4x4 World );

	public struct Vertex
	{
		public Numerics.Vector3 Position;
		public Numerics.Vector3 Normal;
		public Numerics.Vector4 Tangent;
		public Vector2 Uv, Uv2;

		/// <summary>The last set of coordinates, which is the one for baked light.</summary>
		public Vector2 LastUv;
		public Color32 Color;
		public (int A, int B, int C, int D) Bones;
		public Vector4 Weights;
	}

	public sealed record Mesh( int Material, bool TwoSided, Vertex[] Vertices, int[] Indices );

	/// <summary>A marked point, such as where someone starts to climb. Several can have the same number.</summary>
	public readonly record struct Marker( int Number, Numerics.Vector3 Position );

	public Material[] Materials { get; private init; }
	public Bone[] Bones { get; private init; }
	public List<Mesh> Meshes { get; } = [];
	public List<Marker> Markers { get; } = [];

	const int HeaderSize = 0x80;
	const int MarkerSize = 0x40;
	const float UvScale = 1f / 1024;

	/// <summary>Faces for lower levels of detail, or for motion blur.</summary>
	const uint AlternateFaces = 0xFF000000;

	public static bool IsFlver( ArchiveData data, long start, long length ) =>
		length >= HeaderSize && data.Slice( start, 6 ).SequenceEqual( "FLVER\0"u8 );

	/// <summary>Whether it is a model with no meshes, from its header alone.</summary>
	public static bool IsEmpty( ArchiveData data, long start, long length ) => IsFlver( data, start, length ) && data.Int32( start + 0x20 ) == 0;

	/// <summary>Whether a model has a marker with this number, without reading the rest of it.</summary>
	public static bool HasMarker( ArchiveData data, long start, long length, int number )
	{
		if ( !IsFlver( data, start, length ) ) return false;
		var count = data.Int32( start + 0x14 );
		if ( count < 0 || HeaderSize + (long)count * MarkerSize > length ) return false;
		for ( var i = 0; i < count; i++ )
			if ( data.Int16( start + HeaderSize + i * (long)MarkerSize + 0x1C ) == number ) return true;
		return false;
	}

	public static Flver Read( ArchiveData file, long start, long length )
	{
		if ( !IsFlver( file, start, length ) || file.Byte( start + 6 ) != 'L' )
			throw new InvalidDataException( "Not a little-endian FLVER" );

		// Copy out so that every offset is relative to the model and checked against its own end
		using var data = ArchiveData.Open( new MemoryStream( file.Slice( start, length ).ToArray() ) );

		var version = data.UInt32( 0x08 );
		if ( version is not (0x2000C or 0x2000D) )
			throw new InvalidDataException( $"Unsupported FLVER version 0x{version:X}" );

		long dataOffset = data.UInt32( 0x0C );
		int dummyCount = Count( data, 0x14 ), materialCount = Count( data, 0x18 ), boneCount = Count( data, 0x1C );
		int meshCount = Count( data, 0x20 ), bufferCount = Count( data, 0x24 );
		int faceSetCount = Count( data, 0x50 ), layoutCount = Count( data, 0x54 ), textureCount = Count( data, 0x58 );
		var headerIndexSize = data.Byte( 0x48 );
		var unicode = data.Byte( 0x49 ) != 0;
		string Text( long offset ) => unicode ? data.WideString( offset ) : data.String( offset, data.Length );

		long materials = HeaderSize + dummyCount * (long)MarkerSize;
		long bones = materials + materialCount * 0x20L;
		long meshes = bones + boneCount * 0x80L;
		long faceSets = meshes + meshCount * 0x30L;
		long buffers = faceSets + faceSetCount * 0x20L;
		long layouts = buffers + bufferCount * 0x20L;
		long textures = layouts + layoutCount * 0x10L;
		data.Slice( textures, textureCount * 0x20L );

		var model = new Flver
		{
			Materials = new Material[materialCount],
			Bones = ReadBones( data, bones, boneCount, Text )
		};

		for ( var i = 0; i < dummyCount; i++ )
		{
			var entry = HeaderSize + i * (long)MarkerSize;
			int bone = data.Int16( entry + 0x1E );
			var position = data.Vector3( entry );
			model.Markers.Add( new Marker( data.Int16( entry + 0x1C ), (uint)bone < (uint)boneCount ? Numerics.Vector3.Transform( position, model.Bones[bone].World ) : position ) );
		}

		for ( var i = 0; i < materialCount; i++ )
		{
			var entry = materials + i * 0x20L;
			int count = data.Int32( entry + 0x08 ), first = data.Int32( entry + 0x0C );
			if ( count < 0 || first < 0 || (long)first + count > textureCount )
				throw new InvalidDataException( $"Invalid texture range in material {i}" );

			var slots = new TextureSlot[count];
			for ( var j = 0; j < count; j++ )
			{
				var slot = textures + (first + j) * 0x20L;
				var path = Text( data.UInt32( slot ) );
				slots[j] = new TextureSlot( Text( data.UInt32( slot + 0x04 ) ), FileName( path ), AreaOf( path ) );
			}

			model.Materials[i] = new Material( Text( data.UInt32( entry ) ), FileName( Text( data.UInt32( entry + 0x04 ) ) ), slots );
		}

		for ( var i = 0; i < meshCount; i++ )
		{
			var entry = meshes + i * 0x30L;
			var material = data.Int32( entry + 0x04 );
			if ( (uint)material >= (uint)materialCount ) continue;

			var skinned = data.Byte( entry ) != 0;
			var palette = ReadInts( data, data.UInt32( entry + 0x1C ), data.Int32( entry + 0x14 ) );
			var meshFaces = ReadInts( data, data.UInt32( entry + 0x24 ), data.Int32( entry + 0x20 ) );
			var meshBuffers = ReadInts( data, data.UInt32( entry + 0x2C ), data.Int32( entry + 0x28 ) );

			Vertex[] vertices = null;
			foreach ( var index in meshBuffers )
			{
				if ( (uint)index >= (uint)bufferCount ) throw new InvalidDataException( "Invalid vertex buffer index" );
				ReadVertices( data, buffers + index * 0x20L, layouts, layoutCount, dataOffset, ref vertices );
			}

			if ( vertices is not { Length: > 0 } ) continue;
			ResolveBones( vertices, skinned, palette, model.Bones );

			foreach ( var index in meshFaces )
			{
				if ( (uint)index >= (uint)faceSetCount ) throw new InvalidDataException( "Invalid face set index" );
				var faces = faceSets + index * 0x20L;
				if ( (data.UInt32( faces ) & AlternateFaces) != 0 ) continue;

				var indices = ReadIndices( data, faces, dataOffset, headerIndexSize, vertices.Length );
				if ( indices.Length > 0 )
					model.Meshes.Add( new Mesh( material, data.Byte( faces + 0x05 ) == 0, vertices, indices ) );
			}
		}

		return model;
	}

	static int Count( ArchiveData data, long offset )
	{
		var count = data.Int32( offset );
		return count is >= 0 and < 1 << 20 ? count : throw new InvalidDataException( $"Invalid FLVER count {count}" );
	}

	/// <summary>N:\FRPG\data\Model\map\m18\tex\m19_B_metal_00.tga belongs to m18, whatever its name says.</summary>
	static string AreaOf( string path )
	{
		var folders = path.Split( ['\\', '/'] );
		var map = Array.FindLastIndex( folders, x => x.Equals( "map", StringComparison.OrdinalIgnoreCase ) );
		return map >= 0 && map + 2 < folders.Length ? folders[map + 1] : null;
	}

	static string FileName( string path )
	{
		path = path[(path.LastIndexOfAny( ['\\', '/'] ) + 1)..];
		var dot = path.LastIndexOf( '.' );
		return dot < 0 ? path : path[..dot];
	}

	static int[] ReadInts( ArchiveData data, long offset, int count )
	{
		if ( count <= 0 ) return [];
		data.Slice( offset, count * 4L );
		var values = new int[count];
		for ( var i = 0; i < count; i++ ) values[i] = data.Int32( offset + i * 4L );
		return values;
	}

	static Bone[] ReadBones( ArchiveData data, long offset, int count, Func<long, string> text )
	{
		var bones = new Bone[count];
		for ( var i = 0; i < count; i++ )
		{
			var entry = offset + i * 0x80L;
			int parent = data.Int16( entry + 0x1C );
			var local = Space.Matrix( data.Vector3( entry ), Space.Euler( data.Vector3( entry + 0x10 ) ), data.Vector3( entry + 0x20 ) );
			if ( parent >= i ) parent = -1;
			bones[i] = new Bone( text( data.UInt32( entry + 0x0C ) ), parent, parent >= 0 ? local * bones[parent].World : local );
		}

		return bones;
	}

	static void ReadVertices( ArchiveData data, long buffer, long layouts, int layoutCount, long dataOffset, ref Vertex[] vertices )
	{
		int layoutIndex = data.Int32( buffer + 0x04 ), stride = data.Int32( buffer + 0x08 ), count = data.Int32( buffer + 0x0C );
		if ( (uint)layoutIndex >= (uint)layoutCount || stride <= 0 || count < 0 )
			throw new InvalidDataException( "Invalid vertex buffer" );

		var start = dataOffset + data.UInt32( buffer + 0x1C );
		data.Slice( start, (long)stride * count );
		vertices ??= new Vertex[count];
		if ( vertices.Length != count ) throw new InvalidDataException( "Vertex buffers differ in length" );

		var layout = layouts + layoutIndex * 0x10L;
		int members = data.Int32( layout );
		long firstMember = data.UInt32( layout + 0x0C );

		// Some layouts have a tangent that the vertices lack, or the other way around. Colors and texture coordinates always
		// come last, so how much the sizes differ tells where they are.
		long size = 0;
		for ( var m = 0; m < members; m++ )
			size = Math.Max( size, data.UInt32( firstMember + m * 0x14L + 0x04 ) + data.Int32( firstMember + m * 0x14L + 0x08 ) switch { 2 => 12, 22 or 26 => 8, _ => 4 } );
		var shift = stride - size;

		for ( var m = 0; m < members; m++ )
		{
			var member = firstMember + m * 0x14L;
			var offset = start + data.UInt32( member + 0x04 );
			var type = data.Int32( member + 0x08 );
			var semantic = data.Int32( member + 0x0C );
			var index = data.Int32( member + 0x10 );
			if ( semantic is 5 or 10 ) offset += shift;
			else if ( semantic == 6 && shift < 0 ) continue;
			if ( offset < start ) throw new InvalidDataException( "Vertices are smaller than their layout" );

			for ( var i = 0; i < count; i++ )
			{
				var at = offset + (long)i * stride;
				ref var vertex = ref vertices[i];
				switch ( semantic, type )
				{
					case (0, 2):
						vertex.Position = data.Vector3( at );
						break;
					case (1, 26):
						vertex.Weights = new Vector4( data.Int16( at ), data.Int16( at + 2 ), data.Int16( at + 4 ), data.Int16( at + 6 ) ) / 32767f;
						break;
					case (2, 17):
						vertex.Bones = (data.Byte( at ), data.Byte( at + 1 ), data.Byte( at + 2 ), data.Byte( at + 3 ));
						break;
					case (3, 19):
						vertex.Normal = new( Signed( data.Byte( at ) ), Signed( data.Byte( at + 1 ) ), Signed( data.Byte( at + 2 ) ) );
						break;
					case (5, 21) when index == 0:
						vertex.Uv = vertex.LastUv = new Vector2( data.Int16( at ), data.Int16( at + 2 ) ) * UvScale;
						break;
					case (5, 22) when index == 0:
						vertex.Uv = new Vector2( data.Int16( at ), data.Int16( at + 2 ) ) * UvScale;
						vertex.Uv2 = vertex.LastUv = new Vector2( data.Int16( at + 4 ), data.Int16( at + 6 ) ) * UvScale;
						break;
					case (5, 21):
						vertex.LastUv = new Vector2( data.Int16( at ), data.Int16( at + 2 ) ) * UvScale;
						break;
					case (5, 22):
						vertex.LastUv = new Vector2( data.Int16( at + 4 ), data.Int16( at + 6 ) ) * UvScale;
						break;
					case (6, 19):
						vertex.Tangent = new( Signed( data.Byte( at ) ), Signed( data.Byte( at + 1 ) ), Signed( data.Byte( at + 2 ) ), Signed( data.Byte( at + 3 ) ) );
						break;
					case (10, 19):
						vertex.Color = new Color32( data.Byte( at ), data.Byte( at + 1 ), data.Byte( at + 2 ), data.Byte( at + 3 ) );
						break;
				}
			}
		}
	}

	static float Signed( byte value ) => (value - 127) / 127f;

	/// <summary>Turns mesh palette indices into model bones, and moves rigid meshes out of bone space.</summary>
	static void ResolveBones( Vertex[] vertices, bool skinned, int[] palette, Bone[] bones )
	{
		int Resolve( int index )
		{
			var bone = index < palette.Length ? palette[index] : 0;
			return (uint)bone < (uint)bones.Length ? bone : 0;
		}

		for ( var i = 0; i < vertices.Length; i++ )
		{
			ref var vertex = ref vertices[i];
			vertex.Bones = (Resolve( vertex.Bones.A ), Resolve( vertex.Bones.B ), Resolve( vertex.Bones.C ), Resolve( vertex.Bones.D ));
			if ( skinned ) continue;

			vertex.Weights = new Vector4( 1, 0, 0, 0 );
			if ( vertex.Bones.A >= bones.Length ) continue;

			var world = bones[vertex.Bones.A].World;
			var tangent = Numerics.Vector3.TransformNormal( new( vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z ), world );
			vertex.Position = Numerics.Vector3.Transform( vertex.Position, world );
			vertex.Normal = Numerics.Vector3.TransformNormal( vertex.Normal, world );
			vertex.Tangent = new( tangent, vertex.Tangent.W );
		}
	}

	static int[] ReadIndices( ArchiveData data, long faces, long dataOffset, int headerIndexSize, int vertexCount )
	{
		var strip = data.Byte( faces + 0x04 ) != 0;
		int count = data.Int32( faces + 0x08 );
		var start = dataOffset + data.UInt32( faces + 0x0C );
		var size = headerIndexSize != 0 ? headerIndexSize : data.Int32( faces + 0x18 );
		if ( size is not (16 or 32) || count < 0 ) throw new InvalidDataException( "Unsupported face indices" );
		data.Slice( start, (long)count * (size / 8) );

		int Index( int i ) => size == 16 ? data.UInt16( start + i * 2L ) : data.Int32( start + i * 4L );

		var indices = new List<int>( strip ? count * 3 : count );
		void Add( int a, int b, int c )
		{
			if ( a == b || b == c || a == c ) return;
			if ( (uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount ) return;
			// Converting to s&box space mirrors the model, which reverses the winding
			indices.Add( a );
			indices.Add( b );
			indices.Add( c );
		}

		if ( !strip )
		{
			for ( var i = 0; i + 2 < count; i += 3 ) Add( Index( i ), Index( i + 1 ), Index( i + 2 ) );
			return indices.ToArray();
		}

		// 0xFFFF restarts the strip, and with it the alternating winding
		var flip = false;
		for ( var i = 0; i + 2 < count; i++ )
		{
			int a = Index( i ), b = Index( i + 1 ), c = Index( i + 2 );
			if ( a == 0xFFFF || b == 0xFFFF || c == 0xFFFF )
			{
				flip = false;
				continue;
			}

			if ( flip ) Add( b, a, c );
			else Add( a, b, c );
			flip = !flip;
		}

		return indices.ToArray();
	}
}
