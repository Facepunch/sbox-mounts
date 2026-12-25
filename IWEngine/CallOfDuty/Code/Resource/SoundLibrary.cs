using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host )
{
	const string Folder = "sound/";

	readonly Dictionary<string, List<SoundVariant>> _names = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _paths = new( StringComparer.OrdinalIgnoreCase );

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
			if ( _paths.ContainsKey( variant.File ) ) continue;
			var path = $"sounds/{(variant.File.LastIndexOf( '.' ) is > 0 and var end ? variant.File[..end] : variant.File).ToLowerInvariant()}";
			context.Add( ResourceType.Sound, path, new Loader( variant.File, variant.Looping ) );
			_paths[variant.File] = $"mount://{GameMount.Id}/{path}.vsnd";
		}
	}

	public bool Has( string name ) => name is not null && _names.ContainsKey( name );
	/// <summary>The first of these that there is, or null.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( Has );

	/// <summary>Any of the sounds whose names begin like this, or null.</summary>
	public string AnyOf( string start ) => _names.Keys.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ).ToArray() is { Length: > 0 } found ? Game.Random.FromArray( found ) : null;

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

	readonly Dictionary<string, SoundFile> _music = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>An mp3 that comes out of the mount like everything else ends right away, so those are made here.</summary>
	SoundFile FileOf( string file )
	{
		if ( !IsMusic( file ) ) return SoundFile.Load( _paths[file] );
		if ( _music.TryGetValue( file, out var known ) && known.IsValid() ) return known;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } mount || mount.ReadFile( Folder + file ) is not { } data ) return null;
		return _music[file] = SoundFile.FromMp3( $"{GameMount.Id}_live_{file[..^4].Replace( '/', '_' )}", data, new SoundFile.LoadOptions { Loop = _names.Values.Any( x => x.Any( y => y.File == file && y.Looping ) ) } );
	}

	static bool IsMusic( string file ) => file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase );

	/// <summary>Everything gets quieter evenly up to where it can't be heard, so that shots carry over a whole map. The engine's own way leaves next to nothing of them after a few steps.</summary>
	static Curve Fade => new( new Curve.Frame( 0, 1, 1, -1 ), new Curve.Frame( 1, 0, 1, -1 ) );

	SoundHandle Start( string name, Vector3 position, bool isNew = true )
	{
		if ( Application.IsDedicatedServer || name is null || !_names.TryGetValue( name, out var variants ) ) return null;
		var variant = Game.Random.FromList( variants );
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
		protected override object Load()
		{
			if ( Host.Sounds is not { } sounds || Host.ReadFile( SoundLibrary.Folder + file ) is not { } data ) return null;
			try
			{
				// The engine would look for those on the disk by their mounted name
				if ( IsMusic( file ) ) return SoundFile.FromMp3( $"{GameMount.Id}_{file[..^4].Replace( '/', '_' )}.vsnd", data, new SoundFile.LoadOptions { Loop = looping } );
				var wave = WaveFile.Read( data );
				sounds._lengths[file] = wave.Data.Length / 2f / Math.Max( 1, wave.Channels ) / Math.Max( 1, wave.Rate );
				return SoundFile.FromPcm( Path, wave.Data, new SoundFile.PcmOptions { Channels = wave.Channels, Rate = (uint)wave.Rate, Bits = 16, Loop = looping } );
			}
			catch ( InvalidDataException e ) { Host.LogWarning( $"Couldn't read sound {file}: {e.Message}" ); }
			return null;
		}
	}
}
