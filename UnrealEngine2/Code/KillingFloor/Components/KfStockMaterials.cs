using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Temporary workaround: on the s&amp;box 26.12.05 staging build the shared UE2 shaders (<c>shaders/ue2/*</c>) render
/// washed-out white. On spawn this swaps every material slot that uses them for a copy of s&amp;box's stock
/// <c>materials/dev/primary_white.vmat</c> with the same colour texture, keeping alpha test, translucency and two-sidedness.
/// It loses UE2-only effects such as environment reflections and scrolling layers.
/// Turn it off with <c>killingfloor_stock_materials 0</c> once the UE2 shaders render correctly, then remove it.
/// </summary>
[Title( "Killing Floor Stock Materials" )]
[Category( "Killing Floor" )]
[Icon( "texture" )]
public sealed class KfStockMaterials : Component
{
	const string Variable = "killingfloor_stock_materials";

	[ConVar( Variable, Help = "Draw Killing Floor models with s&box's stock material instead of the UE2 shaders (workaround for washed-out UE2 shading)." )]
	public static bool Enabled { get; set; } = true;

	static readonly System.Collections.Concurrent.ConcurrentDictionary<Material, Material> Cache = new();

	/// <summary>
	/// Material slots whose UE2 material is mostly an environment reflection, such as a scope lens. The stock copy can't
	/// keep the reflection, so it is made glossy instead and reflects the scene, rather than showing flat grey.
	/// </summary>
	[Property] public List<int> GlossySlots { get; set; } = new();

	protected override void OnStart()
	{
		if ( !Enabled || Application.IsDedicatedServer ) return;
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
			Apply( renderer, GlossySlots );
	}

	/// <summary>Replaces this renderer's UE2-shaded slots, honouring any overrides it already has (such as hidden arms).</summary>
	public static void Apply( ModelRenderer renderer, ICollection<int> glossySlots = null )
	{
		if ( renderer?.Model is not { } model ) return;
		var defaults = model.Materials;
		for ( int i = 0; i < defaults.Length; i++ )
		{
			var current = renderer.Materials.GetOverride( i ) ?? defaults[i];
			bool glossy = glossySlots?.Contains( i ) == true;
			if ( (glossy ? Glossy( current ) : Convert( current )) is { } stock ) renderer.Materials.SetOverride( i, stock );
		}
	}

	static readonly System.Collections.Concurrent.ConcurrentDictionary<Material, Material> GlossyCache = new();
	static Texture _glossNormal, _matteNormal;

	/// <summary>
	/// A flat 1×1 normal map with roughness 1 in its blue channel (the standard shader reads roughness from there).
	/// The stock material's own default is roughness 0.5, a plastic sheen that made Zed skin and clothes look wet; KF's
	/// materials have no specular at all unless they add a reflection, so stock copies are made fully rough.
	/// </summary>
	static Texture MatteNormal => _matteNormal ??= new Texture2DBuilder().WithName( "killingfloor/matte_normal" ).WithSize( 1, 1 )
		.WithFormat( ImageFormat.RGBA8888 ).WithData( new byte[] { 128, 128, 255, 255 } ).WithStaticUsage().Finish();

	/// <summary>
	/// The stock copy of <paramref name="source"/>, made smooth and metallic so it reflects its surroundings. The
	/// standard shader reads roughness from the normal map's blue channel, so this uses a flat 1×1 normal map
	/// (128, 128) with low roughness.
	/// </summary>
	internal static Material Glossy( Material source )
	{
		// Model materials are already stock copies (GameMount.ModelMaterial); skins from the weapon class are not.
		var stock = Convert( source ) ?? (IsStock( source ) ? source : null);
		if ( stock is null ) return null;
		return GlossyCache.GetOrAdd( source, _ =>
		{
			_glossNormal ??= new Texture2DBuilder().WithName( "killingfloor/gloss_normal" ).WithSize( 1, 1 ).WithFormat( ImageFormat.RGBA8888 )
				.WithData( new byte[] { 128, 128, 20, 255 } ).WithStaticUsage().Finish();
			var glossy = stock.CreateCopy( $"{source.ResourcePath}.glossy" );
			glossy.Set( "g_tNormal", _glossNormal );
			glossy.Set( "g_flMetalness", 0.8f );
			return glossy;
		} );
	}

	/// <summary>The suffix stock copies are registered under: <c>x.vmat</c>'s copy loads as <c>x.stock.vmat</c>.</summary>
	internal const string Suffix = ".stock";

	/// <summary>
	/// A stock copy's name: the path the mount registers it at (<see cref="Base.GameMount.ModelMaterialSuffix"/>), so a
	/// prefab that saves it (class skins) loads it again rather than losing the skin.
	/// </summary>
	static string StockPath( string path ) => path.EndsWith( ".vmat", System.StringComparison.OrdinalIgnoreCase ) ? path[..^5] + Suffix + ".vmat" : path + Suffix;

	static bool IsStock( Material material ) => material?.ResourcePath?.EndsWith( Suffix + ".vmat", System.StringComparison.OrdinalIgnoreCase ) == true;

	/// <summary>A fully rough copy of one of this mount's stock-shaded materials (see <see cref="MatteNormal"/>).</summary>
	static Material Matte( Material source )
	{
		if ( source.ResourcePath?.StartsWith( "mount://killingfloor/", System.StringComparison.OrdinalIgnoreCase ) != true || IsStock( source ) ) return null;
		return Cache.GetOrAdd( source, _ =>
		{
			var matte = source.CreateCopy( StockPath( source.ResourcePath ) );
			matte.Set( "g_tNormal", MatteNormal );
			matte.Set( "g_flMetalness", 0f );
			return matte;
		} );
	}

	/// <summary>The stock copy of a UE2-shaded material, or null when it needs none (or the workaround is off).</summary>
	internal static Material Convert( Material source )
	{
		if ( !Enabled || source is null ) return null;
		// Plain textures are already on the stock shader, at its default plastic sheen: make them matte too, or a
		// gun's side facing the light (the spawn-menu icons) washes out pale.
		if ( source.ShaderName == "shaders/standard.shader" ) return Matte( source );
		if ( source.ShaderName?.StartsWith( "shaders/ue2/" ) != true ) return null;
		// The stock material is opaque or alpha blended only. Additive, modulated, darkening and invisible UE2 blends
		// (F_UE2_BLEND 1, 3-7: the Zed guns' energy, the flare revolver's flame, reflex sights) stay on the UE2 shader;
		// a stock copy would draw their black background as a solid shape.
		if ( source.GetFeature( "F_UE2_BLEND" ) is 1 or (>= 3 and <= 7) ) return null;
		if ( Cache.TryGetValue( source, out var cached ) ) return cached;
		Material stock = null;
		if ( source.GetTexture( "g_tColor" ) is { IsError: false } color && Material.Load( "materials/dev/primary_white.vmat" ) is { } white )
		{
			stock = white.CreateCopy( StockPath( source.ResourcePath ) );
			stock.Set( "g_tNormal", MatteNormal );
			stock.Set( "g_flMetalness", 0f );
			// A separate opacity texture (F_UE2_OPACITY) is how KF draws its sights: the diffuse is a panning
			// reflection, and the opacity is the reticle in its own colour (Aimpoint_sight_shdr: reflex_add +
			// AimPoint_sight). The stock material has one texture, and the diffuse alone covers the lens in grey
			// fuzz, so draw the reticle texture itself, glowing as KF's SelfIllumination does.
			bool reticle = source.GetFeature( "F_UE2_OPACITY" ) != 0 && source.GetTexture( "g_tOpacity" ) is { IsError: false };
			stock.Set( "g_tColor", reticle ? source.GetTexture( "g_tOpacity" ) : color );
			if ( reticle )
			{
				stock.SetFeature( "F_SELF_ILLUM", 1 );
				stock.Set( "g_tSelfIllumMask", Texture.White );
			}
			bool translucent = reticle || source.GetFeature( "F_TRANSLUCENT" ) != 0;
			bool masked = !translucent && source.GetVector4( "g_flAlphaRef" ).x > 0;
			stock.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
			stock.SetFeature( "F_ALPHA_TEST", masked ? 1 : 0 );
			stock.SetFeature( "F_RENDER_BACKFACES", source.GetFeature( "F_RENDER_BACKFACES" ) );
		}
		Cache[source] = stock;
		return stock;
	}
}
