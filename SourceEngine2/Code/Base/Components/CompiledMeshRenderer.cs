using Sandbox;

namespace SourceEngine2.Base;

/// <summary>
/// A compiled draw with authored lightmap coordinates that needs its own place in the render order.
/// </summary>
[Hide]
sealed class CompiledMeshRenderer : ModelRenderer
{
	[Property] public int? OverlayOrder { get; set; }
	[Property] public bool Lightmapped { get; set; }

	protected override bool UsesAuthoredLightmapUVs => Lightmapped;

	protected override void UpdateObject()
	{
		base.UpdateObject();
		if ( OverlayOrder is { } order ) Attributes.Set( "RenderOrder", order );
	}
}
