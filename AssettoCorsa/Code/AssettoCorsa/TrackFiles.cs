// Ported from thesupersupersigma/rustyAC crates/rustyac-content (track_files.rs), Copyright (c) 2026 thesupersupersigma.
// SPDX-License-Identifier: MIT OR Apache-2.0
//
// Which files make up a track. `content/tracks/<track>/` holds either one `<track>.kn5`,
// or a `models.ini` that lists several (`[MODEL_0]`, `[MODEL_1]` ... each with `FILE`,
// `POSITION`, `ROTATION`). A track with layouts has `models_<layout>.ini` at its root.

#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AssettoCorsa;

/// <summary>One <c>[MODEL_n]</c> of a models file.</summary>
public sealed class ModelEntry
{
	/// <summary>Mount-relative path of the model file (folder joined, '/' separators).</summary>
	public string File { get; set; }
	public float[] Position { get; set; } = new float[3];
	/// <summary>Euler angles in degrees, as written in the file.</summary>
	public float[] Rotation { get; set; } = new float[3];
}

public static class TrackFiles
{
	static List<byte[]> SplitBytes( byte[] data, byte separator )
	{
		var parts = new List<byte[]>();
		var start = 0;
		for ( int i = 0; i <= data.Length; i++ )
		{
			if ( i == data.Length || data[i] == separator )
			{
				parts.Add( data[start..i] );
				start = i + 1;
			}
		}
		return parts;
	}

	static float[] Three( byte[] text )
	{
		var output = new float[3];
		var parts = SplitBytes( text, (byte)',' );
		for ( int i = 0; i < 3 && i < parts.Count; i++ )
		{
			var s = TrimAscii( parts[i] );
			output[i] = float.TryParse( Encoding.UTF8.GetString( s ),
				System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : 0f;
		}
		return output;
	}

	static byte[] TrimAscii( byte[] b )
	{
		var start = 0;
		var end = b.Length;
		while ( start < end && b[start] <= ' ' ) start++;
		while ( end > start && b[end - 1] <= ' ' ) end--;
		return (start == 0 && end == b.Length) ? b : b[start..end];
	}

	/// <summary>A file name out of an ini as text. The file's bytes need not be UTF-8, but a
	/// path is text: bytes that are not UTF-8 are taken one byte per character (Latin-1),
	/// which loses nothing. Backslashes become forward slashes (mount paths).</summary>
	static string FileName( byte[] bytes )
	{
		string text;
		try { text = new UTF8Encoding( false, true ).GetString( bytes ); }
		catch ( DecoderFallbackException )
		{
			var chars = new char[bytes.Length];
			for ( int i = 0; i < bytes.Length; i++ ) chars[i] = (char)bytes[i];
			text = new string( chars );
		}
		return text.Replace( '\\', '/' );
	}

	/// <summary>The <c>[MODEL_n]</c> sections of a models file, n = 0, 1, 2 ... up to the
	/// first missing one. The bytes are read as bytes: sections, keys and values are
	/// never decoded (UTF-8 BOM stripped, ';' comments stripped).</summary>
	public static List<ModelEntry> ParseModels( byte[] iniBytes, string folderRel )
	{
		var text = iniBytes;
		if ( text.Length >= 3 && text[0] == 0xef && text[1] == 0xbb && text[2] == 0xbf )
			text = text[3..];

		var sections = new List<(byte[] Name, List<(byte[] Key, byte[] Value)> Keys)>();
		foreach ( var rawLine in SplitBytes( text, (byte)'\n' ) )
		{
			var line = TrimAscii( SplitBytes( rawLine, (byte)';' )[0] );
			if ( line.Length >= 2 && line[0] == '[' && line[^1] == ']' )
			{
				sections.Add( (line[1..^1], new List<(byte[], byte[])>()) );
			}
			else if ( sections.Count > 0 )
			{
				var at = Array.IndexOf( line, (byte)'=' );
				if ( at >= 0 )
					sections[^1].Keys.Add( (TrimAscii( line[..at] ), TrimAscii( line[(at + 1)..] )) );
			}
		}

		var models = new List<ModelEntry>();
		for ( int n = 0; ; n++ )
		{
			var wanted = Encoding.ASCII.GetBytes( $"MODEL_{n}" );
			var section = sections.FirstOrDefault( s => s.Name.AsSpan().SequenceEqual( wanted ) );
			if ( section.Keys is null ) break;

			byte[] Get( string key )
			{
				var kb = Encoding.ASCII.GetBytes( key );
				foreach ( var (k, v) in section.Keys )
					if ( k.AsSpan().SequenceEqual( kb ) ) return v;
				return Array.Empty<byte>();
			}

			var file = FileName( Get( "FILE" ) );
			models.Add( new ModelEntry
			{
				File = file.Length == 0 ? file : $"{folderRel}/{file}",
				Position = Three( Get( "POSITION" ) ),
				Rotation = Three( Get( "ROTATION" ) ),
			} );
		}
		return models;
	}
}
