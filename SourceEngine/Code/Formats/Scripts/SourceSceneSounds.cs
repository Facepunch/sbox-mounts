using System;
using System.Buffers.Binary;
using System.Text;

namespace Source1;

/// <summary>The single-sound summaries in a Source scenes.image, keyed by the CRC of the VCD path.</summary>
internal sealed class SourceSceneSounds
{
	readonly Dictionary<uint, string> _sounds = [];

	internal SourceSceneSounds( Stream input )
	{
		using var buffer = new MemoryStream();
		input.CopyTo( buffer );
		var data = buffer.ToArray();
		int Int( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset, 4 ) );
		if ( data.Length < 20 || Int( 0 ) != 0x46495356 || Int( 4 ) != 2 ) return;
		int scenes = Int( 8 ), strings = Int( 12 ), entries = Int( 16 );
		if ( scenes < 0 || strings < 0 || 20L + 4L * strings > entries || entries + 16L * scenes > data.Length ) return;

		for ( int i = 0; i < scenes; i++ )
		{
			int entry = entries + i * 16;
			int summary = Int( entry + 12 );
			if ( summary < 0 || summary > data.Length - 12 || Int( summary + 4 ) != 1 ) continue;
			int id = Int( summary + 8 );
			if ( (uint)id >= strings ) continue;
			int start = Int( 20 + id * 4 );
			if ( start < 0 || start >= entries ) continue;
			int end = Array.IndexOf( data, (byte)0, start, entries - start );
			if ( end > start ) _sounds[unchecked((uint)Int( entry ))] = Encoding.UTF8.GetString( data, start, end - start );
		}
	}

	internal string Find( string path )
	{
		uint crc = uint.MaxValue;
		foreach ( byte value in Encoding.UTF8.GetBytes( path.ToLowerInvariant().Replace( '/', '\\' ) ) )
		{
			crc ^= value;
			for ( int bit = 0; bit < 8; bit++ )
				crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
		}
		return _sounds.GetValueOrDefault( ~crc );
	}
}
