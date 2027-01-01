using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>Reads the pictures and models that effects are made of.</summary>
sealed class PictureReader( GameMount host ) : EffectPictures( host )
{
	static string[] HazeNames => ["smk", "smoke", "fog", "mist", "whisp", "wind", "cotton", "dust", "steam", "cloud", "haze"];

	public override float LightPower => 4 * MapColors.LightShare;
	public override float HazeShare => Math.Clamp( HazeStrength, 0, 100 ) / 100f;

	/// <summary>
	/// The game mixes colors as they are stored and the engine by their light, which makes the same thin smoke
	/// look a lot thicker here. This is what's left of it.
	/// </summary>
	[ConVar( "mw2.my_smoke", ConVarFlags.Saved, Help = "How thick smoke, dust and fog in effects look, in percent." )]
	public static int HazeStrength { get; set; } = 50;

	protected override EffectPicture Make( string name )
	{
		if ( host.Resolve( host.FindMaterial( name ) ) is not { } source ) return null;
		// Low bits of the state word: source and destination blend. Those that bend the view aren't pictures.
		var picture = new EffectPicture { Glows = (source.StateBits >> 4 & 15) == 2, IsHaze = HazeNames.Any( x => source.Name.Contains( x, StringComparison.OrdinalIgnoreCase ) ) };
		if ( !source.TechniqueSet.TrimStart( ',' ).StartsWith( "distortion" ) ) _ = Load( source, picture );
		return picture;
	}

	async Task Load( ZoneMaterial source, EffectPicture picture )
	{
		var name = $"mw2_{source.Name}";
		picture.Fill( name, await host.Materials.LoadImageAsync( source, name ) );
	}

	/// <summary>The stain that hits leave on bodies, or null while it isn't there yet.</summary>
	public EffectPicture Blood => Get( "mc/mtl_fx_decal_character_blood" ) is { Texture: not null } blood ? blood : null;

	// Some are only a box to put a stain in, or a stand-in for something that's missing
	protected override string ModelOf( string name ) => name.StartsWith( "fx_decal" ) || name.StartsWith( "fx_axis" ) ? null : name;

	protected override (IEnumerable<string>, IEnumerable<string>, IEnumerable<string>) PartsOf( string effect )
	{
		var parts = host.FindEffect( effect )?.Elements ?? [];
		return (parts.SelectMany( x => x.Materials ).Select( x => x.Name ), parts.Where( x => x.Shape == EffectShape.Model ).SelectMany( x => x.Names ),
			parts.Where( x => x.Shape == EffectShape.Runner ).SelectMany( x => x.Names ).Concat( parts.SelectMany( x => new[] { x.OnImpact, x.OnDeath, x.Emitted } ) ));
	}
}
