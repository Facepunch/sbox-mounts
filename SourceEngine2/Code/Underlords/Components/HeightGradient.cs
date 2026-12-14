using Sandbox;
using System.Linq;

namespace SourceEngine2.Underlords;

// Materials are shared between maps. Apply the map's tint when the scene is instantiated.
[Hide]
sealed class HeightGradient : Component, Component.ExecuteInEditor
{
	[Property] public Color BottomColor { get; set; }

	protected override void OnStart()
	{
		if ( !Graphics.IsAvailable ) return;

		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( renderer.Model?.Materials.Any( m => m?.GetFeature( "F_HEIGHT_GRADIENT" ) == 1 ) == true )
				renderer.Attributes.Set( "AOGradientBottomColor", BottomColor );
		}
	}
}
