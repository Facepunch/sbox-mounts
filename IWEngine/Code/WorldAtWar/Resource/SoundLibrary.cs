using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed partial class SoundLibrary( GameMount host ) : SoundPlayer( host )
{
	/// <summary>Zombies drown out their own voices when their steps are as loud as the game's files say.</summary>
	const float StepShare = 0.4f;

	readonly Dictionary<string, ZoneSound> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Maps can have different recordings under the same name.</summary>
	readonly List<ZoneSound> _found = [];
	/// <summary>Which zone a recording is in.</summary>
	readonly Dictionary<string, string> _homes = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Recordings that are needed in the middle of a fight, as they were in their zone.</summary>
	readonly Dictionary<string, byte[]> _near = new( StringComparer.OrdinalIgnoreCase );

	static bool IsNear( string file ) => file.StartsWith( "sfx/levels/zombie/", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "sfx/character/", StringComparison.OrdinalIgnoreCase )
		|| file.StartsWith( "sfx/weapon/", StringComparison.OrdinalIgnoreCase ) || file.StartsWith( "sfx/projectile/", StringComparison.OrdinalIgnoreCase );
	static bool IsStep( string name ) => name.StartsWith( "step_", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "dogstep_", StringComparison.OrdinalIgnoreCase );
	static bool IsHound( ZoneSound sound ) => sound.Variants.Any( x => x.File.Contains( "hellhound", StringComparison.OrdinalIgnoreCase ) );
	/// <summary>How the names of the Marines' lines begin here. Verrückt has them under the names of those who came later.</summary>
	public const string Marine = "marine_";
	static bool IsLine( string name ) => name.StartsWith( "plr_", StringComparison.OrdinalIgnoreCase ) && name.Length > 5 && char.IsDigit( name[4] );
	static string Clean( string file ) => file.Replace( '\\', '/' );

	/// <summary>Whether a recording that begins like this can be read. The longer ones are WMA.</summary>
	public static bool CanRead( ReadOnlySpan<byte> head ) => WmaFile.CanRead( head ) || WaveFile.CanRead( head );
	static Wave Unpack( byte[] data ) => WmaFile.CanRead( data ) ? WmaFile.Read( data ) : WaveFile.Read( data );

	/// <summary>Take note of what a zone has. Its recordings that can't be read are left out.</summary>
	public void Add( string name, Zone zone )
	{
		foreach ( var (file, recording) in zone.Assets.Recordings )
		{
			if ( _homes.ContainsKey( file ) || recording.Size < WaveFile.HeadSize || !CanRead( zone.Bytes( recording.At, WaveFile.HeadSize ) ) ) continue;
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
			if ( readable.Contains( file ) ) List( context, file, (variant.Flags & 1) != 0 );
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

	protected override (byte[] Data, int Channels, int Rate)? FindPlain( string file )
	{
		if ( !_ready.TryGetValue( file, out var wave ) )
		{
			if ( Read( file ) is not { } data ) return null;
			wave = Unpack( data );
		}
		return (wave.Data, wave.Channels, wave.Rate);
	}

	protected override IEnumerable<string> Names => _names.Keys;
	public override bool Has( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Any( x => IsListed( Clean( x.File ) ) );

	/// <summary>From how far away it can be heard.</summary>
	public float ReachOf( string name ) => name is not null && _names.TryGetValue( name, out var sound ) ? sound.Variants.Max( x => MathF.Max( x.MaxDistance, x.MinDistance + 1 ) ) : 0;

	/// <summary>How long it is in seconds, or 0 before it has been unpacked.</summary>
	public float LengthOf( string name ) => Has( name ) ? _names[name].Variants.Max( x => LengthOfFile( Clean( x.File ) ) ) : 0;

	/// <summary>Play something bursting on a kind of ground, which most weapons have their own recordings for.</summary>
	public void PlayBurst( string sound, string ground, Vector3 position ) => PlayAt( FirstOf( $"{sound}_{ground}", sound, $"grenade_explode_{ground}", "grenade_explode" ), position );

	protected override string LayerOf( string name ) => _names.TryGetValue( name, out var sound ) ? sound.Variants.Select( x => x.Layer ).FirstOrDefault( x => x is { Length: > 0 } ) : null;
	protected override bool IsHeld( string name, Vector3 position ) => false;

	protected override SoundTake? Pick( string name )
	{
		if ( !_names.TryGetValue( name, out var sound ) || sound.Variants.Where( x => IsListed( Clean( x.File ) ) ).ToArray() is not { Length: > 0 } playable ) return null;
		var one = Game.Random.FromArray( playable );
		float share = IsStep( name ) ? StepShare : 1;
		return new( Clean( one.File ), one.MinVolume * share, one.MaxVolume * share, one.MinPitch, one.MaxPitch, one.MinDistance, one.MaxDistance, (one.Flags & 1) != 0 );
	}
}
