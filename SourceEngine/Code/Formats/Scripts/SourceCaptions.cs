using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Source1;

/// <summary>Source's compiled closed-caption dictionary (versions 1 and 2).</summary>
internal sealed class SourceCaptions
{
	readonly Dictionary<uint, string> captions = new();

	internal static SourceCaptions Read( Stream stream )
	{
		using var reader = new BinaryReader( stream, Encoding.Unicode, leaveOpen: true );
		var result = new SourceCaptions();
		if ( stream.Length < 24 || reader.ReadUInt32() != 0x44434356 ) return result;
		var version = reader.ReadInt32();
		if ( version is not (1 or 2) ) return result;
		var blocks = reader.ReadInt32();
		var blockSize = reader.ReadInt32();
		var count = reader.ReadInt32();
		var dataOffset = reader.ReadInt32();
		var entrySize = version == 1 ? 12 : 16;
		if ( blocks < 0 || blockSize <= 0 || count < 0 || dataOffset < 24L + count * (long)entrySize
			|| dataOffset + blocks * (long)blockSize > stream.Length ) return result;
		for ( var i = 0; i < count; i++ )
		{
			stream.Position = 24L + i * entrySize;
			var hash = reader.ReadUInt32();
			if ( version == 2 ) reader.ReadUInt32(); // hash of the caption text
			var block = reader.ReadInt32();
			var offset = reader.ReadUInt16();
			var length = reader.ReadUInt16();
			if ( block < 0 || block >= blocks || length % 2 != 0 || offset + length > blockSize ) continue;
			stream.Position = dataOffset + block * (long)blockSize + offset;
			result.captions[hash] = Encoding.Unicode.GetString( reader.ReadBytes( length ) ).TrimEnd( '\0' );
		}
		return result;
	}

	internal void Add( string token, string text ) => captions.TryAdd( Hash( token ), text );
	internal string Get( string token ) => captions.GetValueOrDefault( Hash( token ) );

	internal static string Clean( string raw )
	{
		if ( string.IsNullOrWhiteSpace( raw ) || raw.Contains( "<sfx>", StringComparison.OrdinalIgnoreCase ) ) return null;
		var text = Regex.Replace( raw.Replace( "<cr>", " ", StringComparison.OrdinalIgnoreCase ), "<[^>]*>", "" ).Trim();
		return text.Length == 0 ? null : text;
	}

	static uint Hash( string token )
	{
		var crc = uint.MaxValue;
		foreach ( var c in Encoding.UTF8.GetBytes( token.ToLowerInvariant() ) )
		{
			crc ^= c;
			for ( var i = 0; i < 8; i++ ) crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
		}
		return ~crc;
	}
}
