using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a model with something on top, such as snow.
/// </summary>
/// <param name="entry">The model's NIF.</param>
/// <param name="projection">What's on top.</param>
public sealed class SkyrimProjectedLoader( ArchiveEntry entry, SkyrimProjection projection ) : ModelLoader( entry )
{
	protected override SurfaceMaterial Customize( SurfaceMaterial surface ) =>
		surface is SkyrimMaterial { IsEffect: false, IsWater: false, Refracts: false, Tint: not SkyrimTint.Hair } material && IsCoverable( material )
			? material with { Projection = projection }
			: surface;

	/// <summary>Covers hide what's underneath, so the game only has them on what it's drawn all of.</summary>
	bool IsCoverable( SkyrimMaterial surface ) => projection.Cover is null || surface is { IsSolid: true, AlphaTest: false, IsDecal: false };

	/// <summary>It's also how much of it can be covered, which makes no other difference to what's solid.</summary>
	protected override bool UsesVertexAlpha( SurfaceMaterial surface ) =>
		base.UsesVertexAlpha( surface ) || surface is SkyrimMaterial { Projection: not null, IsSolid: true, AlphaTest: false, IsTree: false };

	/// <summary>The path of the model.</summary>
	/// <param name="path">The path of its NIF.</param>
	/// <param name="name">The name of what's on top.</param>
	public static string ModelPath( string path, string name ) => $"projected/{name}/{path}";
}
