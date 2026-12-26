using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What the game's materials sound like when something hits them.</summary>
internal sealed class SurfaceSounds
{
	const string Prefix = "Sound:";

	/// <summary>The game's materials for the words in the names of surfaces.</summary>
	static readonly (string Surface, string Material)[] Materials =
	[
		("flesh", "FLESH"), ("metal", "METAL"), ("wood", "WOOD"), ("cardboard", "WOOD"), ("glass", "GLASS"), ("water", "FLUID"),
		("dirt", "DIRT"), ("grass", "DIRT"), ("sand", "DIRT"), ("snow", "SNOW"), ("ice", "ICE"), ("fabric", "TEXTILE"),
		("concrete", "STONE"), ("stone", "STONE"), ("rock", "STONE"), ("ceramic", "STONE"), ("brick", "BRICK"), ("tile", "STONE")
	];

	readonly Dictionary<string, WarframeSound[]> _sounds = [];
	/// <summary>These play on every material, together with its own.</summary>
	readonly WarframeSound[] _always = [];

	/// <param name="effect">The entry in Packages.bin. Without one there are no sounds.</param>
	public SurfaceSounds( PackagesBin packages, SoundLibrary library, string effect )
	{
		if ( effect is null || !packages.Contains( effect ) ) return;
		foreach ( var path in packages.Lineage( effect ) )
		{
			var properties = PropertyNode.Parse( packages.ReadText( path ) );
			foreach ( var node in properties.Children.Where( x => x.Name?.StartsWith( Prefix, System.StringComparison.Ordinal ) == true ) ) _sounds.TryAdd( node.Name[Prefix.Length..], Sounds( node ) );
			if ( _always.Length == 0 && properties["AllSurfacesSounds"] is { } always ) _always = Sounds( always );

			WarframeSound[] Sounds( PropertyNode list ) => list.Children.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => library.Find( PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), x.Value ) ) ).Where( x => x is not null ).ToArray();
		}
	}

	/// <param name="material">Such as METAL. Null is an unknown one.</param>
	public IEnumerable<WarframeSound> For( string material ) => _always.Concat( _sounds.GetValueOrDefault( material ?? "DEFAULT" ) ?? _sounds.GetValueOrDefault( "DEFAULT", [] ) );

	/// <summary>The game's material for a surface, or null when none is like it.</summary>
	public static string MaterialOf( Surface surface )
	{
		for ( ; surface is not null; surface = surface.GetBaseSurface() )
		{
			var name = surface.ResourceName ?? "";
			foreach ( var (word, material) in Materials )
				if ( name.Contains( word, System.StringComparison.OrdinalIgnoreCase ) ) return material;
			if ( surface == surface.GetBaseSurface() ) break;
		}
		return null;
	}
}
