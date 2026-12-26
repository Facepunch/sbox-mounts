using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine4.Formats;

public interface IUe4MaterialContext
{
	Ue4Package? LoadPackage( string packagePath );
	bool TryGetAsset( string packagePath, out AssetRecord record );
	bool IsPlaceholderTexture( string packagePath ) => false;
	void ApplyMaterialOverrides( UeMaterialDescription description, string requestedPackagePath, string baseMaterialPackage ) { }
}

public sealed class UeMaterialDescription
{
	public string? ColorTexture;
	public string? NormalTexture;
	public string? EmissiveTexture;
	public string? OpacityTexture;
	public string? MaskTexture;
	public string? RoughnessTexture;
	public string? MetallicTexture;
	public string? TintMaskTexture;
	public bool HasMetallicOverride;
	public UeVector4 ColorTint = new( 1, 1, 1, 1 );
	public UeVector4 UvTransform = new( 1, 1, 0, 0 );
	public bool UseWorldAligned;
	public float WorldAlignedTiling = 98.4f;
	/// <summary>UV rotation in turns around the texture centre.</summary>
	public float UvRotation;
	/// <summary>Hue rotation in turns.</summary>
	public float HueShift;
	public float Desaturation;
	/// <summary>Emission is masked by the alpha channel of <see cref="EmissiveTexture"/> instead of its colour.</summary>
	public bool UseEmissiveAlpha;
	public bool UseUv3Packer;
	public string?[] Uv3Diffuse = new string?[4];
	public string?[] Uv3Normal = new string?[4];
	public string?[] Uv3Mask = new string?[4];
	public UeVector4 EmissiveColor = new( 0, 0, 0, 1 );
	public float EmissiveScale = 1;
	public float Roughness = 0.65f;
	public float Metallic;
	public float Cutoff = 0.333f;
	public float Opacity = 1f;
	public bool UseColorMap;
	public bool UseNormalMap;
	public bool UseEmissiveMap;
	public bool UseOpacityMap;
	public bool UseMaskMap;
	public bool UseRoughnessMap;
	public bool UseMetallicMap;
	public bool UseTintMask;
	public bool UseAlphaTest;
	public bool UseTranslucent;
	public bool UseAdditiveBlend;
	public bool UseUnlit;
	public bool UseTwoSided;
	public string? ParentPackage;
	public string BaseMaterialPackage = string.Empty;
	public string BlendMode = "BLEND_Opaque";
	public string ShadingModel = "MSM_DefaultLit";
	public Dictionary<string, string?> TextureOverrides = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, UeVector4> VectorOverrides = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> ScalarOverrides = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, bool> StaticSwitchOverrides = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Values the base material declares for its parameters. Used when no instance overrides them.</summary>
	public UeMaterialDefaults Defaults = new();
	public List<string> CandidateTextures = [];

	public bool HasScalar( string name ) => Defaults.Scalars.ContainsKey( name ) || ScalarOverrides.ContainsKey( name );
	public bool HasVector( string name ) => Defaults.Vectors.ContainsKey( name ) || VectorOverrides.ContainsKey( name );

	public float Scalar( string name, float fallback ) =>
		ScalarOverrides.TryGetValue( name, out var value ) || Defaults.Scalars.TryGetValue( name, out value ) ? value : fallback;

	public UeVector4 Vector( string name, UeVector4 fallback ) =>
		VectorOverrides.TryGetValue( name, out var value ) || Defaults.Vectors.TryGetValue( name, out value ) ? value : fallback;

	public string? Texture( string name ) =>
		TextureOverrides.TryGetValue( name, out var value ) || Defaults.Textures.TryGetValue( name, out value ) ? value : null;

	public bool Switch( string name ) =>
		StaticSwitchOverrides.TryGetValue( name, out var value ) || Defaults.Switches.TryGetValue( name, out value ) ? value : false;

	public UeMaterialDescription Clone() => new()
	{
		ColorTexture = ColorTexture,
		NormalTexture = NormalTexture,
		EmissiveTexture = EmissiveTexture,
		OpacityTexture = OpacityTexture,
		MaskTexture = MaskTexture,
		RoughnessTexture = RoughnessTexture,
		MetallicTexture = MetallicTexture,
		TintMaskTexture = TintMaskTexture,
		HasMetallicOverride = HasMetallicOverride,
		ColorTint = ColorTint,
		UvTransform = UvTransform,
		UseWorldAligned = UseWorldAligned,
		WorldAlignedTiling = WorldAlignedTiling,
		UvRotation = UvRotation,
		HueShift = HueShift,
		Desaturation = Desaturation,
		UseEmissiveAlpha = UseEmissiveAlpha,
		UseUv3Packer = UseUv3Packer,
		Uv3Diffuse = new string?[] { Uv3Diffuse[0], Uv3Diffuse[1], Uv3Diffuse[2], Uv3Diffuse[3] },
		Uv3Normal = new string?[] { Uv3Normal[0], Uv3Normal[1], Uv3Normal[2], Uv3Normal[3] },
		Uv3Mask = new string?[] { Uv3Mask[0], Uv3Mask[1], Uv3Mask[2], Uv3Mask[3] },
		EmissiveColor = EmissiveColor,
		EmissiveScale = EmissiveScale,
		Roughness = Roughness,
		Metallic = Metallic,
		Cutoff = Cutoff,
		Opacity = Opacity,
		UseColorMap = UseColorMap,
		UseNormalMap = UseNormalMap,
		UseEmissiveMap = UseEmissiveMap,
		UseOpacityMap = UseOpacityMap,
		UseMaskMap = UseMaskMap,
		UseRoughnessMap = UseRoughnessMap,
		UseMetallicMap = UseMetallicMap,
		UseTintMask = UseTintMask,
		UseAlphaTest = UseAlphaTest,
		UseTranslucent = UseTranslucent,
		UseAdditiveBlend = UseAdditiveBlend,
		UseUnlit = UseUnlit,
		UseTwoSided = UseTwoSided,
		ParentPackage = ParentPackage,
		BaseMaterialPackage = BaseMaterialPackage,
		BlendMode = BlendMode,
		ShadingModel = ShadingModel,
		TextureOverrides = new Dictionary<string, string?>( TextureOverrides, StringComparer.OrdinalIgnoreCase ),
		VectorOverrides = new Dictionary<string, UeVector4>( VectorOverrides, StringComparer.OrdinalIgnoreCase ),
		ScalarOverrides = new Dictionary<string, float>( ScalarOverrides, StringComparer.OrdinalIgnoreCase ),
		StaticSwitchOverrides = new Dictionary<string, bool>( StaticSwitchOverrides, StringComparer.OrdinalIgnoreCase ),
		Defaults = Defaults,
		CandidateTextures = new List<string>( CandidateTextures )
	};
}

public sealed class UeMaterialDefaults
{
	public Dictionary<string, string?> Textures = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, UeVector4> Vectors = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, float> Scalars = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, bool> Switches = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Cooked packages omit values equal to the class default, which is zero or false, so a parameter without a
	/// stored default is zero rather than unknown.
	/// </summary>
	internal static UeMaterialDefaults Read( Ue4Package package )
	{
		var defaults = new UeMaterialDefaults();
		foreach ( var export in package.Exports )
		{
			var type = export.ClassName;
			if ( !type.Contains( "Parameter", StringComparison.OrdinalIgnoreCase ) ) continue;
			var props = package.GetProperties( export );
			var name = props.GetName( "ParameterName" );
			if ( string.IsNullOrEmpty( name ) ) continue;
			var value = props.Find( "DefaultValue" );
			if ( type.Contains( "Switch", StringComparison.OrdinalIgnoreCase ) )
				defaults.Switches.TryAdd( name, value?.BoolValue ?? false );
			else if ( type.Contains( "ScalarParameter", StringComparison.OrdinalIgnoreCase ) )
				defaults.Scalars.TryAdd( name, value?.FloatValue ?? 0f );
			else if ( type.Contains( "VectorParameter", StringComparison.OrdinalIgnoreCase ) )
				defaults.Vectors.TryAdd( name, value?.AsLinearColor() ?? new UeVector4( 0, 0, 0, 0 ) );
			else if ( props.Find( "Texture" ) is { Kind: UePropertyKind.ObjectRef } texture && texture.ObjectRef != 0 )
				defaults.Textures.TryAdd( name, package.ResolveObjectPackagePath( texture.ObjectRef ) );
		}
		return defaults;
	}
}

public static class UeMaterial
{
	public static UeMaterialDescription Resolve( Ue4Package package, string requestedPackagePath, IUe4MaterialContext context )
	{
		var chain = new List<(Ue4Package Package, UeExport Export)>();
		var current = package;
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		UeExport? baseMaterial = null;
		string? directParent = null;

		for ( var depth = 0; depth < 32; depth++ )
		{
			if ( !visited.Add( current.PackagePath ) )
				throw new InvalidDataException( $"Material parent cycle at {current.PackagePath}" );
			var export = FindMaterialExport( current ) ?? throw new InvalidDataException( $"No Material/MaterialInstance export in {current.PackagePath}" );
			chain.Add( (current, export) );
			if ( export.ClassName.Equals( "Material", StringComparison.OrdinalIgnoreCase ) )
			{
				baseMaterial = export;
				break;
			}

			var props = current.GetProperties( export );
			var parentRef = props.GetObjectRef( "Parent" );
			var parentPath = parentRef != 0 ? current.ResolveObjectPackagePath( parentRef ) : string.Empty;
			if ( string.IsNullOrEmpty( parentPath ) )
			{
				// Some cooked instances lose their Parent reference but keep their texture overrides.
				if ( depth == 0 && export.ClassName.Contains( "MaterialInstance", StringComparison.OrdinalIgnoreCase ) )
				{
					baseMaterial = export;
					break;
				}
				throw new InvalidDataException( $"Material instance {current.PackagePath} has no parent" );
			}
			if ( depth == 0 ) directParent = parentPath;
			if ( parentPath.Equals( current.PackagePath, StringComparison.OrdinalIgnoreCase ) )
				break;
			var parentPackage = context.LoadPackage( parentPath );
			if ( parentPackage == null ) throw new InvalidDataException( $"Missing parent package {parentPath} for {current.PackagePath}" );
			current = parentPackage;
		}
		if ( baseMaterial == null )
			throw new InvalidDataException( $"Material chain from {requestedPackagePath} has no base Material" );

		var description = new UeMaterialDescription { ParentPackage = directParent, BaseMaterialPackage = current.PackagePath };
		var layers = new List<(Ue4Package Package, UeStruct Props)>();
		for ( var i = chain.Count - 1; i >= 0; i-- )
		{
			var (pkg, exp) = chain[i];
			var props = pkg.GetProperties( exp );
			if ( exp.ClassName.Equals( "Material", StringComparison.OrdinalIgnoreCase ) ) continue;
			layers.Add( (pkg, props) );
		}

		// Base-to-child so the requested instance (last) wins.
		foreach ( var (pkg, props) in layers )
			MergeInstanceOverrides( description, pkg, props );

		var basePkg = chain[^1].Package;
		var baseProps = basePkg.GetProperties( chain[^1].Export );
		description.Defaults = UeMaterialDefaults.Read( basePkg );
		var graph = new MaterialGraph( basePkg, description, context );
		var baseColorValue = graph.EvaluateInput( baseProps, "BaseColor" );
		var normalValue = graph.EvaluateInput( baseProps, "Normal" );
		var emissiveValue = graph.EvaluateInput( baseProps, "EmissiveColor" );
		var roughnessValue = graph.EvaluateInput( baseProps, "Roughness" );
		var metallicValue = graph.EvaluateInput( baseProps, "Metallic" );
		var opacityValue = graph.EvaluateInput( baseProps, "Opacity" );
		var opacityMaskValue = graph.EvaluateInput( baseProps, "OpacityMask" );

		var blendMode = GetString( baseProps, "BlendMode", "BLEND_Opaque" );
		var twoSided = baseProps.GetBool( "TwoSided", false );
		var shadingModel = GetString( baseProps, "ShadingModel", "MSM_DefaultLit" );
		var cutoff = baseProps.GetFloat( "OpacityMaskClipValue", 0.333f );

		// Instance base property overrides (if the cooked struct stored any non-default values).
		foreach ( var (pkg, props) in layers )
		{
			if ( props.Find( "BasePropertyOverrides" ) is { Struct: { } overrides } )
			{
				var bm = overrides.Find( "BlendMode" )?.StringValue;
				if ( !string.IsNullOrEmpty( bm ) && !bm.Equals( "None", StringComparison.OrdinalIgnoreCase ) ) blendMode = bm;
				var sm = overrides.Find( "ShadingModel" )?.StringValue;
				if ( !string.IsNullOrEmpty( sm ) && !sm.Equals( "None", StringComparison.OrdinalIgnoreCase ) ) shadingModel = sm;
				if ( overrides.Find( "OpacityMaskClipValue" ) is { } c ) cutoff = c.FloatValue;
				if ( overrides.Find( "TwoSided" ) is { } ts ) twoSided = ts.BoolValue;
			}
		}
		if ( description.ScalarOverrides.ContainsKey( "OpacityMaskClipValue" ) ) cutoff = description.ScalarOverrides["OpacityMaskClipValue"];

		description.BlendMode = blendMode;
		description.ShadingModel = shadingModel;
		description.Cutoff = cutoff;
		description.UseTwoSided = twoSided
			|| shadingModel.Contains( "TwoSidedFoliage", StringComparison.OrdinalIgnoreCase )
			|| shadingModel.Contains( "TwoSided", StringComparison.OrdinalIgnoreCase );
		description.UseAlphaTest = blendMode.Equals( "BLEND_Masked", StringComparison.OrdinalIgnoreCase );
		description.UseTranslucent = blendMode.Equals( "BLEND_Translucent", StringComparison.OrdinalIgnoreCase );
		description.UseAdditiveBlend = blendMode.Equals( "BLEND_Additive", StringComparison.OrdinalIgnoreCase );
		description.UseUnlit = shadingModel.Equals( "MSM_Unlit", StringComparison.OrdinalIgnoreCase );

		ApplyColor( description, baseColorValue );
		ApplyNormal( description, normalValue );
		ApplyEmissive( description, emissiveValue );
		ApplyScalarInput( description, roughnessValue, ( d, v ) => d.Roughness = v, "Roughness" );
		ApplyScalarInput( description, metallicValue, ( d, v ) => d.Metallic = v, "Metallic" );
		ApplyOpacity( description, opacityValue, opacityMaskValue );
		if ( FindScalarOverride( description, "Opacity" ) is { } opacityScalar )
			description.Opacity = Math.Clamp( opacityScalar, 0f, 1f );

		// Collect candidate textures from every package in the chain and all override values.
		var candidates = new List<string>();
		var seenTextures = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		void AddCandidate( string? path )
		{
			if ( string.IsNullOrEmpty( path ) || !path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return;
			if ( context.TryGetAsset( path, out var asset ) && !asset.AssetClass.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) ) return;
			if ( seenTextures.Add( path ) ) candidates.Add( path );
		}
		foreach ( var (pkg, _) in chain )
		{
			foreach ( var import in pkg.Imports )
			{
				if ( import.ClassName.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase )
					|| ( context.TryGetAsset( import.PackagePath, out var record ) && record.AssetClass.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) ) )
					AddCandidate( import.PackagePath );
			}
		}
		foreach ( var value in description.TextureOverrides.Values ) AddCandidate( value );
		description.CandidateTextures = candidates;

		// UE4.22 cooks BaseColor, Roughness, Opacity and OpacityMask out of the Material export (editor-only),
		// so the inputs cannot be walked for those slots. Resolve them from explicit texture parameters instead.
		var explicitTextures = CollectTextureParameters( basePkg, description, context );
		var activeColors = ActiveColorVariants( description );
		var explicitColor = SelectByRole( explicitTextures, TextureRole.Color, activeColors, context );
		var explicitMask = SelectByRole( explicitTextures, TextureRole.Mask, activeColors, context );
		var explicitNormal = SelectByRole( explicitTextures, TextureRole.Normal, activeColors, context );
		// Base material emissive parameters usually default to a white placeholder while an emissive enable
		// scalar is off; only trust an emissive texture when the instance explicitly overrides it.
		var overrideTextures = description.TextureOverrides
			.Where( kv => !string.IsNullOrEmpty( kv.Value ) && kv.Value.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) && !IsPlaceholderTexture( context, kv.Value ) )
			.ToDictionary( kv => kv.Key, kv => kv.Value!, StringComparer.OrdinalIgnoreCase );
		var explicitEmissive = SelectByRole( overrideTextures, TextureRole.Emissive, activeColors, context );
		var explicitOpacity = SelectByRole( explicitTextures, TextureRole.Opacity, activeColors, context );
		var explicitRoughness = SelectByRole( overrideTextures, TextureRole.Roughness, activeColors, context );
		var explicitMetallic = SelectByRole( overrideTextures, TextureRole.Metallic, activeColors, context );

		var materialStem = Stem( current.PackagePath );
		var requestedStem = Stem( requestedPackagePath );
		var colorReference = explicitColor ?? description.ColorTexture ?? string.Empty;
		int BestRank( string path ) => Math.Min( Rank( path, requestedStem ), Rank( path, materialStem ) );
		var normalCandidates = candidates.Where( p => !IsPlaceholderTexture( context, p ) && IsNormal( context, p ) ).OrderBy( BestRank ).ThenBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();
		var emissiveCandidates = candidates.Where( p => !IsPlaceholderTexture( context, p ) && IsEmissive( Stem( p ) ) ).OrderBy( BestRank ).ThenBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();
		var opacityCandidates = candidates.Where( p => !IsPlaceholderTexture( context, p ) && IsOpacity( Stem( p ), description )
			&& ( SharesTextureBase( Stem( p ), colorReference ) || SharesTextureBase( Stem( p ), materialStem ) || SharesTextureBase( Stem( p ), requestedStem ) ) )
			.OrderBy( BestRank ).ThenBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();
		var colorCandidates = candidates.Where( p => !IsPlaceholderTexture( context, p ) && !IsHeightTexture( Stem( p ) ) && !IsNormal( context, p ) && !IsEmissive( Stem( p ) ) && !IsOpacity( Stem( p ), description ) && !IsMaskTexture( context, p ) )
			.OrderBy( BestRank ).ThenBy( p => ColorSuffixRank( Stem( p ) ) ).ThenBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();
		var maskCandidates = candidates.Where( p => !IsPlaceholderTexture( context, p ) && IsCombinedMaskTexture( context, p ) ).OrderBy( BestRank ).ThenBy( p => p, StringComparer.OrdinalIgnoreCase ).ToList();

		if ( explicitColor != null ) description.ColorTexture = explicitColor;
		else if ( description.ColorTexture == null && colorCandidates.Count > 0 )
			description.ColorTexture = colorCandidates.First();

		if ( explicitMask != null ) description.MaskTexture = explicitMask;
		else if ( description.MaskTexture == null )
			description.MaskTexture = maskCandidates.FirstOrDefault();
		if ( IsPlaceholderTexture( context, description.ColorTexture ) ) description.ColorTexture = null;
		if ( explicitRoughness != null ) description.RoughnessTexture = explicitRoughness;
		if ( explicitMetallic != null ) description.MetallicTexture = explicitMetallic;
		foreach ( var kv in description.TextureOverrides )
		{
			if ( string.IsNullOrEmpty( kv.Value ) || !kv.Value.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) || IsPlaceholderTexture( context, kv.Value ) ) continue;
			if ( kv.Key.Contains( "tint mask", StringComparison.OrdinalIgnoreCase ) || kv.Key.Contains( "colour mask", StringComparison.OrdinalIgnoreCase ) || kv.Key.Contains( "color mask", StringComparison.OrdinalIgnoreCase ) )
				description.TintMaskTexture ??= kv.Value;
		}

		if ( explicitNormal != null ) description.NormalTexture = explicitNormal;
		else if ( description.NormalTexture == null ) description.NormalTexture = normalCandidates.FirstOrDefault();

		if ( explicitEmissive != null ) description.EmissiveTexture = explicitEmissive;
		else if ( description.EmissiveTexture == null ) description.EmissiveTexture = emissiveCandidates.FirstOrDefault();

		if ( explicitOpacity != null ) description.OpacityTexture = explicitOpacity;
		else if ( description.OpacityTexture == null && !TextureHasAlpha( context, description.ColorTexture ) )
			description.OpacityTexture = opacityCandidates.FirstOrDefault();

		var matchingVector = description.VectorOverrides.FirstOrDefault( kv => IsSurfaceTint( kv.Key ) );
		if ( description.HasVector( BaseTint ) )
			description.ColorTint = description.Vector( BaseTint, description.ColorTint );
		else if ( matchingVector.Key != null )
		{
			var v = matchingVector.Value;
			description.ColorTint = new UeVector4(
				description.ColorTint.X * v.X,
				description.ColorTint.Y * v.Y,
				description.ColorTint.Z * v.Z,
				description.ColorTint.W );
		}
		else if ( description.ColorTexture == null )
		{
			foreach ( var param in basePkg.Exports )
			{
				if ( !param.ClassName.Contains( "VectorParameter", StringComparison.OrdinalIgnoreCase ) ) continue;
				var pp = basePkg.GetProperties( param );
				var name = pp.GetName( "ParameterName" );
				if ( !IsSurfaceTint( name ) ) continue;
				if ( pp.Find( "DefaultValue" ) is { } dv )
					description.ColorTint = dv.AsLinearColor();
				break;
			}
		}

		if ( description.EmissiveTexture != null && description.EmissiveColor.X == 0 && description.EmissiveColor.Y == 0 && description.EmissiveColor.Z == 0 )
			description.EmissiveColor = new UeVector4( 1, 1, 1, 1 );

		if ( description.Roughness < 0 || float.IsNaN( description.Roughness ) || roughnessValue.Kind == EvalKind.Unknown || roughnessValue.Kind == EvalKind.Texture )
		{
			description.Roughness = FindScalarOverride( description, "Roughness" ) ?? DefaultScalarParameter( basePkg, "Roughness", 0.65f );
		}
		if ( description.RoughnessTexture != null && description.Roughness <= 0.02f )
			description.Roughness = 1f;
		if ( description.Metallic < 0 || float.IsNaN( description.Metallic ) || metallicValue.Kind == EvalKind.Unknown || metallicValue.Kind == EvalKind.Texture )
		{
			description.Metallic = FindScalarOverride( description, "Metallic", "Metalness" ) ?? DefaultScalarParameter( basePkg, "Metallic", 0f );
		}
		description.HasMetallicOverride = description.ScalarOverrides.ContainsKey( "Metallic" ) || description.ScalarOverrides.ContainsKey( "Metalness" );
		if ( description.RoughnessTexture == null && roughnessValue.Kind == EvalKind.Texture
			&& IsSeparateRoughnessTexture( Stem( roughnessValue.Texture ?? string.Empty ) ) && !IsPlaceholderTexture( context, roughnessValue.Texture ) )
			description.RoughnessTexture = roughnessValue.Texture;
		if ( description.MetallicTexture == null && metallicValue.Kind == EvalKind.Texture
			&& IsSeparateMetallicTexture( Stem( metallicValue.Texture ?? string.Empty ) ) && !IsPlaceholderTexture( context, metallicValue.Texture ) )
			description.MetallicTexture = metallicValue.Texture;
		if ( description.MetallicTexture != null && description.Metallic <= 0f )
			description.Metallic = 1f;
		if ( description.RoughnessTexture != null && description.Roughness <= 0.02f )
			description.Roughness = 1f;

		if ( description.BaseMaterialPackage.Contains( "MasterWA", StringComparison.OrdinalIgnoreCase )
			|| description.BaseMaterialPackage.Contains( "WorldAligned", StringComparison.OrdinalIgnoreCase ) )
		{
			description.UseWorldAligned = true;
			var tiling = description.Scalar( "base tiling", description.Scalar( "scale", 0f ) );
			if ( tiling > 0f ) description.WorldAlignedTiling = tiling * description.Scalar( "base user tiling", 1f ) * 0.3937008f;
		}
		if ( description.BaseMaterialPackage.Contains( "UV3PackerMaster", StringComparison.OrdinalIgnoreCase )
			|| description.TextureOverrides.ContainsKey( "DiffuseRed" ) )
		{
			description.UseUv3Packer = true;
			string? Tile( string prefix, int index )
			{
				var name = prefix + index switch { 0 => "Red", 1 => "Green", 2 => "Blue", _ => "Black" };
				return description.Texture( name );
			}
			for ( var i = 0; i < 4; i++ )
			{
				description.Uv3Diffuse[i] = Tile( "Diffuse", i );
				description.Uv3Normal[i] = Tile( "Normal", i );
				description.Uv3Mask[i] = Tile( "ARM", i );
			}
		}
		context.ApplyMaterialOverrides( description, requestedPackagePath, current.PackagePath );

		// Some cooked base materials lose their constant BaseColor node; retain the fallback tint
		// carried by the asset name instead of rendering those materials plain white.
		if ( description.ColorTexture == null && description.ColorTint.X > 0.99f && description.ColorTint.Y > 0.99f && description.ColorTint.Z > 0.99f )
		{
			if ( NamedColor( requestedStem ) is { } named ) description.ColorTint = named;
		}
		if ( IsPlaceholderTexture( context, description.ColorTexture ) ) description.ColorTexture = null;
		if ( IsPlaceholderTexture( context, description.NormalTexture ) ) description.NormalTexture = null;
		if ( IsPlaceholderTexture( context, description.EmissiveTexture ) ) description.EmissiveTexture = null;
		if ( IsPlaceholderTexture( context, description.OpacityTexture ) ) description.OpacityTexture = null;
		if ( IsPlaceholderTexture( context, description.MaskTexture ) ) description.MaskTexture = null;
		if ( IsPlaceholderTexture( context, description.RoughnessTexture ) ) description.RoughnessTexture = null;
		if ( IsPlaceholderTexture( context, description.MetallicTexture ) ) description.MetallicTexture = null;
		if ( IsPlaceholderTexture( context, description.TintMaskTexture ) ) description.TintMaskTexture = null;

		description.UseColorMap = description.ColorTexture != null;
		description.UseNormalMap = description.NormalTexture != null;
		description.UseEmissiveMap = description.EmissiveTexture != null;
		description.UseOpacityMap = description.OpacityTexture != null;
		description.UseMaskMap = description.MaskTexture != null;
		description.UseRoughnessMap = description.RoughnessTexture != null;
		description.UseMetallicMap = description.MetallicTexture != null;
		description.UseTintMask = description.TintMaskTexture != null;
		return description;
	}

	const string BaseTint = "base colour tint";

	static bool IsSurfaceTint( string name ) =>
		ContainsAny( name, "Color", "Colour", "Tint" ) && !ContainsAny( name, "emissive", "invert", "fresnal", "glow" );

	static UeExport? FindMaterialExport( Ue4Package package )
	{
		UeExport? material = null;
		foreach ( var export in package.Exports )
		{
			if ( export.OuterIndex != 0 ) continue;
			if ( export.ClassName.Equals( "Material", StringComparison.OrdinalIgnoreCase ) ) return export;
			if ( export.ClassName.Contains( "MaterialInstance", StringComparison.OrdinalIgnoreCase ) ) material ??= export;
		}
		if ( material != null ) return material;
		return package.Exports.FirstOrDefault( e => e.ClassName.Equals( "Material", StringComparison.OrdinalIgnoreCase ) );
	}

	enum TextureRole { None, Color, Normal, Emissive, Opacity, Mask, Roughness, Metallic }

	static readonly string[] ColorVariantWords =
	[
		"red", "green", "blue", "black", "white", "orange", "yellow", "purple", "pink", "cyan", "brown", "grey", "gray", "gold", "silver", "teal", "violet"
	];

	static HashSet<string> ActiveColorVariants( UeMaterialDescription description )
	{
		var active = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kv in description.StaticSwitchOverrides )
		{
			if ( !kv.Value ) continue;
			foreach ( var word in ColorVariantWords )
				if ( kv.Key.Contains( word, StringComparison.OrdinalIgnoreCase ) ) active.Add( word );
		}
		return active;
	}

	static Dictionary<string, string> CollectTextureParameters( Ue4Package basePkg, UeMaterialDescription description, IUe4MaterialContext context )
	{
		var parameters = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var export in basePkg.Exports )
		{
			if ( !export.ClassName.Contains( "TextureSample", StringComparison.OrdinalIgnoreCase ) ) continue;
			var props = basePkg.GetProperties( export );
			var name = props.GetName( "ParameterName" )?.Trim();
			if ( string.IsNullOrEmpty( name ) ) continue;
			if ( props.Find( "Texture" ) is not { Kind: UePropertyKind.ObjectRef } textureProp || textureProp.ObjectRef == 0 ) continue;
			var path = basePkg.ResolveObjectPackagePath( textureProp.ObjectRef );
			if ( string.IsNullOrEmpty( path ) || !path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( IsPlaceholderTexture( context, path ) ) continue;
			if ( context.TryGetAsset( path, out var asset ) && !asset.AssetClass.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) ) continue;
			parameters.TryAdd( name, path );
		}
		foreach ( var kv in description.TextureOverrides )
		{
			if ( !string.IsNullOrEmpty( kv.Value ) && kv.Value.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) && !IsPlaceholderTexture( context, kv.Value ) )
				parameters[kv.Key.Trim()] = kv.Value;
		}
		return parameters;
	}

	static string? SelectByRole( Dictionary<string, string> parameters, TextureRole role, HashSet<string> activeColors, IUe4MaterialContext context )
	{
		string? best = null;
		string? bestKey = null;
		var bestScore = int.MaxValue;
		foreach ( var kv in parameters )
		{
			if ( ClassifyParameter( kv.Key ) != role || IsPlaceholderTexture( context, kv.Value ) ) continue;
			var score = ParameterScore( kv.Key, activeColors );
			if ( score < bestScore || ( score == bestScore && ( bestKey == null || string.CompareOrdinal( kv.Key, bestKey ) < 0 ) ) )
			{
				bestScore = score;
				best = kv.Value;
				bestKey = kv.Key;
			}
		}
		return best;
	}

	static TextureRole ClassifyParameter( string name )
	{
		var lower = name.ToLowerInvariant();
		if ( lower.Contains( "normal" ) ) return TextureRole.Normal;
		if ( lower.Contains( "emissive" ) || lower.Contains( "emission" ) ) return TextureRole.Emissive;
		if ( lower.Contains( "opacity" ) || lower.Contains( "cutout" ) || lower.Contains( "transparency" ) || lower.Contains( "alpha" ) )
			return TextureRole.Opacity;
		if ( lower.Contains( "color mask" ) || lower.Contains( "colour mask" ) || lower.Contains( "tint mask" ) ) return TextureRole.None;
		if ( lower.Contains( "combined" ) || lower.Contains( "arm" ) || lower.Contains( "rma" ) || lower.Contains( "orm" ) || lower.Contains( "mask" ) )
			return TextureRole.Mask;
		if ( lower.Contains( "roughness" ) ) return TextureRole.Roughness;
		if ( lower.Contains( "metallic" ) || lower.Contains( "metalness" ) ) return TextureRole.Metallic;
		if ( lower.Contains( "specular" ) ) return TextureRole.Mask;
		if ( lower.Contains( "diffuse" ) || lower.Contains( "albedo" ) || lower.Contains( "base color" ) || lower.Contains( "basecolor" )
			|| lower.Contains( "base colour" ) || lower.Contains( "basecolour" ) || lower.Contains( "color" ) || lower.Contains( "colour" )
			|| lower == "base" || lower == "texture" || lower == "tex" || lower == "main"
			|| lower.EndsWith( "texture", StringComparison.Ordinal ) || lower.EndsWith( "tex", StringComparison.Ordinal ) )
			return TextureRole.Color;
		return TextureRole.None;
	}

	static int ParameterScore( string name, HashSet<string> activeColors )
	{
		string? variant = null;
		foreach ( var word in ColorVariantWords )
		{
			if ( name.Contains( word, StringComparison.OrdinalIgnoreCase ) ) { variant = word; break; }
		}
		if ( variant == null ) return 1;
		if ( activeColors.Contains( variant ) ) return 0;
		return activeColors.Count == 0 ? 4 : 6;
	}

	static void MergeInstanceOverrides( UeMaterialDescription description, Ue4Package package, UeStruct props )
	{
		if ( props.Find( "TextureParameterValues" ) is { Kind: UePropertyKind.Array, Elements: not null } textures )
		{
			foreach ( var element in textures.Elements )
			{
				if ( element.Struct == null ) continue;
				var name = ParameterName( element.Struct );
				if ( string.IsNullOrEmpty( name ) ) continue;
				var value = element.Struct.Find( "ParameterValue" );
				string? path = value != null && value.ObjectRef != 0 ? package.ResolveObjectPackagePath( value.ObjectRef ) : null;
				if ( value != null && string.IsNullOrEmpty( path ) ) path = null;
				description.TextureOverrides[name] = path;
			}
		}
		if ( props.Find( "VectorParameterValues" ) is { Kind: UePropertyKind.Array, Elements: not null } vectors )
		{
			foreach ( var element in vectors.Elements )
			{
				if ( element.Struct == null ) continue;
				var name = ParameterName( element.Struct );
				if ( string.IsNullOrEmpty( name ) ) continue;
				if ( element.Struct.Find( "ParameterValue" ) is { } value )
					description.VectorOverrides[name] = value.AsLinearColor();
			}
		}
		if ( props.Find( "ScalarParameterValues" ) is { Kind: UePropertyKind.Array, Elements: not null } scalars )
		{
			foreach ( var element in scalars.Elements )
			{
				if ( element.Struct == null ) continue;
				var name = ParameterName( element.Struct );
				if ( string.IsNullOrEmpty( name ) ) continue;
				if ( element.Struct.Find( "ParameterValue" ) is { } value )
					description.ScalarOverrides[name] = value.FloatValue;
			}
		}
		if ( props.Find( "StaticParameters" ) is { Struct: { } staticParameters }
			&& staticParameters.Find( "StaticSwitchParameters" ) is { Kind: UePropertyKind.Array, Elements: not null } switches )
		{
			foreach ( var element in switches.Elements )
			{
				if ( element.Struct == null ) continue;
				var name = ParameterName( element.Struct );
				if ( string.IsNullOrEmpty( name ) ) continue;
				var overridden = element.Struct.Find( "bOverride" );
				if ( overridden != null && !overridden.BoolValue ) continue;
				var value = element.Struct.Find( "Value" );
				if ( value != null ) description.StaticSwitchOverrides[name] = value.BoolValue;
			}
		}
	}

	static string ParameterName( UeStruct parameterValue )
	{
		var parameterInfo = parameterValue.Find( "ParameterInfo" );
		if ( parameterInfo?.Struct != null )
		{
			var name = parameterInfo.Struct.Find( "Name" )?.StringValue;
			if ( !string.IsNullOrEmpty( name ) && !name.Equals( "None", StringComparison.OrdinalIgnoreCase ) ) return name;
		}
		var legacy = parameterValue.Find( "ParameterName" )?.StringValue;
		return string.Equals( legacy, "None", StringComparison.OrdinalIgnoreCase ) ? string.Empty : legacy ?? string.Empty;
	}

	static void ApplyColor( UeMaterialDescription d, EvalValue value )
	{
		if ( value.Kind == EvalKind.Texture )
		{
			d.ColorTexture = value.Texture;
			d.ColorTint = value.Tint;
			return;
		}
		if ( value.Kind == EvalKind.Scalar )
		{
			var s = value.Scalar;
			d.ColorTint = new UeVector4( s, s, s, 1 );
			return;
		}
		if ( value.Kind == EvalKind.Vector )
		{
			d.ColorTint = new UeVector4( value.Vector.X, value.Vector.Y, value.Vector.Z, value.Vector.W );
		}
	}

	static void ApplyNormal( UeMaterialDescription d, EvalValue value )
	{
		if ( value.Kind == EvalKind.Texture ) d.NormalTexture = value.Texture;
	}

	static void ApplyEmissive( UeMaterialDescription d, EvalValue value )
	{
		if ( value.Kind == EvalKind.Texture )
		{
			d.EmissiveTexture = value.Texture;
			d.EmissiveColor = new UeVector4( value.Tint.X, value.Tint.Y, value.Tint.Z, 1 );
			d.EmissiveScale = value.Scale;
		}
		else if ( value.Kind == EvalKind.Scalar )
		{
			d.EmissiveColor = new UeVector4( 1, 1, 1, 1 );
			d.EmissiveScale = value.Scalar;
		}
		else if ( value.Kind == EvalKind.Vector )
		{
			d.EmissiveColor = new UeVector4( value.Vector.X, value.Vector.Y, value.Vector.Z, 1 );
			d.EmissiveScale = 1;
		}
	}

	static void ApplyScalarInput( UeMaterialDescription d, EvalValue value, Action<UeMaterialDescription, float> set, string name )
	{
		if ( value.Kind == EvalKind.Scalar ) set( d, value.Scalar );
		else if ( value.Kind == EvalKind.Vector ) set( d, value.Vector.X );
		else if ( name.Equals( "Roughness", StringComparison.OrdinalIgnoreCase ) ) d.Roughness = -1;
		else if ( name.Equals( "Metallic", StringComparison.OrdinalIgnoreCase ) ) d.Metallic = -1;
	}

	static void ApplyOpacity( UeMaterialDescription d, EvalValue opacity, EvalValue opacityMask )
	{
		var value = opacity.Kind != EvalKind.Unknown ? opacity : opacityMask;
		if ( value.Kind == EvalKind.Texture ) d.OpacityTexture = value.Texture;
		else if ( value.Kind == EvalKind.Scalar )
		{
			// Scalar opacity is represented through alpha test/translation thresholding; the shader uses 1 when no map exists.
		}
	}

	static float? FindScalarOverride( UeMaterialDescription d, params string[] names )
	{
		foreach ( var kv in d.ScalarOverrides )
			if ( ContainsAny( kv.Key, names ) ) return kv.Value;
		return null;
	}

	static float DefaultScalarParameter( Ue4Package package, string name, float fallback )
	{
		foreach ( var export in package.Exports )
		{
			if ( !export.ClassName.Contains( "ScalarParameter", StringComparison.OrdinalIgnoreCase ) ) continue;
			var props = package.GetProperties( export );
			var pname = props.GetName( "ParameterName" );
			if ( !ContainsAny( pname, name, name == "Metallic" ? "Metalness" : name ) ) continue;
			if ( props.Find( "DefaultValue" ) is { } dv ) return dv.FloatValue;
		}
		return fallback;
	}

	static bool ContainsAny( string text, params string[] terms )
	{
		foreach ( var term in terms )
			if ( text.Contains( term, StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	static string Stem( string packagePath )
	{
		var slash = packagePath.LastIndexOf( '/' );
		return slash >= 0 ? packagePath[( slash + 1 )..] : packagePath;
	}

	static bool IsNormal( IUe4MaterialContext context, string packagePath )
	{
		if ( !context.TryGetAsset( packagePath, out var asset ) ) return false;
		var tags = asset.Tags;
		if ( tags.TryGetValue( "CompressionSettings", out var compression ) && compression.Equals( "TC_Normalmap", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( tags.TryGetValue( "LODGroup", out var group ) && group.Contains( "NormalMap", StringComparison.OrdinalIgnoreCase ) ) return true;
		var stem = Stem( packagePath );
		return stem.EndsWith( "_N", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_NM", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_Normal", StringComparison.OrdinalIgnoreCase );
	}

	static bool IsEmissive( string stem ) =>
		stem.EndsWith( "_E", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_EM", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_Emissive", StringComparison.OrdinalIgnoreCase );

	static bool IsOpacity( string stem, UeMaterialDescription d ) =>
		( d.UseAlphaTest || d.UseTranslucent ) && ( stem.EndsWith( "_Alpha", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_Opacity", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_Mask", StringComparison.OrdinalIgnoreCase ) );

	static bool SharesTextureBase( string candidateStem, string referenceStem )
	{
		var a = NormalizeTextureBase( candidateStem );
		var b = NormalizeTextureBase( referenceStem );
		if ( a.Length < 3 || b.Length < 3 ) return false;
		return a.Equals( b, StringComparison.OrdinalIgnoreCase );
	}

	static string NormalizeTextureBase( string stem )
	{
		if ( string.IsNullOrEmpty( stem ) ) return string.Empty;
		var lower = stem.ToLowerInvariant();
		if ( lower.StartsWith( "t_", StringComparison.Ordinal ) ) lower = lower[2..];
		string[] suffixes =
		[
			"_diffuse", "_diff", "_albedo", "_basecolor", "_base_color", "_bc",
			"_color", "_colour", "_normal", "_nm", "_n", "_mask", "_opacity", "_alpha",
			"_roughness", "_rough", "_r", "_metallic", "_metal", "_m", "_arm", "_orm", "_rma",
			"_emissive", "_em", "_e", "_height", "_h", "_a", "_d", "_c", "_inst", "_instance", "_mi"
		];
		var changed = true;
		while ( changed )
		{
			changed = false;
			foreach ( var suffix in suffixes )
			{
				if ( lower.Length > suffix.Length + 2 && lower.EndsWith( suffix, StringComparison.Ordinal ) )
				{
					lower = lower[..^suffix.Length];
					changed = true;
					break;
				}
			}
		}
		return lower;
	}

	static bool TextureHasAlpha( IUe4MaterialContext context, string? packagePath )
	{
		if ( string.IsNullOrEmpty( packagePath ) ) return false;
		if ( !context.TryGetAsset( packagePath, out var asset ) ) return false;
		return asset.Tags.TryGetValue( "HasAlphaChannel", out var value )
			&& ( value.Equals( "True", StringComparison.OrdinalIgnoreCase ) || value == "1" );
	}

	static bool IsMask( string stem ) =>
		stem.EndsWith( "_M", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_ARM", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_ORM", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_RMA", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_Mask", StringComparison.OrdinalIgnoreCase );

	static bool IsPlaceholderTexture( IUe4MaterialContext context, string? packagePath ) =>
		!string.IsNullOrEmpty( packagePath ) && context.IsPlaceholderTexture( packagePath );

	static bool IsHeightTexture( string stem ) =>
		stem.EndsWith( "_height", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_H", StringComparison.OrdinalIgnoreCase )
		|| stem.Contains( "heightmap", StringComparison.OrdinalIgnoreCase );

	static bool IsMaskTexture( IUe4MaterialContext context, string packagePath )
	{
		var stem = Stem( packagePath );
		if ( IsMask( stem ) || stem.EndsWith( "_AO", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_Roughness", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_R", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_Metallic", StringComparison.OrdinalIgnoreCase ) )
			return true;
		return IsCombinedMaskTexture( context, packagePath );
	}

	static bool IsCombinedMaskTexture( IUe4MaterialContext context, string packagePath )
	{
		var stem = Stem( packagePath );
		if ( stem.EndsWith( "_ARM", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_ORM", StringComparison.OrdinalIgnoreCase )
			|| stem.EndsWith( "_RMA", StringComparison.OrdinalIgnoreCase ) )
			return true;
		if ( stem.EndsWith( "_C", StringComparison.OrdinalIgnoreCase )
			&& context.TryGetAsset( packagePath, out var asset )
			&& asset.Tags.TryGetValue( "SRGB", out var srgb ) && srgb.Equals( "False", StringComparison.OrdinalIgnoreCase ) )
			return true;
		return false;
	}

	static bool IsSeparateRoughnessTexture( string stem ) =>
		stem.EndsWith( "_R", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_Roughness", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_roughness", StringComparison.OrdinalIgnoreCase );

	static bool IsSeparateMetallicTexture( string stem ) =>
		stem.EndsWith( "_M", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_Metallic", StringComparison.OrdinalIgnoreCase )
		|| stem.EndsWith( "_metalness", StringComparison.OrdinalIgnoreCase );

	static UeVector4? NamedColor( string stem )
	{
		var lower = stem.ToLowerInvariant();
		if ( lower.Contains( "white" ) ) return new UeVector4( 1f, 1f, 1f, 1f );
		if ( lower.Contains( "black" ) ) return new UeVector4( 0.03f, 0.03f, 0.03f, 1f );
		if ( lower.Contains( "blue" ) ) return new UeVector4( 0.08f, 0.25f, 0.78f, 1f );
		if ( lower.Contains( "green" ) ) return new UeVector4( 0.1f, 0.55f, 0.12f, 1f );
		if ( lower.Contains( "orange" ) ) return new UeVector4( 0.8f, 0.3f, 0.06f, 1f );
		if ( lower.Contains( "yellow" ) ) return new UeVector4( 0.9f, 0.75f, 0.08f, 1f );
		if ( lower.Contains( "purple" ) || lower.Contains( "violet" ) ) return new UeVector4( 0.35f, 0.12f, 0.65f, 1f );
		if ( lower.Contains( "pink" ) ) return new UeVector4( 0.9f, 0.3f, 0.55f, 1f );
		if ( lower.Contains( "teal" ) || lower.Contains( "cyan" ) ) return new UeVector4( 0.08f, 0.55f, 0.55f, 1f );
		if ( lower.Contains( "brown" ) ) return new UeVector4( 0.35f, 0.18f, 0.08f, 1f );
		if ( lower.Contains( "grey" ) || lower.Contains( "gray" ) ) return new UeVector4( 0.4f, 0.4f, 0.4f, 1f );
		if ( lower.Contains( "red" ) ) return new UeVector4( 0.75f, 0.08f, 0.08f, 1f );
		return null;
	}

	static int Rank( string packagePath, string materialStem )
	{
		var stem = Stem( packagePath );
		if ( stem.Equals( materialStem, StringComparison.OrdinalIgnoreCase ) ) return 0;
		if ( stem.StartsWith( materialStem + "_", StringComparison.OrdinalIgnoreCase ) ) return 1;
		return 2;
	}

	static int ColorSuffixRank( string stem )
	{
		string[] order = [ "_A", "_D", "_Diffuse", "_Albedo", "_BC", "_Color", "_C" ];
		for ( var i = 0; i < order.Length; i++ )
			if ( stem.EndsWith( order[i], StringComparison.OrdinalIgnoreCase ) ) return i;
		return order.Length;
	}

	static string GetString( UeStruct props, string name, string fallback ) =>
		props.Find( name ) is { } p && !string.IsNullOrEmpty( p.StringValue ) && !p.StringValue.Equals( "None", StringComparison.OrdinalIgnoreCase ) ? p.StringValue : fallback;

	enum EvalKind { Unknown, Scalar, Vector, Texture }

	struct EvalValue
	{
		public EvalKind Kind;
		public float Scalar;
		public UeVector4 Vector;
		public string? Texture;
		public int Channel;
		public float Scale;
		public UeVector4 Tint;
		public bool Invert;

		public static EvalValue Unknown => new() { Kind = EvalKind.Unknown };
		public static EvalValue FromScalar( float s ) => new() { Kind = EvalKind.Scalar, Scalar = s, Tint = new UeVector4( 1, 1, 1, 1 ), Scale = 1 };
		public static EvalValue FromVector( UeVector4 v ) => new() { Kind = EvalKind.Vector, Vector = v, Tint = new UeVector4( 1, 1, 1, 1 ), Scale = 1 };
		public static EvalValue FromTexture( string texture, int channel = 0 ) => new() { Kind = EvalKind.Texture, Texture = texture, Channel = channel, Tint = new UeVector4( 1, 1, 1, 1 ), Scale = 1 };
	}

	struct InputRef
	{
		public string ExpressionName;
		public int OutputIndex;
		public bool IsValid => !string.IsNullOrEmpty( ExpressionName ) && !ExpressionName.Equals( "None", StringComparison.OrdinalIgnoreCase );
	}

	sealed class MaterialGraph
	{
		readonly Ue4Package _package;
		readonly UeMaterialDescription _description;
		readonly IUe4MaterialContext _context;
		readonly Dictionary<(int, int), EvalValue> _memo = [];
		readonly HashSet<(int, int)> _visiting = [];
		readonly Dictionary<string, string?> _textureOverrides;
		readonly Dictionary<string, UeVector4> _vectorOverrides;
		readonly Dictionary<string, float> _scalarOverrides;
		readonly Dictionary<string, bool> _staticSwitchOverrides;

		public MaterialGraph( Ue4Package package, UeMaterialDescription description, IUe4MaterialContext context )
		{
			_package = package;
			_description = description;
			_context = context;
			_textureOverrides = description.TextureOverrides;
			_vectorOverrides = description.VectorOverrides;
			_scalarOverrides = description.ScalarOverrides;
			_staticSwitchOverrides = description.StaticSwitchOverrides;
		}

		public EvalValue EvaluateInput( UeStruct props, string inputName )
		{
			if ( props.Find( inputName ) is not { } prop ) return EvalValue.Unknown;
			if ( !TryReadInput( prop, _package, out var input ) ) return EvalValue.Unknown;
			if ( !input.IsValid ) return EvalValue.Unknown;
			return EvaluateNamed( input.ExpressionName, input.OutputIndex, 0 );
		}

		EvalValue EvaluateNamed( string expressionName, int outputIndex, int depth )
		{
			if ( depth > 64 ) return EvalValue.Unknown;
			var export = _package.FindExport( expressionName );
			if ( export == null ) return EvalValue.Unknown;
			var key = (export.Index, outputIndex);
			if ( _memo.TryGetValue( key, out var cached ) ) return cached;
			if ( !_visiting.Add( key ) ) return EvalValue.Unknown;
			EvalValue result;
			try
			{
				result = EvaluateExport( export, outputIndex, depth + 1 );
			}
			finally
			{
				_visiting.Remove( key );
			}
			_memo[key] = result;
			return result;
		}

		EvalValue EvaluateExport( UeExport export, int outputIndex, int depth )
		{
			var props = _package.GetProperties( export );
			var className = export.ClassName;
			if ( className.Contains( "TextureSample", StringComparison.OrdinalIgnoreCase ) )
			{
				var texture = ResolveTexture( props );
				if ( texture == null ) return EvalValue.Unknown;
				return EvalValue.FromTexture( texture, ChannelFromOutput( outputIndex ) );
			}
			if ( className.Contains( "TextureObject", StringComparison.OrdinalIgnoreCase ) )
			{
				var texture = ResolveTexture( props );
				return texture != null ? EvalValue.FromTexture( texture ) : EvalValue.Unknown;
			}
			if ( className.Contains( "ScalarParameter", StringComparison.OrdinalIgnoreCase ) )
			{
				var name = props.GetName( "ParameterName" );
				if ( !string.IsNullOrEmpty( name ) && _scalarOverrides.TryGetValue( name, out var ov ) ) return EvalValue.FromScalar( ov );
				return EvalValue.FromScalar( props.Find( "DefaultValue" )?.FloatValue ?? 0f );
			}
			if ( className.Contains( "VectorParameter", StringComparison.OrdinalIgnoreCase ) )
			{
				var name = props.GetName( "ParameterName" );
				if ( !string.IsNullOrEmpty( name ) && _vectorOverrides.TryGetValue( name, out var ov ) ) return EvalValue.FromVector( ov );
				return EvalValue.FromVector( props.Find( "DefaultValue" )?.AsLinearColor() ?? new UeVector4( 0, 0, 0, 0 ) );
			}
			if ( className.Contains( "Constant4Vector", StringComparison.OrdinalIgnoreCase ) || className.EndsWith( "Constant4Vector", StringComparison.OrdinalIgnoreCase ) )
				return EvalValue.FromVector( new UeVector4( GetConst( props, "R", 1 ), GetConst( props, "G", 1 ), GetConst( props, "B", 1 ), GetConst( props, "A", 1 ) ) );
			if ( className.Contains( "Constant3Vector", StringComparison.OrdinalIgnoreCase ) )
				return EvalValue.FromVector( new UeVector4( GetConst( props, "R", 1 ), GetConst( props, "G", 1 ), GetConst( props, "B", 1 ), 1 ) );
			if ( className.Contains( "Constant2Vector", StringComparison.OrdinalIgnoreCase ) )
				return EvalValue.FromVector( new UeVector4( GetConst( props, "R", 1 ), GetConst( props, "G", 1 ), 0, 1 ) );
			if ( className.EndsWith( "Constant", StringComparison.OrdinalIgnoreCase ) || className.Contains( "MaterialExpressionConstant", StringComparison.OrdinalIgnoreCase ) )
				return EvalValue.FromScalar( GetConst( props, "R", 1 ) );

			if ( className.Contains( "Multiply", StringComparison.OrdinalIgnoreCase ) )
				return Multiply( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ) );
			if ( className.Contains( "LinearInterpolate", StringComparison.OrdinalIgnoreCase ) )
				return Lerp( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ), EvalInput( props, "Alpha", depth ) );
			if ( className.Contains( "Add", StringComparison.OrdinalIgnoreCase ) )
				return Arithmetic( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ), ( a, b ) => a + b );
			if ( className.Contains( "Subtract", StringComparison.OrdinalIgnoreCase ) )
				return Arithmetic( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ), ( a, b ) => a - b );
			if ( className.Contains( "Divide", StringComparison.OrdinalIgnoreCase ) )
				return Arithmetic( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ), ( a, b ) => MathF.Abs( b ) < 1e-12f ? 0 : a / b );
			if ( className.Contains( "OneMinus", StringComparison.OrdinalIgnoreCase ) )
				return OneMinus( EvalInput( props, "Input", depth ) is { Kind: not EvalKind.Unknown } v ? v : EvalInput( props, "A", depth ) );
			if ( className.Contains( "Saturate", StringComparison.OrdinalIgnoreCase ) )
				return Unary( EvalInput( props, "Input", depth ), v => Math.Clamp( v, 0, 1 ) );
			if ( className.Contains( "Power", StringComparison.OrdinalIgnoreCase ) )
			{
				var a = EvalInput( props, "Base", depth );
				if ( a.Kind == EvalKind.Unknown ) a = EvalInput( props, "A", depth );
				var b = EvalInput( props, "Exponent", depth );
				if ( b.Kind == EvalKind.Unknown ) b = EvalInput( props, "B", depth );
				return Arithmetic( a, b, MathF.Pow );
			}
			if ( className.Contains( "Clamp", StringComparison.OrdinalIgnoreCase ) )
			{
				var v = EvalInput( props, "Input", depth );
				var min = EvalInput( props, "Min", depth );
				var max = EvalInput( props, "Max", depth );
				var lo = min.Kind == EvalKind.Scalar ? min.Scalar : 0;
				var hi = max.Kind == EvalKind.Scalar ? max.Scalar : 1;
				return Unary( v, x => Math.Clamp( x, lo, hi ) );
			}
			if ( className.Contains( "AppendVector", StringComparison.OrdinalIgnoreCase ) )
				return Append( EvalInput( props, "A", depth ), EvalInput( props, "B", depth ) );
			if ( className.Contains( "ComponentMask", StringComparison.OrdinalIgnoreCase ) )
				return ComponentMask( EvalInput( props, "Input", depth ), props );
			if ( className.Contains( "StaticSwitch", StringComparison.OrdinalIgnoreCase ) )
			{
				var value = false;
				var name = props.GetName( "ParameterName" );
				if ( !string.IsNullOrEmpty( name ) && _staticSwitchOverrides.TryGetValue( name, out var overridden ) ) value = overridden;
				else if ( props.Find( "DefaultValue" ) is { } defaultValue ) value = defaultValue.BoolValue;
				else if ( props.Find( "Value" ) is { } valueProp ) value = valueProp.BoolValue;
				return EvalInput( props, value ? "A" : "B", depth );
			}
			if ( className.Contains( "Switch", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( props.Find( "Default" ) is { } def && TryReadInput( def, _package, out var input ) && input.IsValid )
					return EvaluateNamed( input.ExpressionName, input.OutputIndex, depth );
				foreach ( var prop in props.Properties )
				{
					if ( !prop.Name.Equals( "Inputs", StringComparison.OrdinalIgnoreCase ) ) continue;
					if ( TryReadInput( prop, _package, out input ) && input.IsValid )
						return EvaluateNamed( input.ExpressionName, input.OutputIndex, depth );
				}
				return EvalValue.Unknown;
			}
			return EvalValue.Unknown;
		}

		EvalValue EvalInput( UeStruct props, string name, int depth )
		{
			var prop = props.Find( name );
			if ( prop == null ) return EvalValue.Unknown;
			if ( !TryReadInput( prop, _package, out var input ) || !input.IsValid ) return EvalValue.Unknown;
			return EvaluateNamed( input.ExpressionName, input.OutputIndex, depth );
		}

		string? ResolveTexture( UeStruct props )
		{
			var param = props.GetName( "ParameterName" );
			if ( !string.IsNullOrEmpty( param ) && _textureOverrides.TryGetValue( param, out var overrideTexture ) )
				return overrideTexture;
			var textureProp = props.Find( "Texture" );
			if ( textureProp == null ) return null;
			if ( textureProp.Kind == UePropertyKind.ObjectRef )
			{
				var path = _package.ResolveObjectPackagePath( textureProp.ObjectRef );
				if ( !string.IsNullOrEmpty( path ) && path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return path;
			}
			return null;
		}

		static int ChannelFromOutput( int outputIndex ) => outputIndex switch { 1 => 1, 2 => 2, 3 => 3, 4 => 4, 5 => 5, _ => 0 };

		static float GetConst( UeStruct props, string name, float fallback ) => props.Find( name ) is { } p ? p.FloatValue : fallback;

		static EvalValue Multiply( EvalValue a, EvalValue b )
		{
			if ( a.Kind == EvalKind.Unknown || b.Kind == EvalKind.Unknown ) return EvalValue.Unknown;
			if ( a.Kind == EvalKind.Texture && b.Kind == EvalKind.Texture ) return EvalValue.Unknown;
			if ( a.Kind == EvalKind.Texture ) return ScaleTexture( a, b );
			if ( b.Kind == EvalKind.Texture ) return ScaleTexture( b, a );
			if ( a.Kind == EvalKind.Scalar && b.Kind == EvalKind.Scalar ) return EvalValue.FromScalar( a.Scalar * b.Scalar );
			var av = a.Kind == EvalKind.Scalar ? new UeVector4( a.Scalar, a.Scalar, a.Scalar, 1 ) : a.Vector;
			var bv = b.Kind == EvalKind.Scalar ? new UeVector4( b.Scalar, b.Scalar, b.Scalar, 1 ) : b.Vector;
			return EvalValue.FromVector( new UeVector4( av.X * bv.X, av.Y * bv.Y, av.Z * bv.Z, av.W * bv.W ) );
		}

		static EvalValue ScaleTexture( EvalValue texture, EvalValue factor )
		{
			var result = texture;
			if ( factor.Kind == EvalKind.Scalar )
			{
				result.Scale *= factor.Scalar;
			}
			else if ( factor.Kind == EvalKind.Vector )
			{
				result.Tint = new UeVector4( result.Tint.X * factor.Vector.X, result.Tint.Y * factor.Vector.Y, result.Tint.Z * factor.Vector.Z, result.Tint.W * factor.Vector.W );
			}
			else return EvalValue.Unknown;
			return result;
		}

		static EvalValue OneMinus( EvalValue v )
		{
			if ( v.Kind == EvalKind.Unknown ) return v;
			if ( v.Kind == EvalKind.Texture ) { v.Invert = !v.Invert; return v; }
			if ( v.Kind == EvalKind.Scalar ) return EvalValue.FromScalar( 1 - v.Scalar );
			return EvalValue.FromVector( new UeVector4( 1 - v.Vector.X, 1 - v.Vector.Y, 1 - v.Vector.Z, 1 - v.Vector.W ) );
		}

		static EvalValue Unary( EvalValue v, Func<float, float> f )
		{
			if ( v.Kind == EvalKind.Scalar ) return EvalValue.FromScalar( f( v.Scalar ) );
			if ( v.Kind == EvalKind.Vector ) return EvalValue.FromVector( new UeVector4( f( v.Vector.X ), f( v.Vector.Y ), f( v.Vector.Z ), f( v.Vector.W ) ) );
			return EvalValue.Unknown;
		}

		static EvalValue Arithmetic( EvalValue a, EvalValue b, Func<float, float, float> f )
		{
			if ( a.Kind == EvalKind.Scalar && b.Kind == EvalKind.Scalar ) return EvalValue.FromScalar( f( a.Scalar, b.Scalar ) );
			if ( ( a.Kind is EvalKind.Scalar or EvalKind.Vector ) && ( b.Kind is EvalKind.Scalar or EvalKind.Vector ) )
			{
				var av = a.Kind == EvalKind.Scalar ? new UeVector4( a.Scalar, a.Scalar, a.Scalar, a.Scalar ) : a.Vector;
				var bv = b.Kind == EvalKind.Scalar ? new UeVector4( b.Scalar, b.Scalar, b.Scalar, b.Scalar ) : b.Vector;
				return EvalValue.FromVector( new UeVector4( f( av.X, bv.X ), f( av.Y, bv.Y ), f( av.Z, bv.Z ), f( av.W, bv.W ) ) );
			}
			return EvalValue.Unknown;
		}

		static EvalValue Lerp( EvalValue a, EvalValue b, EvalValue alpha )
		{
			if ( alpha.Kind != EvalKind.Scalar ) return EvalValue.Unknown;
			var t = alpha.Scalar;
			if ( a.Kind == EvalKind.Scalar && b.Kind == EvalKind.Scalar ) return EvalValue.FromScalar( a.Scalar + ( b.Scalar - a.Scalar ) * t );
			if ( ( a.Kind is EvalKind.Scalar or EvalKind.Vector ) && ( b.Kind is EvalKind.Scalar or EvalKind.Vector ) )
			{
				var av = a.Kind == EvalKind.Scalar ? new UeVector4( a.Scalar, a.Scalar, a.Scalar, 1 ) : a.Vector;
				var bv = b.Kind == EvalKind.Scalar ? new UeVector4( b.Scalar, b.Scalar, b.Scalar, 1 ) : b.Vector;
				return EvalValue.FromVector( new UeVector4( av.X + ( bv.X - av.X ) * t, av.Y + ( bv.Y - av.Y ) * t, av.Z + ( bv.Z - av.Z ) * t, av.W + ( bv.W - av.W ) * t ) );
			}
			return EvalValue.Unknown;
		}

		static EvalValue Append( EvalValue a, EvalValue b )
		{
			if ( a.Kind is not ( EvalKind.Scalar or EvalKind.Vector ) || b.Kind is not ( EvalKind.Scalar or EvalKind.Vector ) ) return EvalValue.Unknown;
			if ( a.Kind == EvalKind.Scalar && b.Kind == EvalKind.Scalar ) return EvalValue.FromVector( new UeVector4( a.Scalar, b.Scalar, 0, 1 ) );
			if ( a.Kind == EvalKind.Vector && b.Kind == EvalKind.Scalar ) return EvalValue.FromVector( new UeVector4( a.Vector.X, a.Vector.Y, b.Scalar, 1 ) );
			if ( a.Kind == EvalKind.Scalar && b.Kind == EvalKind.Vector ) return EvalValue.FromVector( new UeVector4( a.Scalar, b.Vector.X, b.Vector.Y, 1 ) );
			return EvalValue.FromVector( new UeVector4( a.Vector.X, b.Vector.X, b.Vector.Y, 1 ) );
		}

		static EvalValue ComponentMask( EvalValue v, UeStruct props )
		{
			var maskR = props.Find( "R" )?.BoolValue ?? false;
			var maskG = props.Find( "G" )?.BoolValue ?? false;
			var maskB = props.Find( "B" )?.BoolValue ?? false;
			var maskA = props.Find( "A" )?.BoolValue ?? false;
			if ( !maskR && !maskG && !maskB && !maskA ) { maskR = true; maskG = true; }
			if ( v.Kind == EvalKind.Texture )
			{
				if ( maskA && !maskR && !maskG && !maskB ) v.Channel = 4;
				else if ( maskR && !maskG && !maskB && !maskA ) v.Channel = 1;
				else if ( maskG && !maskR && !maskB && !maskA ) v.Channel = 2;
				else if ( maskB && !maskR && !maskG && !maskA ) v.Channel = 3;
				return v;
			}
			if ( v.Kind == EvalKind.Scalar ) return v;
			if ( v.Kind == EvalKind.Vector )
			{
				return EvalValue.FromVector( new UeVector4(
					maskR ? v.Vector.X : 0,
					maskG ? v.Vector.Y : 0,
					maskB ? v.Vector.Z : 0,
					maskA ? v.Vector.W : 1 ) );
			}
			return EvalValue.Unknown;
		}
	}

	static bool TryReadInput( UeProperty prop, Ue4Package package, out InputRef input )
	{
		input = default;
		var raw = prop.Raw;
		if ( raw == null || raw.Length < 40 ) return false;
		input.OutputIndex = BitConverter.ToInt32( raw, 0 );
		var nameIndex = BitConverter.ToInt32( raw, 32 );
		var nameNumber = BitConverter.ToInt32( raw, 36 );
		if ( nameIndex < 0 || nameIndex >= package.Names.Length ) return false;
		var text = package.Names[nameIndex];
		input.ExpressionName = nameNumber == 0 ? text : $"{text}_{nameNumber - 1}";
		return true;
	}
}
