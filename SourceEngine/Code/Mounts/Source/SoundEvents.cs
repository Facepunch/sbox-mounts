using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	internal bool IsFemaleActor( string model )
	{
		if ( string.IsNullOrEmpty( model ) ) return false;
		var name = Path.GetFileNameWithoutExtension( model );
		if ( name.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) ) name = Path.GetFileNameWithoutExtension( name );
		return index.FemaleActors.Contains( name );
	}

	private protected virtual IEnumerable<string> AdditionalSoundScripts => [];

	internal SoundMix SoundMix => index.SoundMix;

	static string EventPath( string name ) => $"sounds/events/{Uri.EscapeDataString( name.ToLowerInvariant() )}";

	// As in EmitAmbientSound, scripts supply their own initial level, volume and pitch.
	internal SourceSoundDefinition AmbientSound( string message, string root, float radius, float volume, float pitch )
	{
		SourceSoundDefinition definition;
		if ( Path.GetExtension( message ).ToLowerInvariant() is ".wav" or ".mp3" or ".ogg" )
		{
			// CAmbientGeneric sets the level to 40 dB at the specified radius.
			float level = radius > 0 ? Math.Clamp( (int)(40 + 20 * MathF.Log10( radius / 36 )), 1, 255 ) : 0;
			definition = SourceSoundDefinition.FromWave( message, root ) with
			{
				SoundLevel = level, Volume = (volume, volume), Pitch = (pitch, pitch)
			};
		}
		else
		{
			var path = EventPath( message ) + ".sound";
			var loader = GetByPath( $"mount://{Ident}/{root}{path}" ) ?? GetByPath( $"mount://{Ident}/{path}" );
			if ( loader is not SurfaceSoundLoader sound ) return null;
			definition = sound.Definition;
		}

		return ResolveSurfaceSound( definition, root );
	}

	private void MountSoundEvents( MountContext context, FileIndex files )
	{
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var map in files.Resources.Where( resource => resource.Factory.Type == ResourceType.Scene ) )
		{
			var root = GetMapPakRoot( map.Path );
			var path = Path.ChangeExtension( map.Path, null ) + "_level_sounds.txt";
			if ( FindContentFile( files, path, root ) is { } script )
				RegisterScript( context, script, root );
		}

		if ( files.Files.TryGetValue( "scripts/soundmixers.txt", out var mixer ) )
		{
			try
			{
				files.SoundMix = new SoundMix( mixer.ReadText() );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: sound mixer was not imported: {e.Message}" );
			}
		}

		const string manifest = "scripts/game_sounds_manifest.txt";
		if ( !files.Files.ContainsKey( manifest ) ) return;
		try
		{
			const string actors = "scripts/global_actors.txt";
			if ( files.Files.TryGetValue( actors, out var actorFile ) )
				foreach ( var block in ScriptManifest.Parse( actorFile.ReadText(), actors, message => Log.Trace( message ) ) )
					foreach ( var actor in block.Children )
						if ( string.Equals( actor.Value, "female", StringComparison.OrdinalIgnoreCase ) )
							files.FemaleActors.Add( actor.Name );

			foreach ( var path in ScriptManifest.Read( files.Files[manifest].ReadText(), manifest, "game_sounds_manifest", "precache_file", "declare_file", "preload_file" ).Concat( AdditionalSoundScripts ) )
				if ( files.Files.ContainsKey( path ) ) RegisterScript( context, path, "" );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: sound-event manifest was not imported: {e.Message}" );
		}

		void RegisterScript( MountContext context, string path, string contentRoot )
		{
			try
			{
				foreach ( var root in ScriptManifest.Parse( files.Files[path].ReadText(), path, message => Log.Trace( message ) ).Where( x => x.IsBlock ) )
				{
					var name = contentRoot + EventPath( root.Name );
					if ( names.Contains( name ) ) continue;
					try
					{
						var definition = SourceSoundDefinition.Parse( root, path );
						if ( definition.Waves.Any( w => w.Contains( "$gender" ) ) )
						{
							if ( ResolveSurfaceSound( definition.ForGender( "female" ), contentRoot ) is { } female )
								context.Add( ResourceType.GameResource, $"{name}.female.sound", new SurfaceSoundLoader( female, contentRoot: contentRoot ) );
							definition = definition.ForGender( "male" );
						}
						definition = ResolveSurfaceSound( definition, contentRoot );
						if ( definition is null ) continue;
						context.Add( ResourceType.GameResource, $"{name}.sound", new SurfaceSoundLoader( definition, contentRoot: contentRoot ) );
						if ( definition.Encoding == WaveEncoding.Doppler )
						{
							context.Add( ResourceType.GameResource, $"{name}.incoming.sound", new SurfaceSoundLoader( definition, 0, contentRoot ) );
							context.Add( ResourceType.GameResource, $"{name}.outgoing.sound", new SurfaceSoundLoader( definition, 1, contentRoot ) );
						}
						names.Add( name );
					}
					catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
					{
						Log.Trace( $"{Title}: sound event '{root.Name}' was not imported: {e.Message}" );
					}
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: sound events from '{path}' were not imported: {e.Message}" );
			}
		}
	}
}
