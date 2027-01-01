using Sandbox;
using Sandbox.Mounting;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BitOperations = System.Numerics.BitOperations;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Formats;

/// <summary>Reads the lightmap coordinates of a compiled world mesh, which the engine only hands to shaders.</summary>
static class VertexBlock
{
	const int R16G16Unorm = 35;

	/// <summary>Lightmap coordinates of every vertex in a stream, or null if it has none.</summary>
	public static Vector2[] ReadLightmapUvs( byte[] file, KV control, int mesh, int buffer )
	{
		if ( control.Items( "embedded_meshes" ).ElementAtOrDefault( mesh ) is not KV info ) return null;
		if ( info.Items( "m_vertexBuffers" ).ElementAtOrDefault( buffer ) is not KV stream ) return null;
		var field = stream.Items( "m_inputLayoutFields" ).OfType<KV>().FirstOrDefault( IsLightmap );
		if ( field is null ) return null;
		if ( stream.GetValueOrDefault( "m_bCompressedZSTD" ) is { } zstd && Convert.ToBoolean( zstd ) ) return null;

		int count = Number( stream, "m_nElementCount" ), stride = Number( stream, "m_nElementSizeInBytes" ), offset = Number( field, "m_nOffset" );
		var data = Block( file, Number( stream, "m_nBlockIndex" ) );
		if ( stream.GetValueOrDefault( "m_bMeshoptCompressed" ) is { } packed && Convert.ToBoolean( packed ) ) data = Decode( count, stride, data );

		var uvs = new Vector2[count];
		for ( int i = 0; i < count; i++ )
		{
			var value = BinaryPrimitives.ReadUInt32LittleEndian( data[(i * stride + offset)..] );
			uvs[i] = new Vector2( (value & 0xFFFF) / 65535f, (value >> 16) / 65535f );
		}
		return uvs;
	}

	internal static bool IsLightmap( KV field ) => Number( field, "m_nSemanticIndex" ) == 3 && Number( field, "m_Format" ) == R16G16Unorm
		&& string.Equals( field.GetValueOrDefault( "m_pSemanticName" ) as string, "TEXCOORD", StringComparison.OrdinalIgnoreCase );

	internal static int Number( KV data, string key ) => Convert.ToInt32( data.GetValueOrDefault( key ) );

	static ReadOnlySpan<byte> Block( byte[] file, int index )
	{
		int table = 8 + BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 8 ) );
		int count = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 12 ) );
		if ( (uint)index >= (uint)count ) throw new InvalidDataException( "Invalid vertex block" );
		int entry = table + index * 12 + 4;
		return file.AsSpan( entry + BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( entry ) ), BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( entry + 4 ) ) );
	}

	// The meshoptimizer vertex codec, from Source 2 Viewer's port. Both are MIT licensed. See ThirdPartyNotices.txt.
	const int GroupSize = 16, BlockBytes = 8192, MaxBlock = 256;

	internal static byte[] Decode( int count, int stride, ReadOnlySpan<byte> data )
	{
		if ( stride is <= 0 or > 256 || stride % 4 != 0 || data.Length < 1 || (data[0] & 0xF0) != 0xA0 || (data[0] & 15) > 1 )
			throw new InvalidDataException( "Invalid vertex buffer" );
		int version = data[0] & 15;
		data = data[1..];

		int tail = stride + (version == 0 ? 0 : stride / 4);
		if ( data.Length < tail ) throw new InvalidDataException( "Invalid vertex buffer" );
		var last = data.Slice( data.Length - tail, stride ).ToArray();
		var channels = version == 0 ? default : data[^(stride / 4)..];
		var result = new byte[checked(count * stride)];
		var planes = new byte[MaxBlock * 4];
		int block = Math.Min( BlockBytes / stride & ~(GroupSize - 1), MaxBlock );

		for ( int start = 0; start < count; start += block )
		{
			int size = Math.Min( block, count - start );
			var output = result.AsSpan( start * stride, size * stride );
			var control = version == 0 ? default : data[..(stride / 4)];
			data = data[control.Length..];
			for ( int k = 0; k < stride; k += 4 )
			{
				for ( int j = 0; j < 4; j++ )
				{
					var plane = planes.AsSpan( j * MaxBlock, MaxBlock );
					int mode = version == 0 ? 0 : control[k / 4] >> j * 2 & 3;
					if ( mode == 3 )
					{
						data[..size].CopyTo( plane );
						data = data[size..];
					}
					else if ( mode == 2 ) plane.Clear();
					else data = DecodePlane( data, plane[..(size + GroupSize - 1 & ~(GroupSize - 1))], version, mode );
				}
				Accumulate( planes, output, last, k, size, stride, version == 0 ? 0 : channels[k / 4] );
			}
			output[^stride..].CopyTo( last );
		}
		return result;
	}

	static ReadOnlySpan<byte> DecodePlane( ReadOnlySpan<byte> data, Span<byte> plane, int version, int mode )
	{
		int groups = plane.Length / GroupSize;
		var header = data[..((groups + 3) / 4)];
		data = data[header.Length..];
		for ( int i = 0; i < groups; i++ )
		{
			int code = (header[i / 4] >> i % 4 * 2 & 3) + (version == 0 ? 1 : mode);
			// Version 0 has widths of 0, 2, 4 and 8 bits. Version 1 adds 1, and picks four widths from the five.
			int bits = code == 0 ? 0 : version == 0 ? (code == 1 ? 0 : 1 << code - 1) : 1 << code - 1;
			var group = plane.Slice( i * GroupSize, GroupSize );
			if ( bits == 0 )
			{
				group.Clear();
				continue;
			}
			if ( bits == 8 )
			{
				data[..GroupSize].CopyTo( group );
				data = data[GroupSize..];
				continue;
			}

			int next = bits * 2, escape = (1 << bits) - 1;
			for ( int v = 0; v < GroupSize; v++ )
			{
				int bit = v * bits;
				// One bit values run from the low bit, wider ones from the high bits.
				int shift = bits == 1 ? bit % 8 : 8 - bits - bit % 8;
				int value = data[bit / 8] >> shift & escape;
				group[v] = value == escape ? data[next++] : (byte)value;
			}
			data = data[next..];
		}
		return data;
	}

	static void Accumulate( ReadOnlySpan<byte> planes, Span<byte> output, ReadOnlySpan<byte> last, int k, int count, int stride, int channel )
	{
		uint previous = BinaryPrimitives.ReadUInt32LittleEndian( last[k..] );
		for ( int i = 0; i < count; i++ )
		{
			uint v = planes[i] | (uint)planes[MaxBlock + i] << 8 | (uint)planes[MaxBlock * 2 + i] << 16 | (uint)planes[MaxBlock * 3 + i] << 24;
			previous = (channel & 3) switch
			{
				0 => Add( v, previous, 0x01010101, 0x7F7F7F7F ),
				1 => Add( v, previous, 0x00010001, 0x7FFF7FFF ),
				2 => BitOperations.RotateLeft( v, 32 - (channel >> 4) & 31 ) ^ previous,
				_ => throw new InvalidDataException( "Invalid vertex channel" )
			};
			BinaryPrimitives.WriteUInt32LittleEndian( output[(i * stride + k)..], previous );
		}
	}

	// Undo zigzag and add, in each byte or half at once.
	static uint Add( uint v, uint previous, uint ones, uint low )
	{
		uint sign = (v & ones) * (ones == 0x01010101 ? 0xFFu : 0xFFFFu);
		uint delta = v >> 1 & low ^ sign;
		return (delta & low) + (previous & low) ^ (delta ^ previous) & ~low;
	}
}
