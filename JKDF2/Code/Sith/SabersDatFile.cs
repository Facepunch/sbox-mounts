using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SithEngine.Sith;

public readonly record struct SaberDatEntry( int Index, string IconBm, string SideMat, string TipMat );

/// <summary>
/// Pure C# parser for retail JKDF2/MOTS misc/sabers.dat.
/// </summary>
public sealed class SabersDatFile
{
	public SaberDatEntry[] Entries { get; private set; } = [];

	public static SabersDatFile Parse( byte[] data )
	{
		var list = new List<SaberDatEntry>();
		if ( data is null || data.Length == 0 )
			return new SabersDatFile();

		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );
		while ( reader.ReadLine() is { } raw )
		{
			int comment = raw.IndexOf( '#' );
			var line = (comment >= 0 ? raw[..comment] : raw).Trim();
			if ( line.Length == 0 || line.StartsWith( "numSabers", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var tokens = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 4 )
				continue;

			var idxToken = tokens[0].TrimEnd( ':' );
			if ( !int.TryParse( idxToken, out int idx ) )
				continue;

			list.Add( new SaberDatEntry( idx, tokens[1], tokens[2], tokens[3] ) );
		}

		return new SabersDatFile { Entries = [.. list] };
	}
}
