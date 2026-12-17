using System;

namespace AssettoCorsa;

/// <summary>
/// One KN5 material on <c>shaders/standard.shader</c> (generic packing): <c>txDiffuse</c>
/// to <c>g_tColor</c>, the normal slot to <c>g_tNormal</c> (channel-swizzled at decode:
/// AC normals are RGB-packed, generic packing reads X from alpha). Textures are lazy
/// children (<c>diffuse.vtex</c> / <c>normal.vtex</c>) resolved here in AC precedence
/// order: the selected skin's override file, this kn5's embedded image, a sibling kn5's
/// embedded image (cars/tracks share textures across files), then a loose file next to
/// the kn5. 1×1 placeholder embeds (generic exporters write solid-color 1×1 PNGs, some
/// pure blue) count as absent. Alpha-blended materials are translucent (glass-like ones
/// get reduced opacity); alpha-tested ones use cutout with the <c>alphaRef</c> property.
/// </summary>
public sealed class MaterialLoader( string kn5Rel, int materialIndex ) : ResourceLoader<GameMount>
{
	static readonly Texture FlatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 128 } ).Finish();

	Kn5 Kn5() => GameMount.OpenKn5( Host.FileSystem, kn5Rel );

	Kn5Material MaterialData => materialIndex >= 0 && materialIndex < Kn5().Materials.Count
		? Kn5().Materials[materialIndex]
		: null;

	Name NormalTextureName()
	{
		// ksPerPixelMultiMap_damage_dirt's txNormal is the DAMAGE normal (dents), blended
		// by damage amount in AC (zero when undamaged). Applying it full-strength makes
		// paint look dented everywhere; use the flat normal for those shaders instead.
		if ( MaterialData?.Shader.Text.ToLowerInvariant().Contains( "damage" ) == true ) return null;
		return MaterialData?.Textures
			.FirstOrDefault( t => t.Name.Text.ToLowerInvariant().Contains( "normal" ) )?.Texture;
	}

	Name DetailTextureName() => MaterialData?.Textures
		.FirstOrDefault( t => t.Name.Text.ToLowerInvariant().Contains( "txdetail" ) )?.Texture;

	/// <summary>True when the embedded entry is a tiny 1×1 placeholder (PNG or DDS header).</summary>
	bool IsPlaceholderEmbedded( Name texName )
	{
		var entry = Kn5().Textures.FirstOrDefault( t => t.Active != 0 && t.Name == texName );
		if ( entry is null || entry.Size > 4096 ) return false;
		using var stream = Host.FileSystem.OpenRead( kn5Rel );
		var bytes = new Kn5Reader( stream ).Texture( entry );
		if ( bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G' )
		{
			var w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
			var h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
			if ( w == 1 && h == 1 ) return true;
		}
		if ( bytes.Length >= 20 && bytes[0] == 'D' && bytes[1] == 'D' && bytes[2] == 'S' && bytes[3] == ' ' )
		{
			if ( BitConverter.ToUInt32( bytes, 12 ) == 1 && BitConverter.ToUInt32( bytes, 16 ) == 1 ) return true;
		}
		return false;
	}

	/// <summary>The loader for one texture name in AC precedence order, or null when the
	/// texture exists nowhere real. <see cref="Load"/> only requests children this returns
	/// non-null for, so missing maps fall back silently instead of logging file-not-found.</summary>
	float diffusePreserveRef = -1f;
	ResourceLoader TextureLoaderFor( Name textureName, bool normal = false, float preserveRef = -1f, bool allowMips = false )
	{
		if ( textureName is null ) return null;

		var skin = GameMount.FindSkinTexture( Host.FileSystem, kn5Rel, textureName.Text );
		if ( skin is not null ) return new LooseTextureLoader( skin, normal, preserveRef, allowMips );

		var kn5 = Kn5();
		if ( kn5.Textures.Any( t => t.Active != 0 && t.Name == textureName ) && !IsPlaceholderEmbedded( textureName ) )
			return new TextureLoader( kn5Rel, textureName, normal, preserveRef, allowMips );

		var sibling = GameMount.FindSiblingTextureKn5( Host.FileSystem, kn5Rel, textureName.Text );
		if ( sibling is not null ) return new TextureLoader( sibling, textureName, normal, preserveRef, allowMips );

		var loose = GameMount.FindLooseTexture( Host.FileSystem, kn5Rel, textureName.Text );
		return loose is null ? null : new LooseTextureLoader( loose, normal, preserveRef, allowMips );
	}

	/// <summary>Source bytes of a texture in the same precedence order as
	/// <see cref="TextureLoaderFor"/>, for alpha-evidence checks. Null when nowhere.</summary>
	byte[] LoadSourceBytes( Name textureName )
	{
		var skin = GameMount.FindSkinTexture( Host.FileSystem, kn5Rel, textureName.Text );
		if ( skin is not null ) return Host.FileSystem.ReadAllBytes( skin ).ToArray();

		var kn5 = Kn5();
		var entry = kn5.Textures.FirstOrDefault( t => t.Active != 0 && t.Name == textureName );
		if ( entry is not null && !IsPlaceholderEmbedded( textureName ) )
		{
			using var stream = Host.FileSystem.OpenRead( kn5Rel );
			return new Kn5Reader( stream ).Texture( entry );
		}

		var sibling = GameMount.FindSiblingTextureKn5( Host.FileSystem, kn5Rel, textureName.Text );
		if ( sibling is not null )
		{
			var siblingEntry = GameMount.OpenKn5( Host.FileSystem, sibling ).FindTexture( textureName );
			if ( siblingEntry is not null )
			{
				using var stream = Host.FileSystem.OpenRead( sibling );
				return new Kn5Reader( stream ).Texture( siblingEntry );
			}
		}

		var loose = GameMount.FindLooseTexture( Host.FileSystem, kn5Rel, textureName.Text );
		return loose is null ? null : Host.FileSystem.ReadAllBytes( loose ).ToArray();
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name switch
		{
			"diffuse.vtex" => TextureLoaderFor( MaterialData?.DiffuseTexture(), preserveRef: diffusePreserveRef ),
			"normal.vtex" => TextureLoaderFor( NormalTextureName(), normal: true ),
			"detail.vtex" => TextureLoaderFor( DetailTextureName(), allowMips: true ),
			_ => null,
		};
	}

	static bool IsGlassLike( Kn5Material mat )
	{
		if ( mat.Name.Text.ToLowerInvariant().Contains( "glass" ) ) return true;
		if ( mat.Name.Text.ToLowerInvariant().Contains( "windscreen" ) ) return true;
		if ( mat.Shader.Text.ToLowerInvariant().Contains( "windscreen" ) ) return true;
		var diffuse = mat.DiffuseTexture();
		return diffuse is not null && diffuse.Text.ToLowerInvariant().Contains( "glass" );
	}

	static bool IsAlphaTestShader( Kn5Material mat )
	{
		var shader = mat.Shader.Text;
		return shader.EndsWith( "AT", StringComparison.OrdinalIgnoreCase )
			|| shader.Contains( "_AT_", StringComparison.OrdinalIgnoreCase );
	}

	static bool IsGrassLike( Kn5Material mat )
	{
		if ( mat.Name.Text.ToLowerInvariant().Contains( "grass" ) ) return true;
		if ( mat.Name.Text.ToLowerInvariant().Contains( "tree" ) ) return true;
		if ( mat.Name.Text.ToLowerInvariant().Contains( "leaf" ) ) return true;
		if ( mat.Shader.Text.ToLowerInvariant().Contains( "grass" ) ) return true;
		if ( mat.Shader.Text.ToLowerInvariant().Contains( "tree" ) ) return true;
		var diffuse = mat.DiffuseTexture();
		return diffuse is not null && diffuse.Text.ToLowerInvariant().Contains( "grass" );
	}

	protected override object Load()
	{
		var mat = MaterialData;
		if ( mat is null ) return null;

		var diffuseName = mat.DiffuseTexture();
		var metaAlphaTested = GameMount.ShaderIsAlphaTested( Host.FileSystem, mat.Shader.Text );
		var diffuseHasAlpha = false;
		if ( mat.AlphaBlendMode == 0 && !mat.AlphaTested && diffuseName is not null && (IsGrassLike( mat ) || IsAlphaTestShader( mat )) && TextureLoaderFor( diffuseName ) is not null )
		{
			var bytes = LoadSourceBytes( diffuseName );
			diffuseHasAlpha = bytes is not null && TextureDecode.HasAlphaVariation( bytes );
		}

		var effectiveAlphaTest = mat.AlphaTested || metaAlphaTested || diffuseHasAlpha;
		var authoredRef = mat.Property( "ksAlphaRef" )?.Value ?? mat.Property( "alphaRef" )?.Value;
		var reference = mat.AlphaTested || metaAlphaTested
			? Math.Clamp( authoredRef ?? 0.5f, 0.01f, 0.99f )
			: 0.5f;
		// Coverage-preserved mips for the diffuse when cutout will be enabled (see
		// TextureDecode.UploadPreserved): distant blades thin by coverage instead of
		// solidifying as averaged alpha crosses the reference.
		diffusePreserveRef = (effectiveAlphaTest && mat.AlphaBlendMode == 0 && diffuseName is not null && TextureLoaderFor( diffuseName ) is not null)
			? reference
			: -1f;
		var material = Material.Create( Path, GameMount.ShaderPath );
		if ( material is null ) return null;

		material.Set( "Packing", 2 );

		var diffuse = diffuseName is not null && TextureLoaderFor( diffuseName ) is not null
			? Texture.Load( $"{Path}/diffuse.vtex" )
			: null;
		material.Set( "g_tColor", diffuse is { IsError: false } ? diffuse : Texture.White );

		var normalName = NormalTextureName();
		var normal = normalName is not null && TextureLoaderFor( normalName, normal: true ) is not null
			? Texture.Load( $"{Path}/normal.vtex" )
			: null;
		material.Set( "g_tNormal", normal is { IsError: false } ? normal : FlatNormal );

		// Cutout by authored flag, or by texture-alpha evidence (exporters often leave
		// AlphaTested false on grass/foliage cards; AC/CSP cut out by alpha regardless).
		// Detail map (AC txDetail, tiled by detailUVMultiplier): near/mid-frequency detail
		// over the base diffuse, Mod2X. Without it large ground/road surfaces go mushy
		// and pale at distance as base mips take over.
		var detailName = DetailTextureName();
		var useDetail = mat.Property( "useDetail" )?.Value ?? 1f;
		var detailShaderOk = mat.Shader.Text.StartsWith( "ksPerPixel", StringComparison.Ordinal );
		if ( detailName is not null && detailShaderOk && useDetail != 0f && TextureLoaderFor( detailName ) is not null )
		{
			var detailTex = Texture.Load( $"{Path}/detail.vtex" );
			if ( detailTex is { IsError: false } )
			{
				material.Set( "DetailMode", 1 );
				material.Set( "g_tDetail", detailTex );
				var mult = mat.Property( "detailUVMultiplier" )?.Value ?? 1f;
				if ( mult <= 0f ) mult = 1f;
				material.Set( "DetailTexCoordScale", new Vector2( mult, mult ) );
			}
		}

		if ( mat.AlphaBlendMode != 0 )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			if ( IsGlassLike( mat ) )
				material.Set( "OpacityScale", 0.4f );
		}
		else if ( effectiveAlphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( diffusePreserveRef < 0f && IsGrassLike( mat ) )
				reference = Math.Max( reference, 0.7f );
			if ( IsGrassLike( mat ) )
				material.Set( "AntiAliasedEdgeStrength", 0f );
			material.Set( "AlphaTestReference", reference );
		}

		return material;
	}
}
