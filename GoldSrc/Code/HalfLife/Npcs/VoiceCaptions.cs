using System;

namespace GoldSrc.HalfLife;

internal static partial class VoiceCaptions
{
	internal static void Apply( SoundFile sound, string path )
	{
		const string prefix = "valve/sound/";
		path = path.Replace( '\\', '/' ).ToLowerInvariant();
		if ( !path.StartsWith( prefix, StringComparison.Ordinal ) || !path.EndsWith( ".wav", StringComparison.Ordinal ) ) return;
		var split = path.IndexOf( '/', prefix.Length );
		if ( split < 0 ) return;
		var clip = path[(split + 1)..^4];
		var line = path[prefix.Length..split] switch
		{
			"barney" => SecurityGuard( clip ),
			"scientist" => Scientist( clip ),
			"hgrunt" => Soldier( clip ),
			"holo" => HazardCourse( clip ),
			"gman" => GMan( clip ),
			"tride" => Tram( clip ),
			"fvox" => Suit( clip ),
			"vox" => Announcement( clip ),
			_ => default
		};
		if ( line.Text is not null )
			sound.Subtitles = SubtitleTrack.FromText( line.Text, line.Duration );
	}
}
