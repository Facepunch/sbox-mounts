namespace Quake;

[Hide]
public sealed class ButtonAppearance : Component
{
	[Property] public Sandbox.Mapping.Button Button { get; set; }
	[Property] public ModelRenderer Renderer { get; set; }
	[Property] public Vector3 PressedPosition { get; set; }

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Button.IsValid() || !Renderer.IsValid() ) return;
		var group = Button.IsOn && LocalPosition.AlmostEqual( PressedPosition, 0.01f ) ? "Alternate" : "Normal";
		if ( Renderer.MaterialGroup != group ) Renderer.MaterialGroup = group;
	}
}
