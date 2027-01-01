namespace Unity;

internal sealed class MaterialLoader( ObjectRef asset ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var material = Host.CreateMaterial( Path, new( asset.Open() ) );
		// Lit draws take their light from a map's probe volume wherever it has one.
		material?.Attributes.Set( "NeedsLightProbe", 1 );
		return material;
	}
}

/// <summary>Materials that use the shaders that come with Unity, in the built-in, universal or high definition pipeline.</summary>
internal static class StandardMaterial
{
	static readonly string[] UnlitShaders = ["Unlit", "Particles", "GUI/", "UI/", "Sprites/", "TextMeshPro/", "LensFlare"];

	public static Material Create( GameMount mount, string path, MaterialData data )
	{
		var shader = mount.ShaderName( data.Shader );
		if ( shader == "Skybox/Cubemap" ) return CreateSky( mount, path, data );
		var material = Material.Create( path, mount.StandardShader );
		bool unlit = UnlitShaders.Any( s => shader.Contains( s, StringComparison.OrdinalIgnoreCase ) );
		bool additive = shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) || data.Float( "_DstBlend" ) == 1;
		// A decal drawn as a mesh lies on what it decorates, and shows only where its colour does.
		bool translucent = additive || data.IsDecal || data.RenderQueue >= 3000 || shader.StartsWith( "Legacy Shaders/Particles" ) || shader.StartsWith( "Mobile/Particles" )
			|| data.Keywords.Overlaps( ["_SURFACE_TYPE_TRANSPARENT", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON"] );
		material.Set( "g_bUnlit", unlit );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
		// Additive blending scales by alpha (SrcAlpha One), but not when the source is One, except in the high definition
		// pipeline, whose shaders multiply by their opacity themselves.
		material.Set( "g_bAdditiveIgnoresAlpha", additive && data.Floats.TryGetValue( "_SrcBlend", out var source ) && source == 1 && !data.Floats.ContainsKey( "_SurfaceType" ) );
		material.SetFeature( "F_ALPHA_TEST", !translucent && data.Keywords.Contains( "_ALPHATEST_ON" ) ? 1 : 0 );
		bool twoSided = data.Float( "_Cull", 2 ) == 0 || data.Keywords.Contains( "_DOUBLESIDED_ON" );
		material.SetFeature( "F_RENDER_BACKFACES", unlit || twoSided ? 1 : 0 );

		// High definition materials keep their colour in _BaseColorMap, or _UnlitColorMap, and still have an unused _MainTex.
		var slot = data.Slot( MaterialData.Role.Color ) ?? "_MainTex";
		material.SetTexture( mount, "g_tColor", data, slot );
		material.SetTransform( data, slot );
		var color = data.Color( slot == "_UnlitColorMap" ? "_UnlitColor" : "_BaseColor", data.Color( "_Color", Color.White ) );
		if ( data.Colors.TryGetValue( "_TintColor", out var tint ) ) color = (tint * 2).WithAlpha( tint.a * 2 );
		if ( data.IsDecal ) color = color.WithAlpha( color.a * data.Float( "_DecalBlend", 1 ) );
		material.Set( "g_vMainColor", color.ToLinear() );
		material.Set( "g_flAlphaTestReference", data.Float( "_AlphaCutoff", data.Float( "_Cutoff", data.Float( "_Alpha_Cutout", 0.5f ) ) ) );
		material.Set( "g_flMetalness", data.Float( "_Metallic" ) );
		material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness", data.Float( "_Glossiness", 0.5f ) ) );

		// Autodesk Interactive has a map for each, which a flag turns on, or a value instead of it; its "glossiness" is roughness.
		// Its colour tints nothing, it's only what's there without a map. Its own tiling and offset apply to every map.
		bool autodesk = shader.Contains( "Autodesk Interactive", StringComparison.Ordinal );
		if ( autodesk )
		{
			if ( data.Float( "_UseColorMap", 1 ) == 0 ) material.Set( "g_tColor", Texture.White );
			else material.Set( "g_vMainColor", Vector4.One );
			var tiling = data.Color( "_UvTiling", new Color( 1, 1, 0, 0 ) );
			var offset = data.Color( "_UvOffset", new Color( 0, 0, 0, 0 ) );
			material.Set( "g_vTexCoordTransform", new Vector4( tiling.r, tiling.g, offset.r, offset.g ) );
			material.Set( "g_flRoughness", data.Float( "_Glossiness", 0.5f ) );
			if ( data.Float( "_UseRoughnessMap" ) != 0 && material.SetTexture( mount, "g_tRoughnessMap", data, "_SpecGlossMap", null ) )
				material.Set( "g_bHasRoughnessMap", true );
			if ( data.Float( "_UseMetallicMap" ) != 0 && material.SetTexture( mount, "g_tMetalnessMap", data, "_MetallicGlossMap", null ) )
				material.Set( "g_bHasMetalnessMap", true );
			// The occlusion map is used whenever there is one, whatever its flag says.
			if ( material.SetTexture( mount, "g_tOcclusionMap", data, "_OcclusionMap", null ) )
				material.Set( "g_flOcclusionStrength", 1f );
			// Emission is high definition's, in nits.
			bool emissionMap = data.Float( "_UseEmissiveMap" ) != 0 && material.SetTexture( mount, "g_tEmission", data, "_EmissionMap", null );
			if ( !emissionMap ) material.Set( "g_tEmission", Texture.White );
			var emissive = emissionMap ? Vector3.One : data.Color( "_Emissive", Color.Black ).ToVector();
			material.Set( "g_vEmissionColor", emissive * (mount.EmissionScale ?? 1) );
		}
		// Hair's mask is only its occlusion, and its smoothness a range along the strands.
		else if ( shader.StartsWith( "HDRP/Hair", StringComparison.Ordinal ) )
		{
			material.Set( "g_flMetalness", 0f );
			material.Set( "g_flRoughness", 1 - (data.Float( "_SmoothnessMin", 0.3f ) + data.Float( "_SmoothnessMax", 0.7f )) / 2 );
			if ( material.SetTexture( mount, "g_tOcclusionMap", data, "_MaskMap", null ) ) material.Set( "g_flOcclusionStrength", 1f );
		}
		// Red is metalness, green occlusion and alpha smoothness, each spread over a range.
		else if ( data.Slot( MaterialData.Role.Mask ) is { } mask && material.SetTexture( mount, "g_tMask", data, mask, null ) )
		{
			material.Set( "g_bHasMask", true );
			material.Set( "g_vMaskRemap", new Vector4( data.Float( "_MetallicRemapMin" ), data.Float( "_MetallicRemapMax", 1 ),
				data.Float( "_SmoothnessRemapMin" ), data.Float( "_SmoothnessRemapMax", 1 ) ) );
			material.Set( "g_vOcclusionRemap", new Vector2( data.Float( "_AORemapMin" ), data.Float( "_AORemapMax", 1 ) ) );
		}

		if ( !(autodesk && data.Float( "_UseNormalMap", 1 ) == 0) && data.Slot( MaterialData.Role.Normal ) is { } normal && material.SetTexture( mount, "g_tNormal", data, normal, null ) )
		{
			// Shader Graphs name their own strength, if they have one.
			string[] strengths = normal == "_BumpMap" ? ["_BumpScale"] : ["_NormalScale", "_Normal_Strength", "_Normal_Intensity", "_Normal_intensity", "_NormalStrength", "_NormalIntensity"];
			material.Set( "g_flNormalStrength", strengths.Where( data.Floats.ContainsKey ).Select( k => data.Floats[k] ).DefaultIfEmpty( 1 ).First() );
		}
		else
			material.Set( "g_tNormal", Texture.White );

		if ( data.Keywords.Contains( "_EMISSION" ) )
		{
			material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			material.Set( "g_vEmissionColor", data.Color( "_EmissionColor", Color.Black ).ToVector() );
		}
		else if ( data.Color( "_EmissiveColor", Color.Black ) is var lit && lit.r + lit.g + lit.b > 0 )
		{
			// High definition emission is in physical units. Its colour as picked in the editor is the closest to how bright the rest of a scene is.
			// Shader Graph materials leave that black, and their own colour is no brighter than white at its brightest.
			material.SetTexture( mount, "g_tEmission", data, data.Texture( "_EmissiveColorMap" ).IsNull && !data.Texture( "_EmissionMap" ).IsNull ? "_EmissionMap" : "_EmissiveColorMap" );
			if ( mount.EmissionScale is { } scale )
			{
				// The colour is linear, in nits, and the camera's exposure scales it like everything else.
				material.Set( "g_vEmissionColor", new Vector3( lit.r, lit.g, lit.b ) * scale );
				return material;
			}
			var emissive = data.Color( "_EmissiveColorLDR", Color.Black );
			if ( emissive.r + emissive.g + emissive.b <= 0 ) emissive = lit * (1 / Math.Max( 1, Math.Max( lit.r, Math.Max( lit.g, lit.b ) ) ));
			var linear = emissive.ToLinear();
			material.Set( "g_vEmissionColor", new Vector3( linear.x, linear.y, linear.z ) );
		}
		return material;
	}

	static Material CreateSky( GameMount mount, string path, MaterialData data )
	{
		var material = Material.Create( path, "shaders/unity/sky.shader" );
		material.SetTexture( mount, "g_tSkyTexture", data, "_Tex" );
		// A tint of middle grey leaves the sky as it is.
		var tint = data.Color( "_Tint", new( 0.5f, 0.5f, 0.5f ) ).ToLinear();
		material.Set( "g_vExposure", new Vector3( tint.x, tint.y, tint.z ) * 4.59479f * data.Float( "_Exposure", 1 ) );
		return material;
	}

	/// <summary>Returns whether the slot has a texture. Without one it's white, like in the game, as it would be black otherwise.</summary>
	public static bool SetTexture( this Material material, GameMount mount, string name, MaterialData data, string slot ) =>
		material.SetTexture( mount, name, data, slot, Texture.White );

	/// <summary>Returns whether the slot has a texture, and sets <paramref name="fallback"/> if it doesn't and that isn't null.</summary>
	public static bool SetTexture( this Material material, GameMount mount, string name, MaterialData data, string slot, Texture fallback )
	{
		var asset = data.Texture( slot );
		var texture = mount.LoadTexture( asset );
		if ( (texture ?? fallback) is { } value ) material.Set( name, value );
		if ( texture is null ) return false;
		// Unity decodes a texture by its own colour space and s&box by the slot's, so the shader is told where they differ:
		// a mask saved as a colour (g_bMaskSrgb), or a colour saved as data (g_bColorLinear).
		if ( TextureData.IsGammaEncoded( asset ) is { } srgb && srgb != (GammaSlots.Contains( name ) || mount.IsColorSlot( name )) ) material.Set( $"g_b{name[3..]}{(srgb ? "Srgb" : "Linear")}", true );
		return true;
	}

	/// <summary>
	/// The texture parameters our shaders read as colours (<c>[Srgb]</c>). A game's own shaders add theirs by
	/// <see cref="GameMount.IsColorSlot"/>.
	/// </summary>
	static readonly HashSet<string> GammaSlots = ["g_tColor", "g_tEmission", "g_tOverlay"];

	public static void SetTransform( this Material material, MaterialData data, string slot )
	{
		if ( data.Textures.TryGetValue( slot, out var texture ) )
			material.Set( "g_vTexCoordTransform", new Vector4( texture.Scale.x, texture.Scale.y, texture.Offset.x, texture.Offset.y ) );
	}

	/// <summary>Colours are stored as they look in the editor. Only those that can be brighter than white are linear.</summary>
	public static Vector4 ToLinear( this Color color )
	{
		static float Linear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
		return new( Linear( color.r ), Linear( color.g ), Linear( color.b ), color.a );
	}

	public static Vector3 ToVector( this Color color ) => new( color.r, color.g, color.b );
}
