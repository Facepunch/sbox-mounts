using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc;

public partial class CryOfFearMount
{
	string _subtitlePath;
	string[] _subtitleLines;

	internal string Subtitle( int line )
	{
		var language = Language.SelectedCode?.Split( '-' )[0] switch
		{
			"de" => "german", "es" => "spanish", "fr" => "french", "nl" => "dutch",
			"no" or "nb" => "norwegian", "sv" => "swedish", _ => null
		};
		var path = language is null ? null : FindFile( $"txtfiles/languages/{language}/subtitles.txt" );
		path ??= FindFile( "txtfiles/subtitles.txt" );
		if ( path is null ) return null;
		if ( path != _subtitlePath )
		{
			_subtitleLines = ReadText( path ).ReplaceLineEndings( "\n" ).Split( '\n' );
			_subtitlePath = path;
		}
		return line > 0 && line <= _subtitleLines.Length ? _subtitleLines[line - 1].TrimEnd( '*' ) : null;
	}

	internal override MapEntity CreatePointEntity( Entity entity )
	{
		if ( entity.ClassName != "subtitle_multiple" ) return null;
		var track = MapBuilder.CreatePoint( entity ).AddComponent<CryOfFearSubtitles>();
		foreach ( var key in entity.KeyValues.Keys )
		{
			const string prefix = "subtitlenumber";
			if ( !key.StartsWith( prefix, System.StringComparison.OrdinalIgnoreCase ) ) continue;
			var line = entity.GetInt( key );
			if ( line > 0 ) track.Cues.Add( new( entity.GetFloat( "subtitletime" + key[prefix.Length..] ), line ) );
		}
		track.Cues.Sort( (a, b) => a.Time.CompareTo( b.Time ) );
		return track;
	}

	protected override void Shutdown()
	{
		_subtitlePath = null;
		_subtitleLines = null;
		base.Shutdown();
	}
}

[Hide]
public sealed class CryOfFearSubtitles : MapEntity
{
	public readonly record struct Cue( float Time, int Line );
	[Property] public List<Cue> Cues { get; set; } = [];

	public override void Trigger( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost ) Play();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	async void Play()
	{
		if ( Application.IsHeadless || Map?.SourceMount is not CryOfFearMount mount ) return;
		TimeSince elapsed = 0;
		for ( int i = 0; i < Cues.Count; i++ )
		{
			var cue = Cues[i];
			if ( cue.Time > elapsed ) await GameTask.DelaySeconds( cue.Time - elapsed );
			if ( !IsValid ) return;
			if ( mount.Subtitle( cue.Line ) is { } text )
				Scene.GetSystem<SubtitlesGameObjectSystem>().Show( text, i + 1 < Cues.Count ? Cues[i + 1].Time - cue.Time : 3 );
		}
	}
}
