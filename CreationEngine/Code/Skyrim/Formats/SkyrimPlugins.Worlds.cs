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
		const int size = 228;
		var data = fields.FirstOrDefault( x => x.Type == "DNAM" );
		if ( data.Data.Length < size )
			return null;

		return new WaterForm( data.Color( 40 ), data.Color( 44 ), data.Single( 32 ), data.Single( 36 ) )
		{
			FogAmount = data.Single( 132 ),
			UnderwaterFog = new Vector3( data.Single( 144 ), data.Single( 148 ), data.Single( 140 ) ),
			Reflection = data.Color( 48 ),
			ReflectionMagnitude = data.Single( 196 ),
			Reflectivity = data.Single( 20 ),
			Fresnel = data.Single( 24 ),
			ReflectionDistance = data.Single( 96 ),
			RefractionMagnitude = data.Single( 152 ),
			SunPower = data.Single( 16 ),
			SunMagnitude = data.Single( 204 ),
			SparklePower = data.Single( 224 ),
			SparkleMagnitude = data.Single( 200 ),
			DepthControl = new Vector4( data.Single( 208 ), data.Single( 212 ), data.Single( 216 ), data.Single( 220 ) ),
			// Those of before the Special Edition have an older field. Layers always have the same one.
			Ripples = FieldString( fields, "NAM2" ) ?? FieldString( fields, "NNAM" ),
			RippleSizes = new Vector3( data.Single( 172 ), data.Single( 176 ), data.Single( 180 ) ),
			RippleStrengths = new Vector3( data.Single( 184 ), data.Single( 188 ), data.Single( 192 ) ),
			RippleSpeeds = [ReadRippleSpeed( 100 ), ReadRippleSpeed( 104 ), ReadRippleSpeed( 108 )],
		};

		// The direction is that which the water comes from, as rivers show, whose forms also say which way they flow.
		Vector2 ReadRippleSpeed( int direction )
		{
			const int speed = 12;
			float angle = data.Single( direction ) * MathF.PI / 180;
			return new Vector2( MathF.Sin( angle ), MathF.Cos( angle ) ) * -data.Single( direction + speed );
		}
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
