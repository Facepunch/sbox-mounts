using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

public sealed record SndClassEntry(
	string EventName,
	string WavFile,
	uint Flags,
	float MinRadius,
	float MaxRadius,
	float Volume )
{
	public bool IsLooping => (Flags & 0x1u) != 0u;
}

/// <summary>Clean-room parser for Sith Engine .SND foley soundclass tables.</summary>
public sealed class SndClassFile
{
	public Dictionary<string, SndClassEntry> Entries { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, List<SndClassEntry>> AllEntries { get; } = new( StringComparer.OrdinalIgnoreCase );

	public SndClassEntry StartMove => Entries.GetValueOrDefault( "startmove" );
	public SndClassEntry Moving => Entries.GetValueOrDefault( "moving" );
	public SndClassEntry StopMove => Entries.GetValueOrDefault( "stopmove" );

	public IReadOnlyList<SndClassEntry> GetAll( string eventName )
	{
		return AllEntries.TryGetValue( eventName, out var list ) ? list : [];
	}

	public static SndClassFile Parse( byte[] data, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );

		var file = new SndClassFile();
		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );

		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var line = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( line.Length == 0 )
				continue;

			var tokens = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 2 )
				continue;

			string eventName = tokens[0];
			string wavFile = tokens[1];
			if ( wavFile.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
				continue;

			uint flags = tokens.Length >= 3 ? ParseHexOrInt( tokens[2] ) : 0u;
			float minRadius = tokens.Length >= 4 ? ParseFloat( tokens[3], -1f ) : -1f;
			float maxRadius = tokens.Length >= 5 ? ParseFloat( tokens[4], -1f ) : -1f;
			float volume = tokens.Length >= 6 ? ParseFloat( tokens[5], 1f ) : 1f;

			var entry = new SndClassEntry( eventName, wavFile, flags, minRadius, maxRadius, Math.Clamp( volume, 0f, 1f ) );
			file.Entries[eventName] = entry;

			if ( !file.AllEntries.TryGetValue( eventName, out var list ) )
				file.AllEntries[eventName] = list = [];
			list.Add( entry );
		}

		return file;
	}

	private static uint ParseHexOrInt( string s )
	{
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			return uint.TryParse( s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex ) ? hex : 0u;

		return uint.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint dec ) ? dec : 0u;
	}

	private static float ParseFloat( string s, float fallback )
	{
		return float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out float val ) ? val : fallback;
	}
}
