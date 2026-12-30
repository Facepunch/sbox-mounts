using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

// Embedded sound effects use the same package and object IDs as the maps.
// A sound group, weighted selector or external stream has no PCM of its own.
internal sealed record VersusSound( string Name, string File, int Offset, int Size, uint Rate )
{
	internal static IEnumerable<VersusSound> Index( string file, Stream stream )
	{
		var bytes = VersusPackage.Read( stream );
		var package = new VersusPackage( file, bytes );
		foreach ( int id in package.Exports )
		{
			if ( package.Kind( id ) != 557 ) continue;
			using var reader = package.Open( bytes, id );
			if ( package.Properties( reader ).Any() ) continue;

			// A named source stores a key and a variable-length label before its flags.
			int named = reader.ReadByte();
			if ( named == 1 )
			{
				reader.ReadInt32();
				int size = reader.ReadIndex();
				if ( size <= 0 || size > reader.BaseStream.Length - reader.BaseStream.Position ) continue;
				reader.BaseStream.Position += size;
			}
			else if ( named != 0 || reader.ReadUInt16() != 0 ) continue;

			uint flags = reader.ReadUInt32();
			if ( (flags & 0x984) != 0 ) continue;
			if ( (flags & 0x400) != 0 ) reader.ReadSingle(); // Volume
			if ( named == 1 || (flags & 0x2000) != 0 ) reader.ReadSingle(); // Radius
			if ( reader.ReadUInt32() != 0 ) continue;
			int length = reader.ReadIndex();
			if ( length < 44 || length != reader.BaseStream.Length - reader.BaseStream.Position ) continue;

			var entry = package[id];
			int start = entry.Offset + entry.Size - length;
			var sound = ReadWave( bytes.AsSpan( start, length ), file, start, $"{package.Name}/{package.ObjectPath( id )}" );
			if ( sound is not null ) yield return sound;
		}
	}

	static VersusSound ReadWave( ReadOnlySpan<byte> wave, string file, int start, string name )
	{
		if ( !wave.StartsWith( "RIFF"u8 ) || !wave[8..].StartsWith( "WAVE"u8 ) ||
			BitConverter.ToInt32( wave[4..] ) != wave.Length - 8 ) return null;

		uint rate = 0;
		for ( int i = 12; i <= wave.Length - 8; )
		{
			var tag = wave.Slice( i, 4 );
			int length = BitConverter.ToInt32( wave[(i + 4)..] );
			i += 8;
			if ( length < 0 || length > wave.Length - i ) return null;
			var data = wave.Slice( i, length );
			if ( tag.SequenceEqual( "fmt "u8 ) )
			{
				if ( length < 16 || BitConverter.ToUInt16( data ) != 1 || BitConverter.ToUInt16( data[2..] ) != 1 ||
					BitConverter.ToUInt16( data[12..] ) != 2 || BitConverter.ToUInt16( data[14..] ) != 16 ) return null;
				rate = BitConverter.ToUInt32( data[4..] );
			}
			else if ( tag.SequenceEqual( "data"u8 ) )
			{
				// Some exports contain only a silent placeholder.
				if ( rate is < 8000 or > 96000 || length < 4 || (length & 1) != 0 || length > rate * 20 ||
					!data.ContainsAnyExcept( (byte)0 ) ) return null;
				return new( name, file, start + i, length, rate );
			}
			i += length + (length & 1);
		}
		return null;
	}
}
