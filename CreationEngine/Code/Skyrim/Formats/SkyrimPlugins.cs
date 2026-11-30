namespace CreationEngine.Formats;

/// <summary>
/// What differs between a cell and the rest.
/// </summary>
/// <param name="Lighting">Its own lighting, or null if it doesn't have any.</param>
/// <param name="LightingTemplate">The form that some of its lighting may come from.</param>
/// <param name="ImageSpace">The image space form that it's seen with.</param>
public readonly record struct CellLook( CellLighting Lighting, uint LightingTemplate, uint ImageSpace );

/// <summary>
/// Plugins as written for Skyrim Special Edition.
/// </summary>
public sealed partial class SkyrimPlugins : LoadOrder
{
	readonly Lazy<Dictionary<uint, LightForm>> lights;
	readonly Lazy<Dictionary<uint, CellLighting>> lightingTemplates;
	readonly Lazy<Dictionary<uint, ImageSpace>> imageSpaces;

	/// <summary>Light forms by form ID.</summary>
	public IReadOnlyDictionary<uint, LightForm> Lights => lights.Value;

	/// <summary>Image space forms by form ID.</summary>
	public IReadOnlyDictionary<uint, ImageSpace> ImageSpaces => imageSpaces.Value;

	/// <param name="files">Plugins in load order.</param>
	public SkyrimPlugins( IEnumerable<(string Name, Stream Stream)> files ) : base( files, new FormIdScheme() )
	{
		lights = new( () => ReadForms( "LIGH", ( _, fields ) => LightForm.Read( fields ) ) );
		lightingTemplates = new( () => ReadForms( "LGTM", ( _, fields ) => ReadLightingTemplate( fields ) ) );
		imageSpaces = new( () => ReadForms( "IMGS", ( _, fields ) => ImageSpace.Read( fields ) ) );
		landTextures = new( ReadLandTextures );
		grasses = new( () => ReadForms( "GRAS", ( _, fields ) => ReadGrass( fields ) ) );
		waters = new( () => ReadForms( "WATR", ( _, fields ) => ReadWater( fields ) ) );
		placedWaters = new( ReadPlacedWaters );
		climates = new( () => ReadPluginForms( "CLMT", SkyrimClimate.Read ) );
		weathers = new( () => ReadPluginForms( "WTHR", SkyrimWeather.Read ) );
	}

	static CellLighting ReadLightingTemplate( List<PluginField> fields )
	{
		var data = fields.FirstOrDefault( x => x.Type == "DATA" );
		var ambient = fields.FirstOrDefault( x => x.Type == "DALC" );
		return data.Type is not null && ambient.Type is not null ? CellLighting.Read( data, ambient ) : null;
	}

	public static CellLook ReadLook( InteriorCell cell )
	{
		CellLook look = default;
		foreach ( var field in cell.Plugin.ReadFields( cell.Record ) )
		{
			if ( field.Type == "XCLL" ) look = look with { Lighting = CellLighting.Read( field, null ) };
			if ( field.Type == "LTMP" ) look = look with { LightingTemplate = cell.Plugin.FormId( field ) };
			if ( field.Type == "XCIM" ) look = look with { ImageSpace = cell.Plugin.FormId( field ) };
		}
		return look;
	}

	/// <summary>
	/// A cell's lighting, along with what it inherits, or null if it doesn't have any.
	/// </summary>
	public CellLighting ResolveLighting( CellLook look ) =>
		lightingTemplates.Value.TryGetValue( look.LightingTemplate, out var template )
			? look.Lighting?.InheritFrom( template ) ?? template
			: look.Lighting;

	/// <summary>
	/// What's really placed by a reference. Some items stand in for a leveled list, of which the first is taken.
	/// </summary>
	public uint ResolveItem( Reference reference )
	{
		if ( !Models.TryGetValue( reference.Base, out var form ) || form.Kind != FormKind.Item )
			return reference.Base;
		return reference.Plugin.ReadFields( reference.Record ).FirstOrDefault( x => x.Type == "XLIB" ) is { Type: not null } field
			? FirstOf( reference.Plugin.FormId( field ), 0 )
			: reference.Base;

		uint FirstOf( uint item, int depth )
		{
			if ( depth > MaxTemplateDepth || !leveledLists.TryGetValue( item, out var list ) )
				return Models.ContainsKey( item ) ? item : 0;
			return list.Select( x => FirstOf( x, depth + 1 ) ).FirstOrDefault( x => x != 0 );
		}
	}

	public static LightAdjustment ReadLightAdjustment( Reference reference )
	{
		LightAdjustment light = default;
		foreach ( var field in reference.Plugin.ReadFields( reference.Record ) )
		{
			if ( field.Type == "XRDS" ) light = light with { Radius = field.Single() };
			if ( field.Type == "XLIG" ) light = light with { FieldOfView = field.Single(), Fade = field.Single( 4 ) };
		}
		return light;
	}
}
