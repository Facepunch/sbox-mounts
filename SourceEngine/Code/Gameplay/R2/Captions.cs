using System;
using System.Text.RegularExpressions;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's subtitles (resource/subtitles_english.dat): Valve's compiled closed captions, version 1. A 24-byte header
/// (VCCD, version, block count, block size, directory size, data offset), then a directory of 12-byte entries (the CRC32 of a
/// lowercased wave name, its block, offset and byte length), then UTF-16 text in fixed-size blocks. A line goes to the scene's
/// subtitles when its wave starts playing, its markup (&lt;clr:...&gt;, &lt;I&gt;, &lt;cr&gt;...) dropped. Sound effect captions
/// (&lt;sfx&gt;) aren't subtitles and stay hidden.
/// </summary>
internal static class Captions
{
	const string Path = "resource/subtitles_english.dat";

	static byte[] _data;
	static Dictionary<uint, (int Block, int Offset, int Length)> _directory;
	static int _blockSize, _dataOffset;
	static bool _read;
	static (string Text, RealTimeSince Since) _last;

	/// <summary>Shows the caption for <paramref name="wave"/>, if it has one, for as long as it plays.</summary>
	public static void Show( GameObject from, string wave, float duration )
	{
		if ( !from.IsValid() || from.Scene?.GetSystem<SubtitlesGameObjectSystem>() is not { } subtitles || Text( wave ) is not { } text )
			return;
		// Several of an event's voices can carry the same wave's caption; one showing is enough.
		if ( _last.Text == text && _last.Since < duration ) return;
		_last = (text, 0);
		subtitles.Show( text, duration );
	}

	/// <summary>The wave's subtitle without its markup, or null when it has none or only a sound effect caption.</summary>
	public static string Text( string wave )
	{
		if ( string.IsNullOrEmpty( wave ) || !Read() || !_directory.TryGetValue( Crc32( wave ), out var entry ) )
			return null;
		var start = _dataOffset + entry.Block * _blockSize + entry.Offset;
		if ( start < 0 || start + entry.Length > _data.Length ) return null;
		var raw = System.Text.Encoding.Unicode.GetString( _data, start, entry.Length ).TrimEnd( '\0' );
		if ( raw.Contains( "<sfx>", StringComparison.OrdinalIgnoreCase ) ) return null;
		var text = Regex.Replace( raw.Replace( "<cr>", " ", StringComparison.OrdinalIgnoreCase ), "<[^>]*>", "" ).Trim();
		return text.Length > 0 ? text : null;
	}

	static bool Read()
	{
		if ( _read ) return _directory is not null;
		_read = true;
		if ( Sandbox.Mounting.Directory.Get( "r2" ) is not SourceGameMount mount || !mount.TryOpenContentFile( Path, out var stream ) )
			return false;
		using ( stream )
		{
			var data = new byte[stream.Length];
			stream.ReadExactly( data );
			if ( data.Length < 24 || BitConverter.ToUInt32( data, 0 ) != 0x44434356 || BitConverter.ToInt32( data, 4 ) != 1 )
				return false;
			_blockSize = BitConverter.ToInt32( data, 12 );
			var count = BitConverter.ToInt32( data, 16 );
			_dataOffset = BitConverter.ToInt32( data, 20 );
			if ( count < 0 || 24L + count * 12L > data.Length ) return false;
			var directory = new Dictionary<uint, (int, int, int)>( count );
			for ( var i = 0; i < count; i++ )
			{
				var at = 24 + i * 12;
				directory[BitConverter.ToUInt32( data, at )] = (BitConverter.ToInt32( data, at + 4 ), BitConverter.ToUInt16( data, at + 8 ), BitConverter.ToUInt16( data, at + 10 ));
			}
			_data = data;
			_directory = directory;
		}
		return true;
	}

	static uint Crc32( string text )
	{
		var crc = 0xFFFFFFFFu;
		foreach ( var c in text )
		{
			crc ^= (byte)char.ToLowerInvariant( c );
			for ( var k = 0; k < 8; k++ )
				crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
		}
		return ~crc;
	}
}
