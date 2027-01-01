using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>The installation's recordings, and the names the game plays them by.</summary>
sealed class SoundLibrary( GameMount host ) : SoundPlayer( host )
{
	readonly Dictionary<string, List<SoundVariant>> _names = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The map whose sounds are to be heard. Many are different for snow, sand and towns.</summary>
	internal string Map { get; set; } = "mp_carentan";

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

	protected override SoundTake? Pick( string name )
	{
		if ( !_names.TryGetValue( name, out var variants ) ) return null;
		var own = variants.Where( x => x.IsOn( Map ) ).ToList();
		var one = Game.Random.FromList( own.Count > 0 ? own : variants );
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
