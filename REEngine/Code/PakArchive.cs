using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace REEngine;

/// <summary>
/// KPKA 4.1 stores a pair of case-normalized path hashes per file.
/// Later patch archives replace individual entries in the base archive.
/// </summary>
internal sealed class PakArchive
{
	internal readonly record struct Entry( string Archive, long Offset, int Size, int Length, bool Deflated )
	{
		internal byte[] Read( Func<string, Stream> open, int prefix = 0 )
		{
			using var file = open( Archive );
			file.Position = Offset;
			// Only a small prefix is needed for TEX metadata. Allow room for
			// the initial Deflate tables without reading into the next entry.
			int length = prefix > 0 ? Math.Min( Length, prefix ) : Length;
			int size = Size;
			if ( prefix > 0 ) size = Deflated ? Math.Min( Size, prefix + 4096 ) : length;
			var data = new byte[size];
			file.ReadExactly( data );
			if ( !Deflated ) return data;

			using var input = new MemoryStream( data, false );
			using var stream = new DeflateStream( input, CompressionMode.Decompress );
			var result = new byte[length];
			stream.ReadExactly( result );
			return result;
		}
	}

	readonly Dictionary<ulong, Entry> files = new();

	internal void Add( string path, Stream stream )
	{
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, true );
		if ( reader.ReadUInt32() != 0x414b504b || reader.ReadUInt32() != 0x104 )
			throw new InvalidDataException( $"Unsupported KPKA version in {path}" );

		var count = reader.ReadUInt32();
		reader.ReadUInt32();
		const int entrySize = 48;
		long dataStart = 16 + entrySize * (long)count;
		if ( count > 500000 || dataStart > stream.Length )
			throw new InvalidDataException( $"Invalid KPKA directory in {path}" );

		for ( int i = 0; i < count; ++i )
		{
			var key = reader.ReadUInt64();
			var offset = reader.ReadInt64();
			var size = reader.ReadInt64();
			var length = reader.ReadInt64();
			var flags = reader.ReadUInt64();
			reader.ReadUInt64();

			// Never fall back to an obsolete entry when an update replaces it
			// with a format this reader doesn't understand.
			// The largest terrain packets are bigger than the item and clothing banks.
			const int limit = 128 * 1024 * 1024;
			if ( offset < dataStart || size is <= 0 or > limit || length is <= 0 or > limit ||
				offset > stream.Length - size || (flags & 0xff0000) != 0 || (flags & 15) > 1 ||
				((flags & 15) == 0 && size != length) )
			{
				files.Remove( key );
				continue;
			}

			files[key] = new Entry( path, offset, (int)size, (int)length, (flags & 15) == 1 );
		}
	}

	internal bool Find( string path, out Entry entry )
	{
		var key = Hash( path.ToLowerInvariant() ) | ((ulong)Hash( path.ToUpperInvariant() ) << 32);
		return files.TryGetValue( key, out entry );
	}

	// MurmurHash3 x86-32, seeded with -1, over little-endian UTF-16 code units.
	static uint Hash( string path )
	{
		static uint Rotate( uint x, int bits ) => (x << bits) | (x >> (32 - bits));
		static uint Mix( uint value ) => unchecked( Rotate( value * 0xcc9e2d51u, 15 ) * 0x1b873593u );

		unchecked
		{
			uint h = uint.MaxValue;
			int i = 0;
			for ( ; i + 1 < path.Length; i += 2 )
			{
				uint pair = path[i] | ((uint)path[i + 1] << 16);
				h = Rotate( h ^ Mix( pair ), 13 ) * 5 + 0xe6546b64;
			}

			if ( i < path.Length ) h ^= Mix( path[i] );
			h ^= (uint)path.Length * 2;
			h = (h ^ (h >> 16)) * 0x85ebca6b;
			h = (h ^ (h >> 13)) * 0xc2b2ae35;
			return h ^ (h >> 16);
		}
	}
}
