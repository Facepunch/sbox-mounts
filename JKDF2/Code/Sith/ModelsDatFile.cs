using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

public sealed record ModelsDatEntry(
	int Index,
	string Model3do,
	string SoundClass );

/// <summary>Clean-room parser for JKDF2 misc/models.dat multiplayer character definitions.</summary>
public sealed class ModelsDatFile
{
	public List<ModelsDatEntry> Entries { get; } = [];

	public static ModelsDatFile Parse( byte[] data, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );

		var file = new ModelsDatFile();
		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );

		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var line = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( line.Length == 0 || line.StartsWith( "numModels", StringComparison.OrdinalIgnoreCase ) )
				continue;

			int colon = line.IndexOf( ':' );
			if ( colon <= 0 )
				continue;

			if ( !int.TryParse( line[..colon].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index ) )
				continue;

			var tokens = line[(colon + 1)..].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 2 )
				continue;

			file.Entries.Add( new ModelsDatEntry( index, tokens[0], tokens[1] ) );
		}

		return file;
	}
}
