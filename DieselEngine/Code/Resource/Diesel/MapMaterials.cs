namespace Diesel;

/// <summary>Scene-owned material cache for generated meshes. Textures come from the mount-wide <see cref="TextureCache"/>.</summary>
sealed class MapMaterials( BundleDatabase database, TextureCache textureCache, string scenePath, string mountIdent,
	Func<string, string> mapSurface, Func<MaterialDefinition, float, float> adjustEmission )
{
	readonly Dictionary<string, Dictionary<ulong, MaterialDefinition>> configs = new( StringComparer.Ordinal );
	readonly Dictionary<(string Config, ulong Name, string Fallback), Material> materials = [];
	readonly Dictionary<string, Texture> textures = new( StringComparer.Ordinal );
	readonly Dictionary<string, float> intensities = LightIntensities.Load( database );
	public int TextureCount => textures.Values.Count( t => t is not null );
	public string GlobalReflection { get; init; }
	Dictionary<string, float> physicsDensities;
	public IReadOnlyDictionary<string, float> PhysicsDensities
	{
		get
		{
			if ( physicsDensities is not null ) return physicsDensities;
			try { physicsDensities = PhysicsMaterials.Read( database.Find( "physics_settings", "settings/physics_settings" ) ); }
			catch ( Exception e )
			{
				Log.Warning( $"{mountIdent} physics materials: {e.Message}" );
				physicsDensities = [];
			}
			return physicsDensities;
		}
	}

	public string SelectConfig( string original, string variation )
	{
		if ( string.IsNullOrEmpty( variation ) || variation == "default" ) return original;
		return ReadConfig( variation ).Count > 0 ? variation : original;
	}

	Dictionary<ulong, MaterialDefinition> ReadConfig( string config )
	{
		if ( configs.TryGetValue( config, out var definitions ) ) return definitions;
		definitions = [];
		try
		{
			if ( database.Find( "material_config", config ) is { } bytes ) definitions = MaterialConfig.Read( bytes );
			else Log.Warning( $"{mountIdent}: missing material config {config}" );
		}
		catch ( Exception e ) { Log.Warning( $"{mountIdent} material config {config}: {e.Message}" ); }
		configs[config] = definitions;
		return definitions;
	}

	const string SurfaceShader = "shaders/diesel/surface.shader";

	public Material Resolve( string config, ulong name ) => ResolveVariant( config, name, null );

	public string SurfaceName( string config, ulong name, string fallbackConfig = null ) =>
		mapSurface( AuthoredSurface( config, name, fallbackConfig ) );

	public string AuthoredSurface( string config, ulong name, string fallbackConfig = null )
	{
		ReadConfig( config ?? "" ).TryGetValue( name, out var definition );
		if ( definition is null && !string.IsNullOrEmpty( fallbackConfig ) )
			ReadConfig( fallbackConfig ).TryGetValue( name, out definition );
		return definition?.DecalMaterial;
	}


	public Material ResolveVariant( string config, ulong name, string fallbackConfig )
	{
		config ??= "";
		var key = (config, name, fallbackConfig);
		if ( materials.TryGetValue( key, out var cached ) ) return cached;
		var definitions = ReadConfig( config );
		definitions.TryGetValue( name, out var definition );
		if ( definition is null && !string.IsNullOrEmpty( fallbackConfig ) && fallbackConfig != config )
			ReadConfig( fallbackConfig ).TryGetValue( name, out definition );
		if ( definition?.Hidden == true ) { materials[key] = null; return null; }

		string fallbackSuffix = string.IsNullOrEmpty( fallbackConfig ) || fallbackConfig == config ? "" : $"_{IdString.Hash( fallbackConfig ):x16}";
		string materialPath = $"mount://{mountIdent}/{scenePath}/materials/{IdString.Hash( config ):x16}_{name:x16}{fallbackSuffix}.vmat";
		// Let the renderer resolve native shader paths unavailable through FileSystem.Mounted.
		var material = Material.Create( materialPath, SurfaceShader );
		material.Attributes.Set( "PhysicsSurfaceProperties", DieselSurfaces.Get( mapSurface( definition?.DecalMaterial ) ).ResourceName );
		var diffuse = LoadTexture( definition?.Diffuse );
		var opacity = LoadTexture( definition?.Opacity );
		var normal = LoadTexture( definition?.Normal );
		Texture reflection = null;
		if ( definition?.CubeReflection == true )
		{
			string reflectionPath = !string.IsNullOrEmpty( definition.Reflection ) ? definition.Reflection
				: definition.GlobalReflection ? GlobalReflection : null;
			reflection = LoadTexture( reflectionPath );
			if ( reflection is not null && reflection.Depth != 6 )
			{
				Log.Warning( $"{mountIdent}: reflection texture is not a cubemap: {reflectionPath}" );
				reflection = null;
			}
		}
		if ( reflection is not null ) material.Set( "g_tReflection", reflection );
		material.Set( "g_flHasReflection", reflection is null ? 0f : 1f );
		material.Set( "g_flReflectionMaxMip", reflection is null ? 0f : reflection.Mips - 1f );
		material.Set( "g_flCubeFresnel", definition?.CubeFresnel == true ? 1f : 0f );
		material.Set( "g_vReflectionFresnel", definition?.Fresnel ?? new Vector3( 0, 1, 1 ) );
		var blendDiffuse = definition?.GroundBlend == true ? LoadTexture( definition.BlendDiffuse ) : null;
		var blendMask = definition?.GroundBlend == true && !definition.BlendMaskInAlpha ? LoadTexture( definition.BlendMask ) : null;
		material.Set( "g_tBlendDiffuse", blendDiffuse ?? Texture.White );
		material.Set( "g_tBlendMask", blendMask ?? Texture.White );
		bool canBlend = diffuse is not null && blendDiffuse is not null && (definition.BlendMaskInAlpha || blendMask is not null);
		material.Set( "g_flGroundBlend", canBlend ? 1f : 0f );
		material.Set( "g_flBlendMaskInAlpha", definition?.BlendMaskInAlpha == true ? 1f : 0f );
		material.Set( "g_flBlendTintSecond", definition?.BlendTintSecond == true ? 1f : 0f );
		material.Set( "g_flPixelTile", diffuse is not null && definition?.PixelTile == true ? 1f : 0f );
		material.Set( "g_vPixelTileCells", definition?.PixelTileCells ?? new Vector2( 4, 4 ) );
		var detail = definition?.DetailBlend > 0 ? LoadTexture( definition.Detail ) : null;
		material.Set( "g_tDetail", detail ?? Texture.White );
		material.Set( "g_flDetailBlend", detail is null ? 0f : definition.DetailBlend );
		material.Set( "g_vDetailScroll", definition?.DetailScroll ?? Vector2.Zero );
		material.Set( "g_flEffect", definition?.Effect == true ? 1f : 0f );
		material.Set( "g_flViewAngleFalloff", definition?.ViewAngleFalloff == true ? 1f : 0f );
		material.Set( "g_flFalloffExponent", definition?.FalloffExponent ?? 1f );
		material.Set( "g_flEffectIntensity", definition?.Effect == true ? LightIntensities.Resolve( intensities, definition.EffectIntensity ) : 1f );
		material.SetFeature( "F_EFFECT_BLEND", definition?.EffectBlend ?? 0 );
		float emissionStrength = definition?.SelfIlluminated == true
			? LightIntensities.Resolve( intensities, definition.EmissionMultiplier ) : 0;
		if ( adjustEmission is not null ) emissionStrength = adjustEmission( definition, emissionStrength );
		var emission = emissionStrength > 0 ? LoadTexture( definition.Emission ) : null;
		material.Set( "g_tDiffuse", diffuse ?? Texture.White );
		material.Set( "g_tOpacity", opacity ?? Texture.White );
		material.Set( "g_tNormalMap", normal ?? Texture.White );
		material.Set( "g_tEmission", emission ?? Texture.White );
		material.Set( "g_flEmissionStrength", emission is null ? 0f : emissionStrength );
		material.Set( "g_flNormalRA", normal is not null && textureCache.IsNormalRA( definition.Normal ) ? 1f : 0f );
		material.Set( "g_flHasNormal", normal is null ? 0f : 1f );
		material.Set( "g_flHasOpacity", opacity is null ? 0f : 1f );
		material.Set( "g_flVertexColor", definition?.VertexColor == true ? 1f : 0f );
		material.Set( "g_flBackdrop", definition?.Backdrop == true ? 1f : 0f );
		material.Set( "g_flRoughness", definition?.Roughness ?? 0.8f );
		material.Set( "g_flBlueMaskTint", definition?.BlueMaskTint == true ? 1f : 0f );
		material.Set( "g_vMaskTint", definition?.TintColor ?? Vector3.One );
		material.Set( "g_vDiffuseScroll", definition?.DiffuseScroll ?? Vector2.Zero );
		material.Set( "g_vNormalScroll", definition?.NormalScroll ?? Vector2.Zero );
		material.Set( "g_vEmissionScroll", definition?.EmissionScroll ?? Vector2.Zero );
		material.Set( "g_flAlphaReference", definition?.AlphaReference ?? 0.5f );
		// Textureless vertex-colour materials are valid; only missing assets get the grey fallback.
		var tint = definition?.SimpleTint == true ? definition.TintColor : Vector3.One;
		if ( definition is null || (definition.Diffuse is not null && diffuse is null && emission is null) )
			tint *= new Vector3( 0.55f, 0.58f, 0.62f );
		material.Set( "g_vTint", tint );
		material.SetFeature( "F_ALPHA_TEST", definition?.AlphaTest == true ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", definition?.Translucent == true ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", definition?.DoubleSided == true ? 1 : 0 );
		materials[key] = material;
		return material;
	}

	Texture LoadTexture( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		// Track what this scene uses (for TextureCount); decoding is shared mount-wide.
		if ( textures.TryGetValue( path, out var cached ) ) return cached;
		return textures[path] = textureCache.Get( path );
	}
}
