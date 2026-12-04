namespace Diesel;

/// <summary>Explicit translation of authored Diesel material identities, never filename inference.</summary>
static class SurfaceMapping
{
	public static string Resolve( string name ) => name?.Trim().ToLowerInvariant() switch
	{
		"wood" or "hardwood" or "balsa" or "bamboo" or "oak" or "ebony" or "cork" => "wood",
		"metal" or "steel" or "iron" or "titanium" or "aluminium" or "aluminium_alloy"
			or "gold" or "silver" or "lead" or "stainless" => "metal",
		"sheet_metal" or "metal_chassis" or "metal_hollow" or "delta metal" => "metal.sheet",
		"glass" or "glass_window" or "glass_breakable" or "glass_unbreakable" or "glass_broken" => "glass",
		"cloth" or "cloth_stuffed" => "fabric",
		"plastic" or "computer" => "plastic",
		"paper" or "cardboard" => "cardboard",
		"rubber" => "rubber",
		"ceramic" or "marble" or "clay" => "ceramic",
		"flesh" or "human" => "flesh",
		"foliage" or "bush" => "grass",
		"earth" or "mud" or "sand" or "gravel" => "dirt",
		"water" or "water_puddle" or "saltwater" => "water",
		_ => "default" // Includes concrete/stone and unspecified/unknown authored responses.
	};
}
