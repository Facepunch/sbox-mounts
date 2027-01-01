namespace Unity;

/// <summary>Audio sources and the ambience a game plays over a map.</summary>
partial class MapLoader
{
	/// <summary>The sound points placed for each audio source, for the game's scripts to work.</summary>
	readonly Dictionary<ObjectRef, SoundPointComponent[]> soundPoints = [];

	/// <summary>A looping source. One that's switched off is placed switched off, for a script that switches it on.</summary>
	void AddSound( SceneNode node, ObjectRef component, GameObject owner )
	{
		var data = AudioSourceData.Read( component );
		if ( !data.PlayOnAwake || !data.Loop || data.Mute || data.Volume <= 0 ) return;
		if ( Host.PathOf( data.Clip ) is not { } path || SoundFile.Load( path ) is not { } file ) return;

		// Unity mixes the source's 3D share, which falls off with distance, with the rest, which is heard the same everywhere.
		var placed = Place( node, owner, node.Name );
		var sounds = new List<SoundPointComponent>();
		if ( data.SpatialBlend > 0 ) sounds.Add( AddLoop( placed, file, data, data.Volume * data.SpatialBlend, true ) );
		if ( data.SpatialBlend < 1 ) sounds.Add( AddLoop( placed, file, data, data.Volume * (1 - data.SpatialBlend), false ) );
		soundPoints[component] = [.. sounds];
	}

	/// <remarks>Unity doesn't occlude, reflect, reverberate or absorb a source's sound, so neither does this.</remarks>
	static SoundPointComponent AddLoop( GameObject placed, SoundFile file, AudioSourceData data, float volume, bool spatial )
	{
		var sound = placed.AddComponent<SoundPointComponent>( data.IsEnabled );
		sound.SoundEvent = new()
		{
			Sounds = [file],
			Volume = volume,
			Pitch = data.Pitch,
			UI = !spatial,
			Occlusion = false,
			Reflections = false,
			ReverbEnabled = false,
			AirAbsorption = false,
			Transmission = false,
			Distance = data.MaxDistance * Space.Scale,
			EmbeddedResource = new() { ResourceCompiler = "embed" }
		};
		if ( spatial ) Falloff( sound.SoundEvent, data );
		sound.Repeat = true;
		sound.MinRepeatTime = sound.MaxRepeatTime = 0;
		return sound;
	}

	/// <summary>Unity's rolloffs: logarithmic as s&amp;box's physical one, linear from min to max distance, custom over the max.</summary>
	static void Falloff( SoundEvent sound, AudioSourceData data )
	{
		if ( data.Rolloff == AudioSourceData.Logarithmic )
		{
			sound.FalloffMode = SoundFalloffMode.Physical;
			sound.MinDistance = MathF.Max( data.MinDistance * Space.Scale, 1 );
			return;
		}
		float near = data.MaxDistance > 0 ? Math.Clamp( data.MinDistance / data.MaxDistance, 0, 1 ) : 0;
		const int samples = 16;
		var curve = new Sandbox.Curve();
		for ( int i = 0; i <= samples; i++ )
		{
			float t = (float)i / samples;
			float gain = data.Rolloff == AudioSourceData.Linear
				? (t <= near ? 1 : 1 - (t - near) / (1 - near))
				: data.RolloffCurve.Evaluate( t );
			curve.AddPoint( new Sandbox.Curve.Frame( t, Math.Clamp( gain, 0, 1 ), 0, 0 ) { Mode = Sandbox.Curve.HandleMode.Linear } );
		}
		sound.FalloffMode = SoundFalloffMode.Curve;
		sound.Falloff = curve;
	}

	void AddAmbience( SceneNode room )
	{
		foreach ( var ambience in Host.AmbienceOf( room ) )
		{
			var files = ambience.Clips.Select( clip => Host.PathOf( clip ) is { } path ? SoundFile.Load( path ) : null ).ToList();
			if ( files.All( file => file is null ) ) continue;
			if ( !ambience.IsLoop )
			{
				var player = new GameObject( true, "Ambience" ).AddComponent<UnityAmbience>();
				player.Sounds = files;
				player.Once = [.. Enumerable.Range( 0, files.Count ).Where( i => ambience.Once is { } once && i < once.Length && once[i] )];
				player.Volume = ambience.Volume;
				player.FirstDelay = ambience.FirstDelay;
				player.MinDelay = ambience.MinDelay;
				player.MaxDelay = ambience.MaxDelay;
				continue;
			}
			var sound = new GameObject( true, "Ambience" ).AddComponent<SoundPointComponent>();
			sound.SoundEvent = new()
			{
				Sounds = files,
				Volume = ambience.Volume,
				UI = true,
				EmbeddedResource = new() { ResourceCompiler = "embed" }
			};
			sound.Repeat = true;
			sound.MinRepeatTime = sound.MaxRepeatTime = 0;
		}
	}
}
