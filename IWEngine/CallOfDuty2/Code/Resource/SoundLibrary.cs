using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host )
{
	const string Folder = "sound/";

	readonly Dictionary<string, List<SoundVariant>> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The map whose sounds are to be heard. Many are different for snow, sand and towns.</summary>
	internal string Map { get; set; } = "mp_carentan";
	readonly HashSet<string> _mounted = new( StringComparer.OrdinalIgnoreCase );

	public void Add( string name, SoundVariant variant )
	{
		if ( !host.HasFile( Folder + variant.File ) ) return;
		if ( !_names.TryGetValue( name, out var own ) ) _names[name] = own = [];
		own.Add( variant );
	}

	/// <summary>Mount every recording that has a name.</summary>
	public void Register( MountContext context )
	{
		foreach ( var variant in _names.Values.SelectMany( x => x ) )
		{
			if ( !_mounted.Add( variant.File ) ) continue;
			var path = $"sounds/{(variant.File.LastIndexOf( '.' ) is > 0 and var end ? variant.File[..end] : variant.File).ToLowerInvariant()}";
			context.Add( ResourceType.Sound, path, new Loader( variant.File, variant.Looping ) );
		}
	}

	public bool Has( string name ) => name is not null && _names.ContainsKey( name );
	/// <summary>The first of these that there is, or null.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( Has );

	/// <summary>Any of the sounds whose names begin like this, or null.</summary>
	public string AnyOf( string start ) => _names.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ).ToArray() is { Length: > 0 } found ? Game.Random.FromArray( found ) : null;

	/// <summary>What a soldier of a country says in a voice of his own, or null.</summary>
	/// <param name="what">Such as "pain" or "enemysighted".</param>
	/// <param name="voice">Any number that stays the same for him.</param>
	public string LineOf( string what, string nation, int voice )
	{
		var line = what switch { "enemysighted" => "contact_generic", "grenadeattack" => "attacking_grenade", "enemykilled" => "killconfirm_infantry", "reloading" => "reloading_generic", "grenadedanger" => "incoming_grenade", _ => null };
		if ( line is null ) return AnyOf( $"generic_{what}_{nation}_" );
		var people = nation switch { "american" => "US", "british" => "UK", "russian" => "RU", _ => "GE" };
		return FirstOf( $"{people}_{voice & 3}_inform_{line}", $"{people}_0_inform_{line}" );
	}

	/// <summary>How long recordings are in seconds. The engine only knows that once it has played them.</summary>
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> _lengths = new( StringComparer.OrdinalIgnoreCase );
	public float LengthOf( string name ) => Has( name ) ? _names[name].Max( x => _lengths.GetValueOrDefault( x.File ) ) : 0;

	/// <summary>Play one of a sound's variants on an object.</summary>
	public SoundHandle Play( string name, GameObject source, Vector3 offset = default )
	{
		if ( !source.IsValid() || Start( name, source.WorldTransform.PointToWorld( offset ) ) is not { } handle ) return null;
		handle.Parent = source;
		handle.LocalTransform = new Transform( offset );
		handle.FollowParent = true;
		return handle;
	}

	/// <summary>Play a sound at a spot.</summary>
	public SoundHandle PlayAt( string name, Vector3 position ) => Start( name, position );

	/// <summary>Play the sound that an effect makes, which a replay gets by showing that effect again.</summary>
	public SoundHandle PlayWith( string name, Vector3 position ) => Start( name, position, false );

	/// <summary>Play a sound that depends on what it's on, such as steps.</summary>
	public void PlayOn( string start, string ground, Vector3 position, float volume = 1 )
	{
		if ( Start( FirstOf( $"{start}_{ground}", $"{start}_default", $"{start}_dirt" ), position ) is { } handle ) handle.Volume *= volume;
	}

	/// <summary>Play a sound that's all around this player.</summary>
	public SoundHandle PlayFlat( string name )
	{
		if ( Start( name, Vector3.Zero, false ) is not { } handle ) return null;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		return handle;
	}

	readonly Dictionary<string, SoundFile> _files = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Recordings to play are made here instead of coming out of the mount. An mp3 from there ends right away, and
	/// whatever the engine looks for before the game is mounted stays silent from then on.
	/// </summary>
	SoundFile FileOf( string file )
	{
		if ( _files.TryGetValue( file, out var known ) && known.IsValid() ) return known;
		return _files[file] = Make( file, $"{GameMount.Id}_live_{file[..^4].Replace( '/', '_' )}", _names.Values.Any( x => x.Any( y => y.File == file && y.Looping ) ) );
	}

	/// <param name="name">What the engine should know it by.</param>
	SoundFile Make( string file, string name, bool looping )
	{
		if ( host.ReadFile( Folder + file ) is not { } data ) return null;
		try
		{
			if ( IsMusic( file ) ) return SoundFile.FromMp3( name, data, new SoundFile.LoadOptions { Loop = looping } );
			var wave = WaveFile.Read( data );
			_lengths[file] = wave.Data.Length / 2f / Math.Max( 1, wave.Channels ) / Math.Max( 1, wave.Rate );
			return SoundFile.FromPcm( name, wave.Data, new SoundFile.PcmOptions { Channels = wave.Channels, Rate = (uint)wave.Rate, Bits = 16, Loop = looping } );
		}
		catch ( InvalidDataException e ) { host.LogWarning( $"Couldn't read sound {file}: {e.Message}" ); }
		return null;
	}

	static bool IsMusic( string file ) => file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase );

	/// <summary>Everything gets quieter evenly up to where it can't be heard, so that shots carry over a whole map. The engine's own way leaves next to nothing of them after a few steps.</summary>
	static Curve Fade => new( new Curve.Frame( 0, 1, 1, -1 ), new Curve.Frame( 1, 0, 1, -1 ) );

	SoundHandle Start( string name, Vector3 position, bool isNew = true )
	{
		if ( Application.IsDedicatedServer || name is null || !_names.TryGetValue( name, out var variants ) ) return null;
		var own = variants.Where( x => x.IsOn( Map ) ).ToList();
		var variant = Game.Random.FromList( own.Count > 0 ? own : variants );
		if ( isNew && !variant.Looping && Replay.Hears( name, position ) || FileOf( variant.File ) is not { } file ) return null;
		var handle = Sound.PlayFile( file, MathF.Min( 1, Game.Random.Float( variant.MinVolume, variant.MaxVolume ) ), Game.Random.Float( variant.MinPitch, variant.MaxPitch ) );
		if ( !handle.IsValid() ) return null;
		handle.Position = position;
		handle.DistanceAttenuation = true;
		// Walls don't stop sounds in this game
		handle.OcclusionEnabled = false;
		handle.FalloffMode = SoundFalloffMode.Curve;
		handle.Falloff = Fade;
		handle.MinDistance = variant.MinDistance;
		handle.Distance = MathF.Max( variant.MaxDistance, variant.MinDistance + 1 );
		return handle;
	}

	// The class it comes from has a folder of its own
	sealed class Loader( string file, bool looping ) : ResourceLoader<GameMount>
	{
		// The engine would look for an mp3 on the disk by its mounted name
		protected override object Load() => Host.Sounds?.Make( file, IsMusic( file ) ? $"{GameMount.Id}_{file[..^4].Replace( '/', '_' )}.vsnd" : Path, looping );
	}
}
