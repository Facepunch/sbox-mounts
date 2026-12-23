using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host )
{
	/// <summary>
	/// The game mixes everything far quieter than s&amp;box does: a groan is at 6% and a gunshot under 80%.
	/// This brings its characters to the level of others in Sandbox.
	/// </summary>
	const float Gain = 4;
	const int MostLayers = 4;

	readonly Dictionary<string, ZoneSound> _names = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<uint, string> _paths = [];
	ZoneSoundGroup[] _groups = [];
	ZoneSoundCurve[] _curves = [];

	public void Add( IEnumerable<ZoneSound> sounds )
	{
		foreach ( var sound in sounds ) _names.TryAdd( sound.Name, sound );
	}

	public void SetMix( ZoneSoundGroup[] groups, ZoneSoundCurve[] curves )
	{
		if ( groups.Length > 0 ) (_groups, _curves) = (groups, curves);
	}

	static bool IsFootstep( string name ) => name.StartsWith( "fly_step", StringComparison.OrdinalIgnoreCase )
		|| name.StartsWith( "fly_servo", StringComparison.OrdinalIgnoreCase ) || name.Equals( "zmb_leaper_run", StringComparison.OrdinalIgnoreCase );

	/// <summary>The game's fade as s&amp;box wants it: from the source instead of from the smallest distance.</summary>
	Curve? Fade( ZoneSoundVariant variant )
	{
		if ( variant.Curve >= _curves.Length || variant.MaxDistance <= variant.MinDistance ) return null;
		float near = variant.MinDistance / (float)variant.MaxDistance;
		var frames = _curves[variant.Curve].Points.Select( x => new Curve.Frame( near + (1 - near) * x.X, x.Y ) { Mode = Curve.HandleMode.Linear } );
		return new Curve( near > 0 ? frames.Prepend( new Curve.Frame( 0, 1 ) { Mode = Curve.HandleMode.Linear } ) : frames );
	}

	/// <summary>Mount every recording that has a name.</summary>
	public void Register( MountContext context, IReadOnlyList<SoundBank> banks )
	{
		var home = new Dictionary<uint, SoundBank>();
		foreach ( var bank in banks )
			foreach ( var id in bank.Ids ) home.TryAdd( id, bank );

		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var variant in _names.Values.SelectMany( x => x.Variants ) )
		{
			if ( _paths.ContainsKey( variant.Id ) || !home.TryGetValue( variant.Id, out var bank ) ) continue;
			var path = CleanPath( variant );
			// The same recording can be in there at two qualities
			if ( !taken.Add( path ) ) taken.Add( path = $"{path}_{variant.Id:x8}" );
			context.Add( ResourceType.Sound, path, new Loader( bank, variant.Id, variant.Looping ) );
			_paths[variant.Id] = $"mount://{host.Ident}/{path}.vsnd";
		}
	}

	/// <summary>raw\sound\zmb\ai\leaper\close\close_00.LN55.pc.snd is sounds/zmb/ai/leaper/close/close_00.</summary>
	static string CleanPath( ZoneSoundVariant variant )
	{
		var path = variant.File.Replace( '\\', '/' ).ToLowerInvariant();
		int start = path.IndexOf( "sound/", StringComparison.Ordinal ), dot = path.IndexOf( '.', path.LastIndexOf( '/' ) + 1 );
		if ( dot > 0 ) path = path[..dot];
		if ( start >= 0 ) path = path[(start + 6)..];
		return path.Length == 0 ? $"sounds/unnamed/{variant.Id:x8}" : $"sounds/{path}";
	}

	/// <summary>Every name this can play that starts like this.</summary>
	public string[] Find( string start ) => _names.Values.Where( x => x.Name.StartsWith( start, StringComparison.OrdinalIgnoreCase ) && Has( x.Name ) ).Select( x => x.Name ).Order().ToArray();

	public bool Has( string name ) => _names.TryGetValue( name, out var sound ) && sound.Variants.Any( x => _paths.ContainsKey( x.Id ) );

	/// <summary>The first of these names that there is a recording for.</summary>
	public string FirstOf( params string[] names ) => names.FirstOrDefault( x => x is not null && Has( x ) );

	/// <summary>Play one of a sound's variants on an object, as loud and as far as the game has it.</summary>
	public SoundHandle Play( string name, GameObject source, Vector3 offset )
	{
		if ( !source.IsValid() || Start( name, out var variant, out bool step ) is not { } handle ) return null;
		handle.Parent = source;
		handle.LocalTransform = new Transform( offset );
		handle.FollowParent = true;
		Place( handle, variant, source.WorldTransform.PointToWorld( offset ) );
		if ( step && Fade( variant ) is { } fade ) handle.Falloff = fade;
		return handle;
	}

	/// <summary>Play a sound at a spot, such as where a bullet hit.</summary>
	public void PlayAt( string name, Vector3 position )
	{
		foreach ( var layer in Layers( name ) )
			if ( Start( layer, out var variant, out _ ) is { } handle ) Place( handle, variant, position );
	}

	/// <summary>Begin a sound that goes on until someone stops it, at a spot.</summary>
	public SoundHandle Start( string name, Vector3 position )
	{
		if ( Start( name, out var variant, out _ ) is not { } handle ) return null;
		Place( handle, variant, position );
		return handle;
	}

	/// <summary>Begin a sound that's all around this player and goes on until someone stops it.</summary>
	public SoundHandle StartFlat( string name ) => Start( name, out _, out _ ) is { } handle ? Flatten( handle ) : null;

	static SoundHandle Flatten( SoundHandle handle )
	{
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		return handle;
	}

	/// <summary>Play a sound on an object with everything that belongs to it, such as the echo of a shot.</summary>
	public void PlayLayered( string name, GameObject source )
	{
		foreach ( var layer in Layers( name ) ) Play( layer, source, Vector3.Zero );
	}

	/// <summary>Play a sound for just this player, as close as can be, with everything that belongs to it.</summary>
	public void PlayFlat( string name )
	{
		foreach ( var layer in Layers( name ) ) StartFlat( layer );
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

	static void Place( SoundHandle handle, ZoneSoundVariant variant, Vector3 position )
	{
		handle.Position = position;
		handle.DistanceAttenuation = true;
		handle.MinDistance = variant.MinDistance;
		handle.Distance = MathF.Max( variant.MaxDistance, variant.MinDistance + 1 );
	}

	SoundHandle Start( string name, out ZoneSoundVariant variant, out bool step )
	{
		(variant, step) = (default, false);
		if ( name is null || !_names.TryGetValue( name, out var sound ) ) return null;
		var playable = sound.Variants.Where( x => _paths.ContainsKey( x.Id ) ).ToArray();
		if ( playable.Length == 0 ) return null;

		variant = Game.Random.FromArray( playable );
		if ( SoundFile.Load( _paths[variant.Id] ) is not { } file ) return null;
		// Steps need the game's whole mix, or they drown out the voices
		step = IsFootstep( name );
		float volume = Game.Random.Float( variant.MinVolume, variant.MaxVolume ) * Gain * (step && variant.Group < _groups.Length ? _groups[variant.Group].Volume : 1);
		var handle = Sound.PlayFile( file, MathF.Min( 1, volume ), Game.Random.Float( variant.MinPitch, variant.MaxPitch ) );
		return handle.IsValid() ? handle : null;
	}

	sealed class Loader( SoundBank bank, uint id, bool looping ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var sound = bank.Read( id );
			return SoundFile.FromPcm( Path, sound.Data, new SoundFile.PcmOptions { Channels = sound.Channels, Rate = (uint)sound.Rate, Bits = 16, Loop = looping } );
		}
	}
}
