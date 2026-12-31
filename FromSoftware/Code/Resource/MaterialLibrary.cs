using System;

namespace FromSoftware;

/// <summary>
/// Builds s&amp;box materials from a model's material slots.
/// </summary>
sealed class MaterialLibrary( GameMount host, string modelPath, string[] textureFolders )
{
	internal const string Shader = "shaders/dsr/lit.shader";

	readonly Dictionary<int, Material> _materials = [];

	// Stand-ins for textures a material lacks. Material maps hold roughness, metalness and reflectance.
	internal static readonly Texture FlatNormal = Solid( 128, 128, 255, 255 );
	internal static readonly Texture Rough = Solid( 215, 0, 8, 255 );
	static readonly Texture UsualSkin = Solid( 128, 128, 128, 255 );
	static readonly Texture Smooth = Solid( 25, 0, 8, 255 );
	static readonly Texture Water = Solid( 38, 52, 50, 170 );

	static Texture Solid( byte r, byte g, byte b, byte a ) => Texture.Create( 1, 1 ).WithData( [r, g, b, a] ).Finish();

	public Material Get( Flver model, int index, bool twoSided )
	{
		var key = index * 2 + (twoSided ? 1 : 0);
		if ( !_materials.TryGetValue( key, out var material ) )
			_materials[key] = material = Create( model.Materials[index], $"{modelPath}/{index}{(twoSided ? "_twosided" : "")}.vmat", twoSided );
		return material;
	}

	/// <summary>Water only has ripples, no color of its own.</summary>
	Mtd.WaterLook? FindWater( Flver.Material source ) => Find( source, "g_Diffuse" ) is null ? host.FindMaterial( source.Shader )?.Water : null;

	static bool Is( Flver.Material source, string part ) => source.Shader.Contains( part, StringComparison.OrdinalIgnoreCase );

	public bool IsWater( Flver.Material source ) => FindWater( source ) is not null || Is( source, WaterMark );

	/// <summary>What the names of the definitions of simple water have.</summary>
	const string WaterMark = "[We]";

	Material Create( Flver.Material source, string path, bool twoSided )
	{
		var material = Material.Create( path, Shader );

		// Whoever shows the model can hide optional parts by their numbers, with the attribute DsrHiddenParts: a bit for each, 16 in
		// every number of it. The engine has body groups for this, but they do nothing in models made while the game runs
		material.Set( "g_flPart", (float)ModelMeshes.PartOf( source.Name ) );
		bool Is( string part ) => MaterialLibrary.Is( source, part );

		var settings = host.FindMaterial( source.Shader );
		var look = FindWater( source );
		var water = look is not null || Is( WaterMark );
		var blend = settings?.Blend ?? (Is( "_Edge" ) ? Mtd.Cut : Is( "_Add" ) ? Mtd.Add : Is( "_Alp" ) ? Mtd.Mix : 0);
		if ( blend == Mtd.Cut ) material.SetFeature( "F_ALPHA_TEST", 1 );
		else if ( blend == Mtd.Add ) material.SetFeature( "F_ADDITIVE_BLEND", 1 );
		else if ( blend == Mtd.Subtract ) material.SetFeature( "F_SUBTRACT", 1 );
		else if ( blend == Mtd.Mix || water ) material.SetFeature( "F_TRANSLUCENT", 1 );

		if ( twoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );

		// The game mixes the first layer of a face from its settings, and the second one is an ordinary face
		var face = Is( "FaceGen" );
		var color = water ? Water : Find( source, face ? "g_Diffuse_2" : "g_Diffuse" ) ?? Texture.White;
		material.Set( "g_tColor", color );
		material.Set( "g_tNormal", Find( source, "g_Bumpmap" ) ?? FlatNormal );
		material.Set( "g_tMaterial", water ? Smooth : Find( source, face ? "g_Specular_2" : "g_Specular" ) ?? Rough );

		var second = face ? null : Find( source, "g_Diffuse_2" );
		material.Set( "g_tColor2", second ?? color );
		material.Set( "g_tNormal2", Find( source, "g_Bumpmap_2" ) ?? FlatNormal );
		material.Set( "g_tMaterial2", Find( source, "g_Specular_2" ) ?? Rough );
		material.Set( "g_flLayers", second is not null ? 2f : 1f );
		if ( face )
		{
			material.Set( "g_flFace", 1f );
			material.Set( "g_tColor2", UsualSkin );
		}

		if ( Find( source, "g_Lightmap" ) is { } baked )
		{
			material.Set( "g_tBaked", baked );
			material.Set( "g_flHasBaked", 1f );
		}

		// Skies, mist and light shafts are drawn as they are
		var unlit = Is( "[Dn]" );
		material.Set( "g_flFullBright", unlit ? 1f : 0f );
		if ( look is { } surface ) SetWater( material, surface );
		// What looks like a normal map is the height of the snow, and the normals of the ground come last
		var snow = Find( source, "g_Bumpmap_3" ) is null ? null : settings?.Snow;
		if ( snow is { } cover )
		{
			SetSnow( material, cover );
			material.Set( "g_tNormal", Find( source, "g_Bumpmap_3" ) );
			material.Set( "g_tMaterial2", Find( source, "g_Bumpmap" ) ?? Texture.Black );
		}

		if ( settings is { } colors )
		{
			if ( look is null && snow is null ) material.Set( "g_vDrift", colors.Drift );
			material.Set( "g_vDiffuseTint", colors.Diffuse );
			material.Set( "g_vMetalTint", colors.Metal );
			material.Set( "g_flSpecularColors", colors.HasSpecularColors && !face && !water ? 1f : 0f );
			material.Set( "g_vEdge", colors.Edge );
		}

		return material;
	}

	static void SetWater( Material material, Mtd.WaterLook look )
	{
		material.SetFeature( "F_WATER", 1 );
		material.Set( "g_vWaterColor", look.Color );
		material.Set( "g_vFresnel", look.Fresnel );
		material.Set( "g_vReflectionTint", look.Tint );
		material.Set( "g_flMirrors", look.Mirrors ? 1f : 0f );
		material.Set( "g_flWaterDepth", MathF.Max( look.Depth, 0.05f ) * Space.Scale );
		material.Set( "g_vRippleScales", look.Scales );
		material.Set( "g_vRippleStrengths", look.Strengths * look.Height );
		material.Set( "g_vRippleDrift", new Vector4( look.Drift0.x, look.Drift0.y, look.Drift1.x, look.Drift1.y ) );
		material.Set( "g_vRippleDrift2", look.Drift2 );
	}

	static void SetSnow( Material material, Mtd.SnowLook look )
	{
		material.SetFeature( "F_SNOW", 1 );
		material.Set( "g_vSnowColor", look.Color );
		material.Set( "g_vSnowSurface", look.Surface );
		material.Set( "g_vSnowCover", new Vector2( look.Cover.x, 1 / MathF.Max( look.Cover.y - look.Cover.x, 0.001f ) ) );
		material.Set( "g_vSnowHeight", look.Height * Space.Scale );
		material.Set( "g_vSnowBumps", new Vector3( look.Bumps.x, look.Bumps.y, look.GroundScale ) );
		material.Set( "g_vRippleScales", look.Scales );
		material.Set( "g_vRippleStrengths", look.Strengths );
		material.Set( "g_vRippleDrift", new Vector4( look.Drift0.x, look.Drift0.y, look.Drift1.x, look.Drift1.y ) );
		material.Set( "g_vRippleDrift2", look.Drift2 );
	}

	Texture Find( Flver.Material source, string type )
	{
		var slot = source.Textures.FirstOrDefault( x => x.Type == type );
		return string.IsNullOrEmpty( slot.Name ) ? null : host.LoadTexture( textureFolders, slot.Name, slot.Area );
	}
}
