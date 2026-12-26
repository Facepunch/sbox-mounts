using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host )
{
	const string Folder = "sound/";
	const int MostLayers = 8;

	readonly Dictionary<string, ZoneSound> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Maps can have different recordings under the same name.</summary>
	readonly List<ZoneSound> _found = [];
	/// <summary>Which zone a recording is in.</summary>
	readonly Dictionary<string, string> _homes = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Recordings that can be needed at any time, such as those of guns. Those of a map are read with it.</summary>
	readonly Dictionary<string, ZoneRecording> _near = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _paths = new( StringComparer.OrdinalIgnoreCase );

	static string Clean( string file ) => file.Replace( '\\', '/' );
	static bool IsPlain( ZoneRecording recording ) => recording is { Kind: 1, Bits: 16, Channels: 1 or 2, Rate: > 0 };

	/// <summary>Take note of what a zone has.</summary>
	/// <param name="keep">Its recordings have to be there all the time.</param>
	/// <param name="which">Only these names, or null for all of them.</param>
	public void Add( string zone, ZoneAssets assets, bool keep, HashSet<string> which = null )
	{
		var sounds = assets.Sounds.Values.Where( x => x.Name is not null && (which is null || which.Contains( x.Name )) ).ToArray();
		_found.AddRange( sounds );
		var wanted = which is null ? null : sounds.SelectMany( x => x.Variants ).Select( x => Clean( x.File ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, recording) in assets.Recordings )
		{
			var file = Clean( name );
			if ( !IsPlain( recording ) || wanted?.Contains( file ) == false || !_homes.TryAdd( file, zone ) ) continue;
			if ( keep ) _near[file] = recording;
		}
	}

	/// <summary>Mount every recording that has a name.</summary>
	public void Register( MountContext context )
	{
		bool isThere( ZoneSoundVariant variant ) => Clean( variant.File ) is var file && (_homes.ContainsKey( file ) || host.HasFile( Folder + file ));
		foreach ( var group in _found.GroupBy( x => x.Name, StringComparer.OrdinalIgnoreCase ) ) _names[group.Key] = group.MaxBy( x => x.Variants.Count( isThere ) );
		_found.Clear();
		foreach ( var variant in _names.Values.SelectMany( x => x.Variants ) )
		{
			var file = Clean( variant.File );
			if ( _paths.ContainsKey( file ) || !isThere( variant ) ) continue;
			var path = $"sounds/{Path.ChangeExtension( file, null ).ToLowerInvariant()}";
			context.Add( ResourceType.Sound, path, new Loader( file, (variant.Flags & 1) != 0 ) );
			_paths[file] = $"mount://{GameMount.Id}/{path}.vsnd";
		}
	}

	ZoneRecording Find( string file )
	{
		if ( _near.TryGetValue( file, out var recording ) ) return recording;
		if ( !_homes.TryGetValue( file, out var home ) ) return null;
		var all = host.GetZone( home ).Assets.Recordings;
		return all.GetValueOrDefault( file ) ?? all.GetValueOrDefault( file.Replace( '/', '\\' ) );
	}

	public bool Has( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Any( x => _paths.ContainsKey( Clean( x.File ) ) );

	/// <summary>The first of these that there is, or null.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( Has );

	/// <summary>Any of those whose names begin like this, such as all the screams of a country, or null.</summary>
	public string AnyOf( string start )
	{
		if ( !_groups.TryGetValue( start, out var group ) ) _groups[start] = group = _names.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) && Has( x ) ).ToArray();
		return group.Length > 0 ? Game.Random.FromArray( group ) : null;
	}
	readonly Dictionary<string, string[]> _groups = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What a soldier says in the voice of his country, or null.</summary>
	/// <param name="what">Such as "pain" or "enemysighted".</param>
	public string LineOf( string what, string nation )
	{
		var line = what switch { "enemysighted" => "threat_infantry_generic", "grenadeattack" => "inform_attack_grenade", "flashattack" => "inform_attack_flashbang", "smokeattack" => "inform_attack_smoke", "stunattack" => "inform_attack_stun", "enemykilled" => "inform_killfirm_infantry", "friendlost" => "reaction_casualty_generic", "reloading" => "inform_reloading_generic", "suppressed" => "inform_suppressed_generic", _ => null };
		return line is null ? AnyOf( $"generic_{what}_{nation}_" ) : FirstOf( $"{SoldierKind.VoiceOf( nation )}_1_{line}" );
	}

	/// <summary>Play a sound that depends on what it is on, such as steps.</summary>
	public void PlayOn( string start, string ground, Vector3 position, float loud = 1 ) => PlayAt( FirstOf( $"{start}_{ground}", $"{start}_default", $"{start}_dirt" ), position, loud );

	/// <summary>Play one of a sound's variants on an object, with everything that belongs to it.</summary>
	public SoundHandle Play( string name, GameObject source, Vector3 offset )
	{
		SoundHandle first = null;
		if ( !source.IsValid() || Replay.Hears( name, source.WorldTransform.PointToWorld( offset ) ) ) return null;
		foreach ( var layer in Layers( name ) )
		{
			if ( Start( layer, source.WorldTransform.PointToWorld( offset ) ) is not { } handle ) continue;
			handle.Parent = source;
			handle.LocalTransform = new Transform( offset );
			handle.FollowParent = true;
			first ??= handle;
		}
		return first;
	}

	/// <summary>Play a sound for just this player, as close as can be, with everything that belongs to it.</summary>
	/// <returns>The first of them.</returns>
	public SoundHandle PlayFlat( string name )
	{
		SoundHandle first = null;
		foreach ( var layer in Layers( name ) )
		{
			var next = StartFlat( layer );
			first ??= next;
		}
		return first;
	}

	/// <summary>Begin a sound that's all around this player and goes on until someone stops it.</summary>
	public SoundHandle StartFlat( string name )
	{
		if ( Start( name, Vector3.Zero ) is not { } handle ) return null;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		return handle;
	}

	/// <summary>Like <see cref="StartFlat"/>, with everything that belongs to it.</summary>
	public IEnumerable<SoundHandle> StartAll( string name ) => Layers( name ).Select( StartFlat ).Where( x => x is not null ).ToArray();

	/// <summary>Begin a sound at a spot, without those that it brings along.</summary>
	public SoundHandle StartAt( string name, Vector3 position ) => Start( name, position );

	/// <summary>From how far away it can be heard.</summary>
	public float ReachOf( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Length > 0 ? sound.Variants.Max( x => MathF.Max( x.MaxDistance, x.MinDistance + 1 ) ) : 0;

	/// <summary>Play a sound at a spot.</summary>
	/// <param name="loud">Which share of its volume to use.</param>
	public void PlayAt( string name, Vector3 position, float loud = 1 )
	{
		if ( name is null || Replay.Hears( name, position ) ) return;
		foreach ( var layer in Layers( name ) )
			if ( Start( layer, position ) is { } handle && loud < 1 ) handle.Volume *= loud;
	}

	/// <summary>Play the sound that an effect makes, which a replay gets by showing that effect again.</summary>
	public void PlayWith( string name, Vector3 position )
	{
		foreach ( var layer in Layers( name ) ) Start( layer, position );
	}

	/// <summary>A sound and those it brings along, which can bring more.</summary>
	IEnumerable<string> Layers( string name )
	{
		for ( int i = 0; i < MostLayers && name is { Length: > 0 } && _names.TryGetValue( name, out var sound ); i++ )
		{
			yield return name;
			name = sound.Variants.Select( x => x.Layer ).FirstOrDefault( x => x is { Length: > 0 } );
		}
	}

	SoundHandle Start( string name, Vector3 position )
	{
		if ( Application.IsDedicatedServer || name is null || !_names.TryGetValue( name, out var sound ) ) return null;
		var playable = sound.Variants.Where( x => _paths.ContainsKey( Clean( x.File ) ) ).ToArray();
		if ( playable.Length == 0 ) return null;
		var variant = Game.Random.FromArray( playable );
		if ( FileOf( Clean( variant.File ), (variant.Flags & 1) != 0 ) is not { } file ) return null;
		var handle = Sound.PlayFile( file, MathF.Min( 1, Game.Random.Float( variant.MinVolume, variant.MaxVolume ) ), Game.Random.Float( variant.MinPitch, variant.MaxPitch ) );
		if ( !handle.IsValid() ) return null;
		handle.Position = position;
		handle.DistanceAttenuation = true;
		handle.MinDistance = variant.MinDistance;
		handle.Distance = MathF.Max( variant.MaxDistance, variant.MinDistance + 1 );
		return handle;
	}

	readonly Dictionary<(string File, bool Loops), SoundFile> _made = [];

	/// <summary>
	/// Recordings to play are made here instead of coming out of the mount. Long ones from there end right away, and
	/// whatever the engine looks for before the game is mounted stays silent from then on.
	/// </summary>
	/// <param name="looping">One sound can go on and on with what another plays once, like the heartbeat.</param>
	SoundFile FileOf( string file, bool looping )
	{
		var key = (file.ToLowerInvariant(), looping);
		if ( _made.TryGetValue( key, out var known ) && known.IsValid() ) return known;
		return _made[key] = Make( file, $"{GameMount.Id}_live_{Path.ChangeExtension( file, null ).Replace( '/', '_' ).ToLowerInvariant()}{(looping ? "_loop" : "")}", looping );
	}

	/// <param name="name">What the engine should know it by.</param>
	SoundFile Make( string file, string name, bool looping )
	{
		SoundFile plain( byte[] data, int channels, int rate ) => SoundFile.FromPcm( name, data, new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, Bits = 16, Loop = looping } );
		if ( Find( file ) is { } own ) return plain( own.Data, own.Channels, own.Rate );
		if ( host.ReadFile( Folder + file ) is not { } data ) return null;
		if ( file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase ) ) return SoundFile.FromMp3( name, data, new SoundFile.LoadOptions { Loop = looping } );
		try
		{
			var wave = WaveFile.Read( data );
			return plain( wave.Data, wave.Channels, wave.Rate );
		}
		catch ( InvalidDataException e ) { host.LogWarning( $"Couldn't read sound {file}: {e.Message}" ); }
		return null;
	}

	sealed class Loader( string file, bool looping ) : ResourceLoader<GameMount>
	{
		protected override object Load() => Host.Sounds?.Make( file, file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase ) ? $"{GameMount.Id}_{file[..^4].Replace( '/', '_' )}.vsnd" : Path, looping );
	}
}
