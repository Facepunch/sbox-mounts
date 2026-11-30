namespace CreationEngine.Formats;

public sealed partial class SkyrimPlugins
{
	/// <summary>What land is covered by where it doesn't say.</summary>
	const string DefaultLandColor = "landscape/dirt02.dds", DefaultLandNormal = "landscape/dirt02_n.dds";

	const float DefaultGlossiness = 30;

	readonly Lazy<Dictionary<uint, LandTexture>> landTextures;
	readonly Lazy<Dictionary<uint, GrassForm>> grasses;
	readonly Lazy<Dictionary<uint, WaterForm>> waters;
	readonly Lazy<Dictionary<uint, uint>> placedWaters;
	readonly Lazy<Dictionary<uint, SkyrimClimate>> climates;
	readonly Lazy<Dictionary<uint, SkyrimWeather>> weathers;

	public override IReadOnlyDictionary<uint, LandTexture> LandTextures => landTextures.Value;
	public override IReadOnlyDictionary<uint, GrassForm> Grasses => grasses.Value;
	public override IReadOnlyDictionary<uint, WaterForm> Waters => waters.Value;

	/// <summary>The water form of each form that's placed as water.</summary>
	public IReadOnlyDictionary<uint, uint> PlacedWaters => placedWaters.Value;

	public IReadOnlyDictionary<uint, SkyrimClimate> Climates => climates.Value;
	public IReadOnlyDictionary<uint, SkyrimWeather> Weathers => weathers.Value;

	/// <summary>The forms of a type, along with the plugin that has each.</summary>
	Dictionary<uint, T> ReadPluginForms<T>( string type, Func<Plugin, List<PluginField>, T> read ) where T : class
	{
		var forms = new Dictionary<uint, T>();
		foreach ( var plugin in Plugins )
		{
			foreach ( var record in TopGroup( plugin, type ) )
			{
				if ( read( plugin, plugin.ReadFields( record ) ) is { } form )
					forms[record.FormId] = form;
			}
		}
		return forms;
	}

	static uint FieldForm( Plugin plugin, List<PluginField> fields, string type ) => fields.FirstOrDefault( x => x.Type == type ) is { Type: not null } field ? plugin.FormId( field ) : 0;

	Dictionary<uint, LandTexture> ReadLandTextures()
	{
		var materials = ReadForms( "MATT", ( _, fields ) => FieldString( fields, "EDID" ) );
		var textures = ReadForms( "TXST", ( _, fields ) => new TextureSet( FieldString( fields, "TX00" ), FieldString( fields, "TX01" ) ) );
		var land = ReadPluginForms( "LTEX", ( plugin, fields ) =>
		{
			var set = textures.GetValueOrDefault( FieldForm( plugin, fields, "TNAM" ) );
			float glossiness = fields.FirstOrDefault( x => x.Type == "SNAM" ) is { Type: not null } field ? field.Byte() : DefaultGlossiness;
			return new LandTexture( set?.Color ?? DefaultLandColor, set?.Color is null ? DefaultLandNormal : set.Normal, glossiness,
				materials.GetValueOrDefault( FieldForm( plugin, fields, "MNAM" ) ), fields.Where( x => x.Type == "GNAM" ).Select( plugin.FormId ).ToArray() );
		} );
		land[0] = new LandTexture( DefaultLandColor, DefaultLandNormal, DefaultGlossiness, "MaterialDirt", [] );
		return land;
	}

	sealed record TextureSet( string Color, string Normal );

	static GrassForm ReadGrass( List<PluginField> fields )
	{
		var model = fields.FirstOrDefault( x => x.Type == "MODL" );
		var data = fields.FirstOrDefault( x => x.Type == "DATA" );
		if ( model.Type is null || data.Data.Length < 29 )
			return null;
		return new GrassForm( model.MeshPath(), data.Byte(), data.Byte( 1 ), data.Byte( 2 ), data.UInt16( 4 ), (GrassForm.Water)data.UInt32( 8 ),
			data.Single( 16 ), data.Single( 20 ), data.Single( 24 ), (GrassForm.GrassFlags)data.Byte( 28 ) );
	}

	static WaterForm ReadWater( List<PluginField> fields )
	{
		var data = fields.FirstOrDefault( x => x.Type == "DNAM" );
		return data.Data.Length < 52 ? null : new WaterForm( data.Color( 40 ), data.Color( 44 ), data.Single( 32 ), data.Single( 36 ) );
	}

	Dictionary<uint, uint> ReadPlacedWaters()
	{
		var forms = new Dictionary<uint, uint>();
		foreach ( var plugin in Plugins )
		{
			foreach ( var record in TopGroup( plugin, "ACTI" ) )
			{
				forms.Remove( record.FormId );
				if ( FieldForm( plugin, plugin.ReadFields( record ), "WNAM" ) is not 0 and var water )
					forms[record.FormId] = water;
			}
		}
		return forms;
	}

	/// <summary>The climate of a worldspace, or null if it has none.</summary>
	public SkyrimClimate FindClimate( Worldspace world ) => Climates.GetValueOrDefault( ResolveParent( world, Worldspace.ParentUse.Climate ).Climate );
}
