using System;
using System.IO.Compression;

namespace Doom;

partial class GameMount
{
	private readonly Dictionary<string, string> finaleTexts = [];
	internal string FinaleText( string key ) => key is null ? null : finaleTexts.GetValueOrDefault( key );

	private void ReadFinaleText( List<string> errors )
	{
		finaleTexts.Clear();
		const string path = "rerelease/Common.kpf";
		if ( !FileSystem.FileExists( path ) ) return;
		try
		{
			using var stream = FileSystem.OpenRead( path );
			using var archive = new ZipArchive( stream, ZipArchiveMode.Read );
			if ( archive.GetEntry( "localization/loc_english.txt" ) is not { } entry ) return;
			using var reader = new StreamReader( entry.Open() );
			while ( reader.ReadLine() is { } line )
			{
				int equals = line.IndexOf( '=' );
				if ( equals < 0 ) continue;
				var key = line.AsSpan( 0, equals ).Trim();
				if ( key.Length != 6 || !key.EndsWith( "TEXT" ) ) continue;
				var value = line.AsSpan( equals + 1 ).Trim();
				if ( value is ['"', .., '"'] ) finaleTexts[key.ToString()] = value[1..^1].ToString().Replace( "\\n", "\n" ).Replace( "\\\"", "\"" );
			}
		}
		catch ( Exception ex ) when ( ex is IOException or InvalidDataException )
		{
			errors.Add( $"{path}: {ex.Message}" );
		}
	}
}
