using Sandbox;

namespace GoldSrc.Maps;

[Title( "GoldSrc Brush Appearance" )]
[Category( "GoldSrc" )]
public sealed class BrushAppearance : Component
{
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( ChangeFrame ) )] public int Frame { get; set; }

	void ChangeFrame( int previous, int frame )
	{
		var renderer = GetComponent<ModelRenderer>();
		if ( renderer.IsValid() && renderer.Model is { MaterialGroupCount: >= 2 } )
			renderer.MaterialGroup = frame == 0 ? "Normal" : "Alternate";
	}

	[Property] public float ConveyorSpeed { get; set; }
}
