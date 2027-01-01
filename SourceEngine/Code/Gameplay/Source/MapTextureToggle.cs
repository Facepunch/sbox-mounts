using System;

namespace Source1;

/// <summary>env_texturetoggle controls named brushes and info_overlay_accessor targets.</summary>
[Hide]
public sealed class MapTextureToggle : Component, IMapInput
{
	[Property] public List<ModelRenderer> Renderers { get; set; } = [];
	[Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] public int Frame { get; private set; }

	internal static bool SupportsFrames( ModelRenderer renderer ) =>
		renderer.Model is { MaterialGroupCount: > 1 } model && model.GetMaterialGroupName( 0 ) == "Frame 0";

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"settextureindex" when int.TryParse( parameter, out int frame ) => this.Call( nameof( SetFrame ), new Doo.LiteralExpression { LiteralValue = frame } ),
		"incrementtextureindex" => this.Call( nameof( Increment ) ),
		_ => null
	};

	public void SetFrame( int frame ) => Frame = Math.Max( 0, frame );
	public void Increment() => SetFrame( Frame + 1 );

	protected override void OnStart() => Apply( Frame, Frame );

	void Apply( int previous, int frame )
	{
		foreach ( var renderer in Renderers )
		{
			if ( !renderer.IsValid() || !SupportsFrames( renderer ) ) continue;
			var model = renderer.Model;
			renderer.MaterialGroup = model.GetMaterialGroupName( frame % model.MaterialGroupCount );
		}
	}
}
