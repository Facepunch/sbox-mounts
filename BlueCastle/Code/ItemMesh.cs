using System;
using System.Collections.Generic;
using System.IO;

namespace BlueCastle;

internal readonly record struct VertexStream( int Offset, int End, int Stride, int Format )
{
	internal int Address( int index, int bytes )
	{
		long start = Offset + (long)index * Stride;
		if ( index < 0 || start < 0 || start > End - bytes )
			throw new InvalidDataException( "Vertex outside combined buffer" );
		return (int)start;
	}
}

internal sealed record Draw( string Texture, VertexStream Position, VertexStream Normal, VertexStream Uv, int Start, int Base, int Count, bool Strip )
{
	internal string Shape { get; init; }

	internal (float X, float Y, float Z) Point( byte[] data, int index )
	{
		int p = Position.Address( index, 12 );
		return (BitConverter.ToSingle( data, p ), BitConverter.ToSingle( data, p + 4 ), BitConverter.ToSingle( data, p + 8 ));
	}

	internal (float X, float Y, float Z) Direction( byte[] data, int index )
	{
		bool packed = Normal.Format == 13;
		int p = Normal.Address( index, packed ? 8 : 12 );
		float Read( int i ) => packed ? BitConverter.ToInt16( data, p + 2 * i ) / 32767f : BitConverter.ToSingle( data, p + 4 * i );
		return (Read( 0 ), Read( 1 ), Read( 2 ));
	}

	internal (float U, float V) TexCoord( byte[] data, int index )
	{
		int p = Uv.Address( index, Uv.Format is 1 or 16 ? 8 : 4 );
		float Read( int i ) => Uv.Format switch
		{
			15 => (float)BitConverter.ToHalf( data, p + 2 * i ),
			37 => Math.Max( -1f, BitConverter.ToInt16( data, p + 2 * i ) / 32767f ),
			_ => BitConverter.ToSingle( data, p + 4 * i )
		};

		return (Read( 0 ), Read( 1 ));
	}

	internal bool IsValid( byte[] data )
	{
		var seen = new HashSet<int>();
		bool Check( int i )
		{
			if ( !seen.Add( i ) ) return true;
			var (x, y, z) = Point( data, i );
			var (nx, ny, nz) = Direction( data, i );
			var (u, v) = TexCoord( data, i );
			return float.IsFinite( x * x + y * y + z * z ) && float.IsFinite( u ) && float.IsFinite( v ) &&
				nx * nx + ny * ny + nz * nz is > 0.5f and < 1.5f;
		}

		foreach ( var (a, b, c) in Triangles( data ) )
			if ( !Check( a ) || !Check( b ) || !Check( c ) ) return false;

		return seen.Count >= 3;
	}

	// Strip parity advances even for degenerate triangles used to join runs.
	internal IEnumerable<(int A, int B, int C)> Triangles( byte[] data )
	{
		int Index( int i ) => checked(Base + BitConverter.ToUInt16( data, Start + i * 2 ));
		for ( int i = 0; i + 2 < Count; i += Strip ? 1 : 3 )
		{
			int a = Index( i ), b = Index( i + 1 ), c = Index( i + 2 );
			if ( a == b || b == c || a == c ) continue;
			if ( Strip && (i & 1) != 0 ) (a, b) = (b, a);
			yield return (a, b, c);
		}
	}
}

internal static class ItemMesh
{
	const string Commands = " CommandBuffer";
	readonly record struct Buffer( int Start, int End, int Stride );

	// The shared 52-byte locator format uses type 9 for the right-hand
	// attachment. This distinguishes handheld props from scenery and decals.
	static bool IsHandheld( ReadOnlySpan<byte> locators )
	{
		for ( int i = 0; i <= locators.Length - 52; i += 52 )
			if ( BitConverter.ToInt32( locators[i..] ) == 9 ) return true;
		return false;
	}

	/// <summary>
	/// Read the shared vertex and index buffers of a prop. Older packages
	/// keep their draw commands and declarations in persistent.big.
	/// </summary>
	internal static List<Draw> Read( byte[] data, Dictionary<string, Entry> scene, bool dr3, bool scenery = false )
	{
		if ( !scenery && (!scene.TryGetValue( "LocatorArray", out var locators ) || !IsHandheld( locators.View( data ) )) )
			return null;

		if ( !scene.ContainsKey( "SceneHeader" ) ) return null;
		bool combined = scene.TryGetValue( "Combined Indices 2", out var sharedIndices );
		if ( sharedIndices.Compressed || (!scenery && !combined) ) return null;

		// Only single rigid props. Multi-part items need the scene's transform
		// hierarchy and damage states, which can't be combined as one mesh.
		if ( !scenery && dr3 && (!scene.TryGetValue( "_ANIMLIB_SKELETON_", out var rig ) ||
			rig.Length < 8 || BitConverter.ToInt32( rig.View( data )[4..] ) != 2) ) return null;

		var materials = SceneMaterials.Read( data, scene, dr3, scenery );
		if ( !scenery && (materials is null || materials.Count == 0) ) return null;
		var headers = scene.TryGetValue( "persistent.big", out var persistent )
			? BigArchive.Open( data, persistent ) : scene;

		var draws = new List<Draw>();
		foreach ( var pair in headers )
		{
			if ( !pair.Key.EndsWith( Commands, StringComparison.Ordinal ) ) continue;
			string shape = pair.Key[..^Commands.Length];
			if ( !headers.ContainsKey( shape + " D3DVertexDesc 0" ) ) continue;
			if ( !scenery && draws.Count > 0 ) return null;
			if ( !headers.TryGetValue( shape + (dr3 ? " MaskRenderStrip" : " RenderStrip"), out var strips ) )
				return null;

			var command = pair.Value.View( data );
			var records = strips.View( data );
			int recordSize = dr3 ? 36 : 28;
			int draw = 0, indexBase = -1, declaration = 0;
			var indices = sharedIndices;
			headers.TryGetValue( shape + " VBHeader", out var vb );
			int headerStride = dr3 ? 24 : 52;
			bool local = scenery && vb.Length > 0 && vb.Length % headerStride == 0;
			if ( local && scene.TryGetValue( shape + " Indices 0", out var firstIndices ) )
			{
				indices = firstIndices;
				indexBase = 0;
			}
			var streams = new Dictionary<int, Buffer>();

			for ( int i = 0; i <= command.Length - 8; i += 4 )
			{
				uint op = BitConverter.ToUInt32( command[i..] );
				int arg = BitConverter.ToInt32( command[(i + 4)..] );
				if ( (op & 255) == 9 && ((arg & 0x800000ff) == 0x80000025 || (local && (arg & 65535) == 10)) )
				{
					declaration = (int)(op >> 8);
				}
				// Some level meshes use separate buffers and rebind their
				// input slots between material passes.
				else if ( local && (op & 255) == 10 && (op >> 16) < vb.Length / headerStride )
				{
					int source = (int)(op >> 16);
					int slot = (int)(op >> 8) & 255;
					int position = source * headerStride + (dr3 ? 12 : 40);
					int stride = BitConverter.ToInt32( vb.View( data )[(position + 4)..] );
					if ( stride is > 0 and <= 256 && scene.TryGetValue( $"{shape} Vertices {source}", out var block ) )
						streams[slot] = new( block.Offset, block.Offset + block.Length, stride );
				}
				else if ( local && (op & 255) == 11 && scene.TryGetValue( $"{shape} Indices {op >> 8}", out var localIndex ) )
				{
					indices = localIndex;
					indexBase = 0;
				}
				// Limit the match to a stream binding. A preceding material
				// argument can also end in 0x25 with the high bit set.
				else if ( (op & 0xff80e0ff) == 0x80000025 )
				{
					int slot = (int)(op >> 8) & 255;
					int stride = (int)(op >> 16) & 127;
					if ( stride == 0 || !scene.TryGetValue( $"Combined Vertices {stride}", out var block ) ||
						block.Compressed || arg < 0 || arg > block.Length / stride ) return null;
					streams[slot] = new( block.Offset + stride * arg, block.Offset + block.Length, stride );
					i += 4;
				}
				else if ( (op & 0xffffff) == 0x800241 )
				{
					indices = sharedIndices;
					indexBase = arg;
					i += 4;
				}
				else if ( op is 0x308 or 0x408 )
				{
					if ( indexBase < 0 || arg > int.MaxValue - ushort.MaxValue || i > command.Length - 28 || draw >= records.Length / recordSize ) return null;
					int first = BitConverter.ToInt32( command[(i + 16)..] );
					int count = BitConverter.ToInt32( command[(i + 20)..] );
					if ( first < 0 || count < 3 || (op == 0x308 && count % 3 != 0) ||
						(long)indexBase + first + count > indices.Length / 2 ) return null;

					int id = BitConverter.ToInt32( records[(draw * recordSize + (dr3 ? 8 : 0))..] ) + 1;
					string texture = null;
					materials?.TryGetValue( id, out texture );
					if ( (texture == null && !scenery) || !headers.TryGetValue( $"{shape} D3DVertexDesc {declaration}", out var desc ) ||
						!Attributes( desc.View( data ), dr3, streams, out var position, out var normal, out var uv, scenery ) ) return null;

					// Vertex-animated scenery stores its positions outside the
					// draw's vertex buffers. Use the initial frame for a static map.
					if ( scenery && position.Stride == 0 && scene.TryGetValue( "VA_" + shape, out var animation ) && animation.Length >= 8 )
					{
						int clip = BitConverter.ToInt32( animation.View( data )[4..] );
						if ( scene.TryGetValue( $"ANIM_{clip}_FRAME_0_", out var frame ) && frame.Length > 16 &&
							frame.Length == 16 + 12L * BitConverter.ToInt32( frame.View( data )[12..] ) )
							position = new( frame.Offset + 16, frame.Offset + frame.Length, 12, 2 );
					}
					if ( position.Stride == 0 ) return null;

					int start = indices.Offset + (indexBase + first) * 2;
					var section = new Draw( texture, position, normal, uv, start, arg, count, op == 0x408 ) { Shape = shape };
					if ( !scenery && !section.IsValid( data ) ) return null;
					draws.Add( section );
					++draw;
					i += 24;
				}
			}

			if ( draw == 0 || records.Length != draw * recordSize ) return null;
		}

		return draws.Count == 0 ? null : draws;
	}

	static bool Attributes( ReadOnlySpan<byte> declaration, bool dr3, Dictionary<int, Buffer> streams,
		out VertexStream position, out VertexStream normal, out VertexStream uv, bool scenery )
	{
		position = normal = uv = default;
		int size = dr3 ? 28 : 8;
		for ( int i = 0; i <= declaration.Length - size; i += size )
		{
			var field = declaration[i..];
			// D3D11 input elements in DR3, D3D9 vertex elements in DR2.
			int channel = dr3 ? BitConverter.ToInt32( field[4..] ) : field[7];
			int usage = dr3 ? BitConverter.ToInt32( field ) : field[6];
			int slot = dr3 ? BitConverter.ToInt32( field[12..] ) : BitConverter.ToUInt16( field );
			if ( !scenery && usage is 1 or 2 ) return false; // blend weights or bone indices
			if ( channel != 0 || usage is not (0 or 3 or 5) || !streams.TryGetValue( slot, out var buffer ) ) continue;

			int offset = dr3 ? BitConverter.ToInt32( field[16..] ) : BitConverter.ToUInt16( field[2..] );
			int format = dr3 ? BitConverter.ToInt32( field[8..] ) : field[4];
			int width = (dr3, usage, format) switch
			{
				(false, 0 or 3, 2) or (true, 0, 6) => 12, // float3
				(true, 3, 13) => 8, // snorm16x4
				(false, 5, 1) or (true, 5, 16) => 8, // float2
				(false, 5, 15) or (true, 5, 37) => 4, // half2 or snorm16x2
				_ => 0
			};
			if ( scenery && width == 0 && usage != 0 ) continue;
			if ( width == 0 || offset < 0 || offset > buffer.Stride - width ) return false;

			var attr = new VertexStream( buffer.Start + offset, buffer.End, buffer.Stride, format );
			if ( usage == 0 ) position = attr;
			else if ( usage == 3 ) normal = attr;
			else uv = attr;
		}

		return scenery || (position.Stride != 0 && normal.Stride != 0 && uv.Stride != 0);
	}
}
