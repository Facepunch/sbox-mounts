using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	readonly Dictionary<string, float> _waveDurations = new( StringComparer.OrdinalIgnoreCase );

	internal float SpeechDuration( string mountedWave )
	{
		if ( _waveDurations.TryGetValue( mountedWave, out var duration ) ) return duration;
		if ( mountedWave.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) &&
			mountedWave.EndsWith( ".wav.vsnd", StringComparison.OrdinalIgnoreCase ) &&
			TryOpenContentFile( mountedWave[(mountedWave.IndexOf( '/', 8 ) + 1)..^5], out var stream ) )
		{
			using ( stream ) duration = SourceWave.Read( stream, loadSentence: false ).Duration;
		}
		return _waveDurations[mountedWave] = duration;
	}

	readonly Dictionary<string, FlexSettings> _expressions = new( StringComparer.OrdinalIgnoreCase );

	internal FlexSettings ExpressionFile( string name )
	{
		if ( _expressions.TryGetValue( name, out var file ) ) return file;
		if ( TryOpenContentFile( $"expressions/{name}.vfe", out var stream ) )
		{
			using ( stream ) file = FlexSettings.Read( stream );
		}
		return _expressions[name] = file;
	}

	SourceSceneSounds _scenes;
	readonly Dictionary<string, FaceScene> _faceScenes = new( StringComparer.OrdinalIgnoreCase );

	internal float SceneDuration( string path ) => _scenes?.Duration( path ) ?? 0;

	internal FaceScene FacialScene( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		if ( !_faceScenes.TryGetValue( path, out var scene ) )
			_faceScenes[path] = scene = _scenes?.ReadFace( path );
		return scene;
	}

	/// <summary>
	/// Exposes scripts/sentences.txt as scripts/sentences.txt.json (group -> alternatives -> words) and the talker response
	/// rules as scripts/talker/response_rules.txt.json (concept -> rules with criteria and responses), and Counter-Strike's bot
	/// chatter as botchatter.db.json (phrase -> radio fallback, importance and qualified waves).
	/// </summary>
	private void MountSpeech( MountContext context, FileIndex files )
	{
		bool Exists( string path ) => files.Files.ContainsKey( path );

		string Read( string path ) => files.Files.TryGetValue( path, out var file ) ? file.ReadText() : null;

		try
		{
			const string sentences = "scripts/sentences.txt";
			if ( Read( sentences ) is { } text && SourceSentences.Parse( text, Exists ) is { Count: > 0 } groups )
				context.Add( ResourceType.Text, sentences + ".json", new SourceSpeechLoader( groups ) );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: sentences were not imported: {e.Message}" );
		}

		try
		{
			const string rules = "scripts/talker/response_rules.txt";
			using var image = files.Files.TryGetValue( "scenes/scenes.image", out var archive ) ? archive.Open() : null;
			_scenes = image is null ? null : new SourceSceneSounds( image );
			if ( Exists( rules ) && SourceResponseRules.Parse( rules, Read, Exists, _scenes, files.TalkerManifests.Skip( 1 ).Select( file => file.ReadText() ) ) is { Count: > 0 } concepts )
				context.Add( ResourceType.Text, rules + ".json", new SourceSpeechLoader( concepts ) );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: response rules were not imported: {e.Message}" );
		}

		try
		{
			const string chatter = "botchatter.db";
			if ( Read( chatter ) is { } text && SourceBotChatter.Parse( text, Exists ) is { Count: > 0 } phrases )
				context.Add( ResourceType.Text, chatter + ".json", new SourceSpeechLoader( phrases ) );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: bot chatter was not imported: {e.Message}" );
		}
	}
}
