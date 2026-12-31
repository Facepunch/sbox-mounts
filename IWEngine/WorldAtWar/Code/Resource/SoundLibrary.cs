using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed partial class SoundLibrary( GameMount host )
{
	const string Folder = "sound/";
	/// <summary>Zombies drown out their own voices when their steps are as loud as the game's files say.</summary>
	const float StepShare = 0.4f;
	const int MostLayers = 8;

	readonly Dictionary<string, ZoneSound> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Maps can have different recordings under the same name.</summary>
	readonly List<ZoneSound> _found = [];
	/// <summary>Which zone a recording is in.</summary>
	readonly Dictionary<string, string> _homes = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Recordings that are needed in the middle of a fight, as they were in their zone.</summary>
	readonly Dictionary<string, byte[]> _near = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, string> _paths = new( StringComparer.OrdinalIgnoreCase );

	static bool IsNear( string file ) => file.StartsWith( "sfx/levels/zombie/", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "sfx/character/", StringComparison.OrdinalIgnoreCase )
		|| file.StartsWith( "sfx/weapon/", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "sfx/projectile/", StringComparison.OrdinalIgnoreCase );
	static bool IsStep( string name ) => name.StartsWith( "step_", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "dogstep_", StringComparison.OrdinalIgnoreCase );
	static bool IsHound( ZoneSound sound ) => sound.Variants.Any( x => x.File.Contains( "hellhound", StringComparison.OrdinalIgnoreCase ) );
	/// <summary>How the names of the Marines' lines begin here. Verrückt has them under the names of those who came later.</summary>
	public const string Marine = "marine_";
	static bool IsLine( string name ) => name.StartsWith( "plr_", StringComparison.OrdinalIgnoreCase ) && name.Length > 5 && char.IsDigit( name[4] );
	static string Clean( string file ) => file.Replace( '\\', '/' );

	/// <summary>Take note of what a zone has. Its recordings that can't be read are left out.</summary>
	public void Add( string name, Zone zone )
	{
		foreach ( var (file, recording) in zone.Assets.Recordings )
		{
			if ( _homes.ContainsKey( file ) || recording.Size < WaveFile.HeadSize || !WaveFile.CanRead( zone.Bytes( recording.At, WaveFile.HeadSize ) ) ) continue;
			_homes[file] = name;
			if ( IsNear( file ) || WmaFile.CanRead( zone.Bytes( recording.At, WaveFile.HeadSize ) ) ) _near[file] = zone.Bytes( recording.At, recording.Size ).ToArray();
		}
		bool marines = name.Contains( "asylum", StringComparison.OrdinalIgnoreCase );
		_found.AddRange( zone.Assets.Sounds.Values.Where( x => x.Name is not null ).Select( x => marines && IsLine( x.Name ) ? x with { Name = Marine + x.Name[4..] } : x ) );
	}

	/// <summary>Mount every recording that has a name.</summary>
	public void Register( MountContext context )
	{
		var readable = new HashSet<string>( _found.SelectMany( x => x.Variants ).Select( x => Clean( x.File ) ).Distinct( StringComparer.OrdinalIgnoreCase ).Where( x => _homes.ContainsKey( x ) || host.HasRecording( Folder + x ) ), StringComparer.OrdinalIgnoreCase );
		int count( ZoneSound sound ) => sound.Variants.Count( x => readable.Contains( Clean( x.File ) ) );
		// Some maps have ordinary dogs under the names of their hounds
		foreach ( var group in _found.GroupBy( x => x.Name, StringComparer.OrdinalIgnoreCase ) )
			_names[group.Key] = group.OrderByDescending( x => count( x ) > 0 ).ThenByDescending( IsHound ).ThenByDescending( count ).First();
		_found.Clear();
		foreach ( var variant in _names.Values.SelectMany( x => x.Variants ) )
		{
			var file = Clean( variant.File );
			if ( _paths.ContainsKey( file ) || !readable.Contains( file ) ) continue;
			var path = $"sounds/{(file.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) ? file[..^4] : file).ToLowerInvariant()}";
			context.Add( ResourceType.Sound, path, new Loader( file, (variant.Flags & 1) != 0 ) );
			_paths[file] = $"mount://{GameMount.Id}/{path}.vsnd";
		}
	}

	byte[] Read( string file )
	{
		if ( _near.TryGetValue( file, out var data ) ) return data;
		if ( !_homes.TryGetValue( file, out var home ) ) return host.ReadFile( Folder + file );
		var zone = host.GetZone( home );
		var recording = zone.Assets.Recordings[file];
		return zone.Bytes( recording.At, recording.Size ).ToArray();
	}

	public bool Has( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Any( x => _paths.ContainsKey( Clean( x.File ) ) );

	/// <summary>From how far away it can be heard.</summary>
	public float ReachOf( string name ) => name is not null && _names.TryGetValue( name, out var sound ) ? sound.Variants.Max( x => MathF.Max( x.MaxDistance, x.MinDistance + 1 ) ) : 0;

	/// <summary>How long recordings are in seconds. The engine only knows that once it has played them.</summary>
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> _lengths = new( StringComparer.OrdinalIgnoreCase );
	void Measure( string file, Wave wave ) => _lengths[file] = wave.Data.Length / 2f / Math.Max( 1, wave.Channels ) / Math.Max( 1, wave.Rate );

	/// <summary>How long it is in seconds, or 0 before it has been unpacked.</summary>
	public float LengthOf( string name ) => Has( name ) ? _names[name].Variants.Max( x => _lengths.GetValueOrDefault( Clean( x.File ) ) ) : 0;

	/// <summary>Play one of a sound's variants on an object, with everything that belongs to it.</summary>
	public SoundHandle Play( string name, GameObject source, Vector3 offset )
	{
		SoundHandle first = null;
		if ( !source.IsValid() ) return null;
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

	/// <summary>Play something bursting on a kind of ground, which most weapons have their own recordings for.</summary>
	public void PlayBurst( string sound, string ground, Vector3 position ) => PlayAt( FirstOf( $"{sound}_{ground}", sound, $"grenade_explode_{ground}", "grenade_explode" ), position );

	/// <summary>The first of these that there is, or null.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( Has );

	/// <summary>Play a sound for just this player, as close as can be, with everything that belongs to it.</summary>
	public void PlayFlat( string name )
	{
		foreach ( var layer in Layers( name ) ) StartFlat( layer );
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

	/// <summary>Play a sound at a spot.</summary>
	public void PlayAt( string name, Vector3 position )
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
		if ( name is null || !_names.TryGetValue( name, out var sound ) ) return null;
		var playable = sound.Variants.Where( x => _paths.ContainsKey( Clean( x.File ) ) ).ToArray();
		if ( playable.Length == 0 ) return null;
		var variant = Game.Random.FromArray( playable );
		if ( SoundFile.Load( _paths[Clean( variant.File )] ) is not { } file ) return null;
		float volume = Game.Random.Float( variant.MinVolume, variant.MaxVolume ) * (IsStep( name ) ? StepShare : 1);
		var handle = Sound.PlayFile( file, MathF.Min( 1, volume ), Game.Random.Float( variant.MinPitch, variant.MaxPitch ) );
		if ( !handle.IsValid() ) return null;
		handle.Position = position;
		handle.DistanceAttenuation = true;
		handle.MinDistance = variant.MinDistance;
		handle.Distance = MathF.Max( variant.MaxDistance, variant.MinDistance + 1 );
		return handle;
	}

	sealed class Loader( string file, bool looping ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			try
			{
				if ( Host.Sounds is not { } sounds ) return null;
				if ( !sounds._ready.TryGetValue( file, out var wave ) )
				{
					if ( sounds.Read( file ) is not { } data ) return null;
					wave = WaveFile.Read( data );
					sounds.Measure( file, wave );
				}
				return SoundFile.FromPcm( Path, wave.Data, new SoundFile.PcmOptions { Channels = wave.Channels, Rate = (uint)wave.Rate, Bits = 16, Loop = looping } );
			}
			catch ( InvalidDataException e ) { Host.LogWarning( $"Couldn't read sound {file}: {e.Message}" ); }
			return null;
		}
	}
}
