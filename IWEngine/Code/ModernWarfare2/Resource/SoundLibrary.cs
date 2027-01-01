using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host ) : SoundPlayer( host )
{
	readonly Dictionary<string, ZoneSound> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Maps can have different recordings under the same name.</summary>
	readonly List<ZoneSound> _found = [];
	/// <summary>Which zone a recording is in.</summary>
	readonly Dictionary<string, string> _homes = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Recordings that can be needed at any time, such as those of guns. Those of a map are read with it.</summary>
	readonly Dictionary<string, ZoneRecording> _near = new( StringComparer.OrdinalIgnoreCase );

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
			if ( isThere( variant ) ) List( context, file, (variant.Flags & 1) != 0 );
		}
	}

	ZoneRecording Find( string file )
	{
		if ( _near.TryGetValue( file, out var recording ) ) return recording;
		if ( !_homes.TryGetValue( file, out var home ) ) return null;
		var all = host.GetZone( home ).Assets.Recordings;
		return all.GetValueOrDefault( file ) ?? all.GetValueOrDefault( file.Replace( '/', '\\' ) );
	}

	protected override (byte[] Data, int Channels, int Rate)? FindPlain( string file ) => Find( file ) is { } own ? (own.Data, own.Channels, own.Rate) : null;

	protected override IEnumerable<string> Names => _names.Keys;
	public override bool Has( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Any( x => IsListed( Clean( x.File ) ) );

	/// <summary>What a soldier says in the voice of his country, or null.</summary>
	/// <param name="what">Such as "pain" or "enemysighted".</param>
	public string LineOf( string what, string nation )
	{
		var line = what switch { "enemysighted" => "threat_infantry_generic", "grenadeattack" => "inform_attack_grenade", "flashattack" => "inform_attack_flashbang", "smokeattack" => "inform_attack_smoke", "stunattack" => "inform_attack_stun", "enemykilled" => "inform_killfirm_infantry", "friendlost" => "reaction_casualty_generic", "reloading" => "inform_reloading_generic", "suppressed" => "inform_suppressed_generic", _ => null };
		return line is null ? AnyOf( $"generic_{what}_{nation}_" ) : FirstOf( $"{SoldierKind.VoiceOf( nation )}_1_{line}" );
	}

	/// <summary>From how far away it can be heard.</summary>
	public float ReachOf( string name ) => name is not null && _names.TryGetValue( name, out var sound ) && sound.Variants.Length > 0 ? sound.Variants.Max( x => MathF.Max( x.MaxDistance, x.MinDistance + 1 ) ) : 0;

	protected override string LayerOf( string name ) => _names.TryGetValue( name, out var sound ) ? sound.Variants.Select( x => x.Layer ).FirstOrDefault( x => x is { Length: > 0 } ) : null;
	protected override bool IsHeld( string name, Vector3 position ) => Replay.Hears( host, name, position );

	protected override SoundTake? Pick( string name )
	{
		if ( !_names.TryGetValue( name, out var sound ) || sound.Variants.Where( x => IsListed( Clean( x.File ) ) ).ToArray() is not { Length: > 0 } playable ) return null;
		var one = Game.Random.FromArray( playable );
		return new( Clean( one.File ), one.MinVolume, one.MaxVolume, one.MinPitch, one.MaxPitch, one.MinDistance, one.MaxDistance, (one.Flags & 1) != 0 );
	}
}
