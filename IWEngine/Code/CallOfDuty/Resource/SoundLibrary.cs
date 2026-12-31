using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host ) : SoundPlayer( host )
{
	readonly Dictionary<string, List<SoundVariant>> _names = new( StringComparer.OrdinalIgnoreCase );

	public void Add( string name, SoundVariant variant )
	{
		if ( !host.HasFile( Folder + variant.File ) ) return;
		if ( !_names.TryGetValue( name, out var own ) ) _names[name] = own = [];
		own.Add( variant );
	}

	/// <summary>Mount every recording that has a name.</summary>
	public void Register( MountContext context )
	{
		foreach ( var variant in _names.Values.SelectMany( x => x ) ) List( context, variant.File, variant.Looping );
	}

	protected override IEnumerable<string> Names => _names.Keys;
	public override bool Has( string name ) => name is not null && _names.ContainsKey( name );
	public float LengthOf( string name ) => Has( name ) ? _names[name].Max( x => LengthOfFile( x.File ) ) : 0;

	protected override SoundTake? Pick( string name ) => Pick( name, 0 );

	/// <summary>Some sound different from afar.</summary>
	protected override SoundTake? Pick( string name, float distance )
	{
		if ( !_names.TryGetValue( name, out var variants ) ) return null;
		var one = Game.Random.FromArray( variants.Where( x => distance >= x.From && distance <= x.To ).ToArray() ) ?? variants.MaxBy( x => x.To );
		return new( one.File, one.MinVolume, one.MaxVolume, one.MinPitch, one.MaxPitch, one.MinDistance, one.MaxDistance, one.Looping );
	}

	protected override bool IsHeld( string name, Vector3 position ) => _names.TryGetValue( name, out var variants ) && !variants.Any( x => x.Looping ) && Replay.Hears( host, name, position );

	/// <summary>Everything gets quieter evenly up to where it can't be heard, so that shots carry over a whole map. The engine's own way leaves next to nothing of them after a few steps.</summary>
	static Curve Fade => new( new Curve.Frame( 0, 1, 1, -1 ), new Curve.Frame( 1, 0, 1, -1 ) );

	protected override void Tune( SoundHandle handle )
	{
		// Walls don't stop sounds in this game
		handle.OcclusionEnabled = false;
		handle.FalloffMode = SoundFalloffMode.Curve;
		handle.Falloff = Fade;
	}
}
