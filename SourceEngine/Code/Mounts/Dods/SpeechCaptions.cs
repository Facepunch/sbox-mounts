using System;
using System.Collections.Concurrent;

namespace Source1.Dods;

public sealed partial class Mount
{
	static readonly char[] VariantDigits = "0123456789".ToCharArray();
	readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _captions = new();

	internal override string SpeechCaption( string path )
	{
		if ( base.SpeechCaption( path ) is { } caption ) return caption;
		if ( !path.StartsWith( "sound/player/", StringComparison.OrdinalIgnoreCase ) ) return null;
		var german = path.StartsWith( "sound/player/german/ger_", StringComparison.OrdinalIgnoreCase );
		var key = Path.GetFileNameWithoutExtension( path ).ToLowerInvariant().TrimEnd( VariantDigits );
		if ( path.Equals( "sound/player/jester.wav", StringComparison.OrdinalIgnoreCase ) ) key = "wtf";
		else if ( german || path.StartsWith( "sound/player/american/us_", StringComparison.OrdinalIgnoreCase ) )
			key = key[(key.IndexOf( '_' ) + 1)..];
		else return null;

		key = key switch
		{
			"coveringfire" => "cover", "changeposition" => "displace", "dropweapons" => "dropyourweapons",
			"grenadeout" => "fireinhole", "grenadein" => "grenade", "holdposition" => "hold",
			"flankleft" => "left", "flankright" => "right", "incomingfireleft" => "fireleft", "incomingfireright" => "fireright",
			"moveupmg" => german ? "moveupmg_mg" : "moveupmg_30cal", "panzerschreck" => "pschreckspotted",
			"bazooka" => "bazookaspotted", "usepanzerschreck" => "usepschreck", "usegrenades" => "usegrens",
			"smoke" => "usesmoke", "tankahead" when !german => "tigerahead",
			_ => key
		};
		var language = CaptionLanguage;
		var token = $"Voice_subtitle_{key}";
		return _captions.GetOrAdd( language, ReadCaptions ).GetValueOrDefault( token )
			?? _captions.GetOrAdd( "english", ReadCaptions ).GetValueOrDefault( token );
	}

	IReadOnlyDictionary<string, string> ReadCaptions( string language )
	{
		var path = $"resource/dod_{language}.txt";
		if ( TryOpenContentFile( path, out var stream ) )
		{
			using ( stream )
			using ( var reader = new StreamReader( stream ) )
			{
				var root = VmtFile.ParseKeyValues( reader.ReadToEnd(), path, _ => { } ).FirstOrDefault();
				if ( root?.GetBlock( "Tokens" ) is { } tokens ) return tokens.Values;
			}
		}
		return new Dictionary<string, string>();
	}
}
