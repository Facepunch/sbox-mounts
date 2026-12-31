using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal static class TowerUniteMaterialPolicy
{
	internal static bool IsPlaceholderTexture( string packagePath )
	{
		if ( string.IsNullOrEmpty( packagePath ) ) return false;
		var stem = Stem( packagePath );
		return stem.Contains( "missing", StringComparison.OrdinalIgnoreCase )
			|| stem.Equals( "toolsblack", StringComparison.OrdinalIgnoreCase );
	}

	internal static void ApplyOverrides( UeMaterialDescription description, string requestedPackagePath, string baseMaterialPackage )
	{
		var requestedStem = Stem( requestedPackagePath );
		var baseStem = Stem( baseMaterialPackage );
		ApplyMasterParameters( description, requestedStem, baseStem );

		if ( requestedStem.Contains( "buildingwindowhouse", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Equals( "M_GlassGrid_Master", StringComparison.OrdinalIgnoreCase ) )
		{
			description.ColorTexture = null;
			description.UseColorMap = false;
			if ( description.VectorOverrides.TryGetValue( "Glass Color", out var glassColor ) )
				description.ColorTint = new UeVector4( glassColor.X, glassColor.Y, glassColor.Z, 1f );
			else
				description.ColorTint = new UeVector4( 0.35f, 0.52f, 0.78f, 1f );
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.Roughness = description.ScalarOverrides.TryGetValue( "Clean Roughness", out var cleanRough ) ? Math.Clamp( cleanRough, 0.04f, 1f ) : 0.12f;
			description.Metallic = 0.65f;
			description.HasMetallicOverride = true;
		}
		// Flattened HLOD/lightmap proxy materials and UV3PackerMaster instances sometimes resolve to
		// placeholder or generic atlas textures. Keep the screen dark instead of white.
		var colorStem = description.ColorTexture is { Length: > 0 } colorPath ? Stem( colorPath ) : string.Empty;
		var screenWhite = colorStem.Equals( "CanvasLoading_A", StringComparison.OrdinalIgnoreCase )
			|| colorStem.Equals( "CanvasLoading", StringComparison.OrdinalIgnoreCase );
		var screenStem = requestedStem.Contains( "Screen_MASTER", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "Screen_MASTER", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.Equals( "ArcadeScreen", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.Equals( "TriviaBoard", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.StartsWith( "StationColumn", StringComparison.OrdinalIgnoreCase );
		if ( screenWhite || ( screenStem && description.ColorTexture == null ) )
		{
			description.ColorTexture = null;
			description.UseColorMap = false;
			description.ColorTint = new UeVector4( 0.015f, 0.02f, 0.028f, 1f );
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.EmissiveScale = 0f;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.UseAlphaTest = false;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = false;
			description.UseUnlit = false;
			description.Opacity = 1f;
			description.Roughness = 0.35f;
			description.Metallic = 0f;
		}

		if ( requestedStem.Equals( "LobbyMapB", StringComparison.OrdinalIgnoreCase ) )
		{
			description.ColorTexture = "/Game/Textures/Lobby/MapDistance_A";
			description.UseColorMap = true;
			description.ColorTint = new UeVector4( 1f, 1f, 1f, 1f );
			description.UvTransform = new UeVector4( 0.53f, 0.95f, 0.46f, 0.0f );
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.UseAlphaTest = false;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = false;
			description.UseUnlit = false;
			description.Opacity = 1f;
			description.Roughness = 0.45f;
			description.Metallic = 0f;
		}

		var isOceanWater = requestedStem.Contains( "WaterOcean", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Equals( "M_Water", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.Contains( "PlazaOcean", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "PlazaOcean", StringComparison.OrdinalIgnoreCase );
		if ( isOceanWater )
		{
			description.ColorTexture = null;
			description.UseColorMap = false;
			description.NormalTexture = "/Game/BeachShader/Textures/SoftWater_N";
			description.UseNormalMap = true;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = false;
			description.UseAlphaTest = false;
			description.UseUnlit = false;
			description.UseTwoSided = true;
			description.ColorTint = new UeVector4( 0.025f, 0.14f, 0.26f, 1f );
			description.Opacity = 1f;
			description.Roughness = 0.12f;
			description.Metallic = 0.05f;
			description.HasMetallicOverride = true;
		}

		var isGlass = requestedStem.Contains( "glass", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "glass", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.Contains( "windowcheap", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "windowcheap", StringComparison.OrdinalIgnoreCase )
			|| requestedStem.Contains( "windowglass", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "windowglass", StringComparison.OrdinalIgnoreCase );
		var isHouseWindow = requestedStem.Contains( "buildingwindowhouse", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Equals( "M_GlassGrid_Master", StringComparison.OrdinalIgnoreCase );
		if ( isGlass && !isHouseWindow && !IsInvisibleMaterialName( requestedStem ) && !IsInvisibleMaterialName( baseStem ) )
		{
			var opaqueGlass = requestedStem.Contains( "glassopaque", StringComparison.OrdinalIgnoreCase )
				|| baseStem.Contains( "glassopaque", StringComparison.OrdinalIgnoreCase );
			description.ColorTexture = null;
			description.UseColorMap = false;
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.UseAlphaTest = false;
			description.UseAdditiveBlend = false;
			description.UseUnlit = false;
			if ( opaqueGlass )
			{
				description.UseTranslucent = false;
				description.ColorTint = new UeVector4( 0.07f, 0.10f, 0.13f, 1f );
				description.Opacity = 1f;
				description.Roughness = 0.08f;
				description.Metallic = 0.25f;
			}
			else
			{
				description.UseTranslucent = true;
				if ( description.VectorOverrides.TryGetValue( "Glass Color", out var glassColor ) )
					description.ColorTint = new UeVector4( glassColor.X, glassColor.Y, glassColor.Z, 1f );
				else
					description.ColorTint = new UeVector4( 0.28f, 0.48f, 0.62f, 1f );
				description.Opacity = description.ScalarOverrides.TryGetValue( "Opacity", out var glassOpacity )
					? Math.Clamp( glassOpacity, 0.08f, 0.8f )
					: 0.28f;
				description.Roughness = 0.06f;
				description.Metallic = 0.18f;
			}
			description.HasMetallicOverride = true;
		}

		if ( requestedStem.Equals( "BlobShadow", StringComparison.OrdinalIgnoreCase ) )
		{
			description.ColorTexture = "/Game/Textures/Tools/BlobShadow_A";
			description.UseColorMap = true;
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.UseAlphaTest = false;
			description.UseTranslucent = true;
			description.UseAdditiveBlend = false;
			description.UseUnlit = true;
			description.UseTwoSided = false;
			description.ColorTint = new UeVector4( 1f, 1f, 1f, 1f );
			description.Opacity = 1f;
			description.Roughness = 1f;
			description.Metallic = 0f;
			description.HasMetallicOverride = true;
		}

		if ( requestedStem.Equals( "FishingSignRegular", StringComparison.OrdinalIgnoreCase ) )
		{
			description.ColorTexture = "/Game/Textures/Lobby/Ads/FishingSign_A";
			// Wood frame, wood backing and picture; see TowerUniteMapGeometry.SelectTile.
			description.UseUv3Packer = true;
			description.Uv3Diffuse = [null, "/Game/Textures/Condo/Project39/WoodWall_A", "/Game/Textures/Lobby/Ads/FishingSign_A", "/Game/Textures/Minigolf/Forest/ForestFence_A"];
			description.Uv3Normal = [null, null, null, "/Game/Textures/Minigolf/Forest/ForestFence_N"];
			description.UseColorMap = true;
			description.NormalTexture = null;
			description.UseNormalMap = false;
			description.EmissiveTexture = null;
			description.UseEmissiveMap = false;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.OpacityTexture = null;
			description.UseOpacityMap = false;
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.UseAlphaTest = false;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = false;
			description.UseUnlit = false;
			description.UseTwoSided = false;
			description.ColorTint = new UeVector4( 1f, 1f, 1f, 1f );
			description.Opacity = 1f;
			description.Roughness = 0.55f;
			description.Metallic = 0f;
			description.HasMetallicOverride = true;
		}

		if ( requestedStem.Contains( "FreshCloth", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "CelebrationCloth", StringComparison.OrdinalIgnoreCase ) )
		{
			description.UseTwoSided = false;
		}

		if ( requestedStem.Equals( "houseDoor", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Equals( "houseDoor", StringComparison.OrdinalIgnoreCase ) )
		{
			description.Metallic = 0f;
			description.HasMetallicOverride = true;
		}
		if ( requestedStem.Contains( "mirrorfixture", StringComparison.OrdinalIgnoreCase )
			|| baseStem.Contains( "mirrorfixture", StringComparison.OrdinalIgnoreCase ) )
		{
			description.RoughnessTexture = null;
			description.MetallicTexture = null;
			description.MaskTexture = null;
			description.UseMaskMap = false;
			description.Roughness = 0.06f;
			description.Metallic = 0.95f;
			description.HasMetallicOverride = true;
		}
		if ( IsInvisibleMaterialName( requestedStem ) || IsInvisibleMaterialName( baseStem ) )
		{
			description.UseAlphaTest = true;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = false;
			description.UseUnlit = true;
			description.Opacity = 0f;
		}
	}

	/// <summary>
	/// The cooker strips the math out of material graphs, so what the shared masters do with their parameters is
	/// applied here by name.
	/// </summary>
	static void ApplyMasterParameters( UeMaterialDescription d, string requestedStem, string baseStem )
	{
		var white = new UeVector4( 1, 1, 1, 1 );

		if ( d.Switch( "base colour override" ) )
		{
			d.ColorTexture = null;
			d.ColorTint = d.Vector( "flat colour input", white );
		}
		if ( d.TextureOverrides.TryGetValue( "screen", out var picture ) || d.TextureOverrides.TryGetValue( "Image", out picture ) )
		{
			if ( !string.IsNullOrEmpty( picture ) ) d.ColorTexture = picture;
		}

		// Lamps drive their light output with this parameter; everything else scales the base colour.
		var isLamp = baseStem.Equals( "AdvancedLamp_MASTER", StringComparison.OrdinalIgnoreCase );
		if ( !isLamp && ( d.Defaults.Scalars.ContainsKey( "Brightness" ) || d.Defaults.Scalars.ContainsKey( "diffuse_brightness" ) ) )
		{
			var brightness = d.ScalarOverrides.TryGetValue( "Brightness", out var value )
				|| d.ScalarOverrides.TryGetValue( "diffuse_brightness", out value ) ? MathF.Max( value, 0f ) : 1f;
			d.ColorTint = Scale( d.ColorTint, brightness );
		}
		d.Desaturation = d.Scalar( "BaseTextureSaturation", d.Scalar( "Desaturation", 0f ) );
		d.HueShift = d.Scalar( "BaseTextureHueShift", d.Scalar( "HueShift", d.Scalar( "hue shift", 0f ) ) );

		if ( d.Switch( "WorldAligned" ) )
		{
			d.UseWorldAligned = true;
			d.WorldAlignedTiling = d.Scalar( "world texture scale", 250f ) * 0.3937008f;
		}
		else if ( !d.UseWorldAligned && ( d.Defaults.Scalars.ContainsKey( "base user tiling" ) || d.Defaults.Scalars.ContainsKey( "base tiling" ) ) )
		{
			var tiling = d.Scalar( "base tiling", 1f ) * d.Scalar( "base user tiling", 1f ) * d.Scalar( "UVScale", 1f );
			d.UvTransform = new UeVector4( tiling * d.Scalar( "scalex", 1f ), tiling * d.Scalar( "scaley", 1f ),
				d.Scalar( "shiftx", 0f ), d.Scalar( "shifty", 0f ) );
			d.UvRotation = d.Scalar( "rotation", 0f );
		}

		if ( d.Defaults.Switches.ContainsKey( "emissive from base colour" ) ) ApplyMasterEmissive( d );
		else if ( isLamp )
		{
			// Brightness is an override of a parameter inside AdvancedLampFunc; the master's default is 1.
			var brightness = d.Scalar( "Brightness", 1f );
			var lightColor = d.Vector( "Light color 1", d.ColorTint );
			if ( d.EmissiveTexture == null ) d.EmissiveColor = lightColor;
			else d.EmissiveColor = d.Vector( "Light color 1", new UeVector4( 1, 1, 1, 1 ) );
			d.EmissiveScale = d.Scalar( "emissive enabled", 1f ) > 0f ? Math.Clamp( brightness, 0f, MaxEmissive ) : 0f;
		}
		else if ( baseStem.Equals( "EmissiveColor_MASTER", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( !d.Switch( "diffuse map" ) ) d.ColorTexture = null;
			d.ColorTint = Multiply( d.Vector( "base colour", white ), d.Vector( "base colour tint", white ) );
			d.EmissiveTexture = d.ColorTexture;
			d.EmissiveColor = d.ColorTint;
			d.EmissiveScale = d.Scalar( "emissive enabled", 1f ) > 0f ? Math.Clamp( d.Scalar( "emissive power", 1f ), 0f, MaxEmissive ) : 0f;
		}
		else if ( baseStem.Equals( "TowerLobbyImages", StringComparison.OrdinalIgnoreCase ) )
		{
			d.EmissiveTexture = d.ColorTexture;
			d.EmissiveColor = white;
			d.EmissiveScale = Math.Clamp( d.Scalar( "EmissivePower", 1f ), 0f, 1f );
			d.ColorTint = Scale( white, 0f );
			var offset = d.Scalar( "StartImageOffset", 0f );
			d.UvTransform = d.Switch( "SwitchOrientation" ) ? new UeVector4( 1, 1, offset, 0 ) : new UeVector4( 1, 1, 0, offset );
		}
		else if ( baseStem.Contains( "Screen_MASTER", StringComparison.OrdinalIgnoreCase ) )
		{
			// The master corrects for its scanline and pixel mask, which are not reproduced; the picture is enough.
			d.EmissiveTexture = d.ColorTexture;
			d.EmissiveColor = d.Vector( "emissive colour", white );
			d.EmissiveScale = Math.Clamp( d.Scalar( "emissive power", 1f ), 0f, 1f );
		}
		else if ( d.HasScalar( "emissive power" ) )
		{
			d.EmissiveScale = d.Scalar( "emissive enabled", 1f ) > 0f ? Math.Clamp( d.Scalar( "emissive power", 1f ), 0f, MaxEmissive ) : 0f;
		}

		// Its "roughness level" remaps a stripped input; read as an absolute value it turns leaves into mirrors.
		if ( baseStem.Equals( "foliage_master", StringComparison.OrdinalIgnoreCase ) )
			d.Roughness = MathF.Max( d.Roughness, 0.7f );

		// The game mode screens share two atlases of four stacked pictures. Two of them animate a layer in front.
		var screen = requestedStem.ToLowerInvariant() switch
		{
			"ballracescreen2018" => (Atlas: 1, Row: 0),
			"minigolfscreen2018" => (Atlas: 1, Row: 1),
			"virusscreen2018" => (Atlas: 2, Row: 0),
			"acceleratescreen2018" => (Atlas: 2, Row: 1),
			_ => default
		};
		if ( screen.Atlas > 0 )
		{
			d.ColorTexture = d.EmissiveTexture = $"/Game/Textures/Lobby/GameWorldPorts/GameScreens{screen.Atlas}_A";
			d.UvTransform = new UeVector4( 1, 1, 0, screen.Row * 0.25f );
			d.UseUnlit = false;
			d.EmissiveColor = white;
			d.EmissiveScale = 0.75f;
		}

		// Its base colour is a constant that the cooker stripped, hue shifted by the instance.
		if ( baseStem.Equals( "BareMetal", StringComparison.OrdinalIgnoreCase ) && requestedStem.EndsWith( "Gold", StringComparison.OrdinalIgnoreCase ) )
		{
			d.ColorTint = new UeVector4( 0.83f, 0.58f, 0.2f, 1f );
			d.HueShift = 0f;
		}
	}

	const float MaxEmissive = 16f;

	static void ApplyMasterEmissive( UeMaterialDescription d )
	{
		var mask = d.Texture( "emissive mask" );
		var power = Math.Clamp( d.Scalar( "emissive power", 0f ), 0f, MaxEmissive );
		if ( d.Scalar( "emissive enabled", 1f ) <= 0f ) power = 0f;
		const string alphaGate = "turn on for emissive (in alpha)";
		var gated = d.Defaults.Switches.ContainsKey( alphaGate );
		if ( gated && !d.Switch( alphaGate ) ) power = 0f;
		d.EmissiveTexture = null;
		d.EmissiveScale = power;
		d.EmissiveColor = new UeVector4( 0, 0, 0, 1 );
		if ( power <= 0f ) return;

		var white = new UeVector4( 1, 1, 1, 1 );
		var color = Multiply( d.Vector( "emissive colour", white ), d.Vector( "emissive colour tint", white ) );
		if ( d.Switch( "emissive from base colour" ) )
		{
			d.EmissiveTexture = d.ColorTexture;
			color = Multiply( color, d.ColorTint );
		}
		else if ( gated || d.Switch( "emissive from alpha channel" ) )
		{
			d.EmissiveTexture = d.ColorTexture;
			d.UseEmissiveAlpha = d.ColorTexture != null;
		}
		else if ( mask != null && Stem( mask ).Equals( "100_black", StringComparison.OrdinalIgnoreCase ) ) return;
		else if ( mask != null && !Stem( mask ).Equals( "100_white", StringComparison.OrdinalIgnoreCase ) ) d.EmissiveTexture = mask;
		d.EmissiveColor = color;
	}

	/// <summary>
	/// UV3PackerMaster packs four materials into one. The third UV channel picks which one a triangle uses.
	/// </summary>
	internal static UeMaterialDescription GetUv3Tile( UeMaterialDescription description, int quadrant )
	{
		// Quadrant order (lo/hi U, lo/hi V) verified against wire fence, rope fence and sign geometry.
		var tile = quadrant switch { 0 => 3, 1 => 0, 2 => 1, _ => 2 };
		var name = tile switch { 0 => "Red", 1 => "Green", 2 => "Blue", _ => "Black" };
		var white = new UeVector4( 1, 1, 1, 1 );
		var variant = description.Clone();
		variant.UseUv3Packer = false;
		variant.ColorTexture = description.Uv3Diffuse[tile];
		variant.NormalTexture = description.Uv3Normal[tile];
		variant.MaskTexture = description.Uv3Mask[tile];
		variant.UseColorMap = variant.ColorTexture != null;
		variant.UseNormalMap = variant.NormalTexture != null;
		variant.UseMaskMap = variant.MaskTexture != null;
		// The master's Metallic input is driven by the packed ARM blue channel, which the cooker leaves unevaluated.
		if ( variant.MaskTexture != null && !description.HasMetallicOverride ) variant.Metallic = 1f;
		variant.ColorTint = Scale( description.Vector( "Color" + name, white ), description.Scalar( name + "Brightness", 1f ) );
		variant.Desaturation = description.Scalar( name + "Desaturation", description.Scalar( name + "Desaturation_", 0f ) );
		variant.HueShift = description.Scalar( name + "HueShift", 0f );
		var uvScale = description.Scalar( name + "UVScale", 1f );
		variant.UvTransform = new UeVector4( uvScale, uvScale, 0, 0 );
		var glows = description.Switch( name + "Emissive" );
		variant.EmissiveTexture = glows ? variant.ColorTexture : null;
		variant.UseEmissiveMap = variant.EmissiveTexture != null;
		variant.EmissiveColor = glows ? description.Vector( name + "EmissiveColor", white ) : new UeVector4( 0, 0, 0, 1 );
		variant.EmissiveScale = Math.Clamp( description.Scalar( name + "EmissiveBrightness", 1f ), 0f, MaxEmissive );
		// Only the Blue tile carries the cut-out (wire, rope net); the other tiles are solid.
		variant.UseAlphaTest = description.UseAlphaTest && tile == 2;
		variant.UseTwoSided = description.UseTwoSided || variant.UseAlphaTest;
		return variant;
	}

	static UeVector4 Scale( UeVector4 v, float scale ) => new( v.X * scale, v.Y * scale, v.Z * scale, v.W );
	static UeVector4 Multiply( UeVector4 a, UeVector4 b ) => new( a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W );

	static bool IsInvisibleMaterialName( string stem ) =>
		stem.Contains( "Invisible", StringComparison.OrdinalIgnoreCase );

	static string Stem( string packagePath )
	{
		var slash = packagePath.LastIndexOf( '/' );
		return slash >= 0 ? packagePath[( slash + 1 )..] : packagePath;
	}
}
