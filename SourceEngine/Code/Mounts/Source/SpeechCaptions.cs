using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	internal virtual string SpeechCaption( string path )
	{
		using var files = AcquireIndex();
		var language = CaptionLanguage;
		var captions = files.Captions.GetOrAdd( language, key => new( () => ReadSpeechCaptions( files, key ) ) ).Value;
		return captions.GetValueOrDefault( path.Replace( '\\', '/' ) );
	}

	internal static string CaptionLanguage => Application.LanguageCode.ToLowerInvariant() switch
	{
		"es" => "spanish", "es-419" => "latam", "pt-br" => "brazilian", "zh-cn" => "schinese", "zh-tw" => "tchinese",
		_ => Sandbox.Localization.Languages.Find( Application.LanguageCode )?.Title.ToLowerInvariant() ?? "english"
	};

	Dictionary<string, string> ReadSpeechCaptions( FileIndex files, string language )
	{
		var catalogs = new List<SourceCaptions>();
		foreach ( var lang in new[] { language, "english" }.Distinct() )
		foreach ( var name in new[] { "subtitles", "closecaption" } )
		foreach ( var extension in new[] { ".dat", ".txt" } )
		{
			var path = $"resource/{name}_{lang}{extension}";
			if ( !files.CaptionFiles.TryGetValue( path, out var sources ) ) continue;
			foreach ( var sourceFile in sources )
			try
			{
				SourceCaptions catalog;
				if ( extension == ".dat" )
				{
					using var stream = sourceFile.Open();
					catalog = SourceCaptions.Read( stream );
				}
				else
				{
					catalog = new();
					var root = VmtFile.ParseKeyValues( sourceFile.ReadText(), path, _ => { } ).FirstOrDefault();
					if ( root?.GetBlock( "Tokens" ) is { } tokens )
						foreach ( var token in tokens.Values ) catalog.Add( token.Key, token.Value );
				}
				catalogs.Add( catalog );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: captions '{path}' were not imported: {e.Message}" );
			}
		}

		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		const string manifest = "scripts/game_sounds_manifest.txt";
		if ( !files.Files.TryGetValue( manifest, out var source ) ) return result;
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		string[] scripts;
		try
		{
			scripts = ScriptManifest.Read( source.ReadText(), manifest, "game_sounds_manifest", "precache_file", "declare_file", "preload_file" ).Concat( AdditionalSoundScripts ).ToArray();
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: caption sound manifest was not imported: {e.Message}" );
			return result;
		}
		foreach ( var script in scripts )
		{
			if ( !files.Files.TryGetValue( script, out var file ) ) continue;
			try
			{
				foreach ( var root in ScriptManifest.Parse( file.ReadText(), script, _ => { } ).Where( x => x.IsBlock ) )
				{
					if ( !names.Add( root.Name ) ) continue;
					var raw = catalogs.Select( c => c.Get( root.Name ) ).FirstOrDefault( text => text is not null );
					if ( SourceCaptions.Clean( raw ) is not { } caption ) continue;
					// Caption mapping does not require support for the event's DSP/operators.
					foreach ( var entry in root.Children.SelectMany( x => x.IsBlock && x.Name.Equals( "rndwave", StringComparison.OrdinalIgnoreCase ) ? x.Children : new[] { x } ) )
					{
						if ( entry.IsBlock || !entry.Name.Equals( "wave", StringComparison.OrdinalIgnoreCase ) ) continue;
						var wave = ScriptManifest.ContentPath( entry.Value.TrimStart( '*', '#', '@', '>', '<', '^', ')', '}', '(', '!', '?' ).Replace( '\\', '/' ).TrimStart( '/' ) );
						foreach ( var gender in new[] { "male", "female" } )
						{
							var audio = wave.Replace( "$gender", gender, StringComparison.OrdinalIgnoreCase );
							if ( !audio.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) ) audio = "sound/" + audio;
							result.TryAdd( audio, caption );
						}
					}
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: caption sound script '{script}' was not imported: {e.Message}" );
			}
		}
		return result;
	}

	internal SoundFile AddSpeechCaption( SoundFile file, string path, float? duration )
	{
		if ( !file.IsValid() || file.Subtitles is not null || SpeechCaption( path ) is not { } text ) return file;
		if ( duration is null )
		{
			file.Preload();
			if ( file.IsLoaded ) duration = file.Duration;
		}
		if ( duration > 0 )
			file.Subtitles = SubtitleTrack.FromText( text, duration.Value );
		return file;
	}
}
