using System;
using System.Collections.Generic;
using System.IO;

namespace BlackOps2.Formats;

/// <summary>A texture pack (.ipak). Entries are found by image name hash and data hash.</summary>
public sealed class ImagePack
{
	readonly Func<Stream> _open;
	readonly long _data;
	readonly Dictionary<ulong, (uint Offset, int Size)> _entries = [];

	public int Count => _entries.Count;

	public ImagePack( string path, Func<Stream> open )
	{
		_open = open;
		using var file = new BinaryReader( open() );
		if ( file.ReadUInt32() != 0x4950414B || file.ReadUInt32() != 0x50000 ) throw new InvalidDataException( $"{path} is not an image pack" );
		file.ReadUInt32();
		int sections = file.ReadInt32();
		uint index = 0;
		int count = 0;
		for ( int i = 0; i < sections; i++ )
		{
			uint type = file.ReadUInt32(), offset = file.ReadUInt32();
			file.ReadUInt32();
			int items = file.ReadInt32();
			if ( type == 1 ) (index, count) = (offset, items);
			else if ( type == 2 ) _data = offset;
		}

		file.BaseStream.Position = index;
		var table = file.ReadBytes( count * 16 );
		for ( int at = 0; at + 16 <= table.Length; at += 16 )
			_entries[BitConverter.ToUInt64( table, at )] = (BitConverter.ToUInt32( table, at + 8 ), BitConverter.ToInt32( table, at + 12 ));
	}

	/// <summary>Read an image file out of the pack, or null when it isn't in this one.</summary>
	public byte[] Read( uint nameHash, uint dataHash )
	{
		if ( !_entries.TryGetValue( (ulong)nameHash << 32 | dataHash, out var entry ) ) return null;

		long start = _data + entry.Offset;
		var stored = new byte[entry.Size];
		using ( var file = _open() )
		{
			file.Position = start;
			file.ReadExactly( stored );
		}

		// Blocks sit on 128 byte boundaries: a header listing up to 31 pieces, then the pieces
		var output = new MemoryStream();
		int at = 0;
		while ( true )
		{
			at += (int)(-(start + at) & 127);
			if ( at + 128 > stored.Length ) break;
			int header = at, pieces = stored[at + 3];
			if ( pieces > 31 ) throw new InvalidDataException( "Bad image pack block" );
			at += 128;
			for ( int i = 0; i < pieces; i++ )
			{
				uint piece = BitConverter.ToUInt32( stored, header + 4 + i * 4 );
				int size = (int)(piece & 0xFFFFFF);
				var data = stored.AsSpan( at, size );
				if ( piece >> 24 == 0 ) output.Write( data );
				else if ( piece >> 24 == 1 ) output.Write( Lzo.Decompress( data, 0x8000 ) );
				at += size;
			}
		}
		return output.ToArray();
	}
}

/// <summary>LZO1X decompression.</summary>
static class Lzo
{
	public static ReadOnlySpan<byte> Decompress( ReadOnlySpan<byte> input, int limit )
	{
		var output = new byte[limit];
		int read = 0, write = 0;
		// Literals copied by the previous instruction; 4 stands for a long run
		int previous = 0;

		if ( input[0] > 17 )
		{
			int run = input[read++] - 17;
			Literals( input, run );
			previous = Math.Min( run, 4 );
		}

		while ( true )
		{
			int code = input[read++];
			int distance, length, extra;
			if ( code >= 64 )
			{
				length = (code >> 5) + 1;
				distance = (input[read++] << 3) + (code >> 2 & 7) + 1;
				extra = code & 3;
			}
			else if ( code >= 16 )
			{
				bool far = code < 32;
				int mask = far ? 7 : 31;
				length = (code & mask) != 0 ? code & mask : mask + Extended( input );
				length += 2;
				int pair = input[read] | input[read + 1] << 8;
				read += 2;
				distance = (pair >> 2) + (far ? 0x4000 + ((code & 8) << 11) : 1);
				if ( far && distance == 0x4000 ) return output.AsSpan( 0, write );
				extra = pair & 3;
			}
			else if ( previous == 0 )
			{
				Literals( input, 3 + (code != 0 ? code : 15 + Extended( input )) );
				previous = 4;
				continue;
			}
			else
			{
				length = previous == 4 ? 3 : 2;
				distance = (input[read++] << 2) + (code >> 2) + (previous == 4 ? 2049 : 1);
				extra = code & 3;
			}

			// Byte by byte: a match may overlap what it is writing
			for ( int i = 0; i < length; i++, write++ ) output[write] = output[write - distance];
			Literals( input, extra );
			previous = extra;
		}

		void Literals( ReadOnlySpan<byte> source, int count )
		{
			source.Slice( read, count ).CopyTo( output.AsSpan( write ) );
			read += count;
			write += count;
		}

		int Extended( ReadOnlySpan<byte> source )
		{
			int total = 0;
			while ( source[read] == 0 ) { total += 255; read++; }
			return total + source[read++];
		}
	}
}
