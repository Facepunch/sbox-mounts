namespace IWEngine;

/// <summary>One recording and how it is to be played.</summary>
/// <param name="File">Its path in the game's folder of sounds.</param>
readonly record struct SoundTake( string File, float MinVolume, float MaxVolume, float MinPitch, float MaxPitch, float MinDistance, float MaxDistance, bool Loops );

/// <summary>Plays an installation's recordings by the names the game knows them by. Where those come from is up to each game.</summary>
abstract class SoundPlayer( IWMount host )
{
	protected const string Folder = "sound/";
	/// <summary>How many sounds one can bring along.</summary>
	const int MostLayers = 8;

	public abstract bool Has( string name );
	protected abstract IEnumerable<string> Names { get; }
	/// <summary>One of a sound's variants, or null when none can be played.</summary>
	protected abstract SoundTake? Pick( string name );
	/// <param name="distance">How far away it is, for those that sound different then.</param>
	protected virtual SoundTake? Pick( string name, float distance ) => Pick( name );
	/// <summary>The sound that always comes with another, or null.</summary>
	protected virtual string LayerOf( string name ) => null;
	/// <summary>A recording that isn't a file of its own, or null.</summary>
	protected virtual (byte[] Data, int Channels, int Rate)? FindPlain( string file ) => null;
	/// <summary>How it carries.</summary>
	protected virtual void Tune( SoundHandle handle ) { }
	/// <summary>Whether something else plays it instead, because an old moment is shown.</summary>
	protected abstract bool IsHeld( string name, Vector3 position );

	/// <summary>The first of these that there is, or null.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( Has );

	readonly Dictionary<string, string[]> _groups = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Any of those whose names begin like this, such as all the screams of a country, or null.</summary>
	public string AnyOf( string start )
	{
		if ( !_groups.TryGetValue( start, out var group ) ) _groups[start] = group = Names.Where( x => x.StartsWith( start, StringComparison.OrdinalIgnoreCase ) && Has( x ) ).ToArray();
		return group.Length > 0 ? Game.Random.FromArray( group ) : null;
	}

	/// <summary>A sound and those it brings along, which can bring more.</summary>
	protected IEnumerable<string> Layers( string name )
	{
		for ( int i = 0; i < MostLayers && name is { Length: > 0 }; i++ )
		{
			yield return name;
			name = LayerOf( name );
		}
	}

	/// <summary>Play a sound on an object, with everything that belongs to it.</summary>
	public SoundHandle Play( string name, GameObject source, Vector3 offset = default )
	{
		SoundHandle first = null;
		if ( name is null || !source.IsValid() || IsHeld( name, source.WorldTransform.PointToWorld( offset ) ) ) return null;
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

	/// <summary>Play a sound at a spot, with everything that belongs to it.</summary>
	/// <param name="loud">Which share of its volume to use.</param>
	public SoundHandle PlayAt( string name, Vector3 position, float loud = 1 ) => name is null || IsHeld( name, position ) ? null : PlayWith( name, position, loud );

	/// <summary>Play the sound that an effect makes, which a replay gets by showing that effect again.</summary>
	public SoundHandle PlayWith( string name, Vector3 position, float loud = 1 )
	{
		SoundHandle first = null;
		foreach ( var layer in Layers( name ) )
		{
			if ( Start( layer, position ) is not { } handle ) continue;
			if ( loud < 1 ) handle.Volume *= loud;
			first ??= handle;
		}
		return first;
	}

	/// <summary>Play a sound that depends on what it's on, such as steps.</summary>
	public void PlayOn( string start, string ground, Vector3 position, float loud = 1 ) => PlayAt( FirstOf( $"{start}_{ground}", $"{start}_default", $"{start}_dirt" ), position, loud );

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
		if ( Start( name, null ) is not { } handle ) return null;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		return handle;
	}

	/// <summary>Like <see cref="StartFlat"/>, with everything that belongs to it.</summary>
	public IEnumerable<SoundHandle> StartAll( string name ) => Layers( name ).Select( StartFlat ).Where( x => x is not null ).ToArray();

	/// <summary>Begin a sound at a spot, without those that it brings along.</summary>
	public SoundHandle StartAt( string name, Vector3 position ) => Start( name, position );

	/// <param name="position">Null when it's all around.</param>
	SoundHandle Start( string name, Vector3? position )
	{
		if ( Application.IsDedicatedServer || name is null || Pick( name, position?.Distance( Sound.Listener.Position ) ?? 0 ) is not { } take || FileOf( take.File, take.Loops ) is not { } file ) return null;
		var handle = Sound.PlayFile( file, MathF.Min( 1, Game.Random.Float( take.MinVolume, take.MaxVolume ) ), Game.Random.Float( take.MinPitch, take.MaxPitch ) );
		if ( !handle.IsValid() ) return null;
		handle.Position = position ?? Vector3.Zero;
		handle.DistanceAttenuation = true;
		Tune( handle );
		handle.MinDistance = take.MinDistance;
		handle.Distance = MathF.Max( take.MaxDistance, take.MinDistance + 1 );
		return handle;
	}

	readonly Dictionary<(string File, bool Loops), SoundFile> _made = [];

	/// <summary>
	/// Recordings to play are made here instead of coming out of the mount. Long ones from there end right away, and
	/// whatever the engine looks for before the game is mounted stays silent from then on.
	/// </summary>
	/// <param name="looping">One sound can go on and on with what another plays once, like a heartbeat.</param>
	SoundFile FileOf( string file, bool looping )
	{
		var key = (file.ToLowerInvariant(), looping);
		if ( _made.TryGetValue( key, out var known ) && known.IsValid() ) return known;
		return _made[key] = Make( file, $"{host.Ident}_live_{NameOf( file )}{(looping ? "_loop" : "")}", looping );
	}

	/// <summary>Make a recording before anyone plays it.</summary>
	protected void Ready( string file, bool looping ) => FileOf( file, looping );

	static string NameOf( string file ) => Path.ChangeExtension( file, null ).Replace( '/', '_' ).ToLowerInvariant();
	static bool IsMusic( string file ) => file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase );

	/// <summary>How long recordings are in seconds. The engine only knows that once it has played them.</summary>
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> _lengths = new( StringComparer.OrdinalIgnoreCase );
	protected float LengthOfFile( string file ) => _lengths.GetValueOrDefault( file );

	/// <param name="name">What the engine should know it by.</param>
	SoundFile Make( string file, string name, bool looping )
	{
		SoundFile plain( byte[] data, int channels, int rate )
		{
			_lengths[file] = data.Length / 2f / Math.Max( 1, channels ) / Math.Max( 1, rate );
			return SoundFile.FromPcm( name, data, new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, Bits = 16, Loop = looping } );
		}
		try
		{
			if ( FindPlain( file ) is { } own ) return plain( own.Data, own.Channels, own.Rate );
			if ( host.ReadFile( Folder + file ) is not { } data ) return null;
			if ( IsMusic( file ) ) return SoundFile.FromMp3( name, data, new SoundFile.LoadOptions { Loop = looping } );
			var wave = WaveFile.Read( data );
			return plain( wave.Data, wave.Channels, wave.Rate );
		}
		catch ( InvalidDataException e ) { host.LogWarning( $"Couldn't read sound {file}: {e.Message}" ); }
		return null;
	}

	readonly HashSet<string> _listed = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>List a recording as a resource of the mount, once.</summary>
	protected void List( MountContext context, string file, bool looping )
	{
		if ( _listed.Add( file ) ) context.Add( ResourceType.Sound, $"sounds/{Path.ChangeExtension( file, null ).ToLowerInvariant()}", new Loader( file, looping ) );
	}
	protected bool IsListed( string file ) => _listed.Contains( file );

	// The class it comes from has a folder of its own
	sealed class Loader( string file, bool looping ) : ResourceLoader<IWMount>
	{
		// The engine would look for an mp3 on the disk by its mounted name
		protected override object Load() => Host.Speaker?.Make( file, IsMusic( file ) ? $"{Host.Ident}_{NameOf( file )}.vsnd" : Path, looping );
	}
}
