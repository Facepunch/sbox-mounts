using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>Reads the pictures and models that effects are made of.</summary>
sealed class PictureReader( GameMount host ) : EffectPictures( host )
{
	public override float LightPower => 4 * MapColors.LightShare;

	protected override EffectPicture Make( string name )
	{
		if ( host.Resolve( host.FindMaterial( name ) ) is not { } source ) return null;
		// Low bits of the state word: source and destination blend. Those that bend the view aren't pictures.
		var picture = new EffectPicture { Glows = (source.StateBits >> 4 & 15) == 2 };
		if ( !source.TechniqueSet.TrimStart( ',' ).StartsWith( "distortion" ) ) _ = Load( source, picture );
		return picture;
	}

	async Task Load( ZoneMaterial source, EffectPicture picture )
	{
		var name = $"waw_{source.Name}";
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
