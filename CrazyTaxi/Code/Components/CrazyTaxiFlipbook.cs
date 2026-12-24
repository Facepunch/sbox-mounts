namespace CrazyTaxi;

/// <summary>Models shown in turn, one every two sixtieths of a second: the game's fountains and river (FUN_004E5F10).</summary>
public sealed class CrazyTaxiFlipbook : Component, Component.ExecuteInEditor
{
	[Property] public List<Model> Frames { get; set; } = new();
	[RequireComponent] public ModelRenderer Renderer { get; set; }

	/// <summary>Its water is heard within 400 units of its middle (0x005A0128).</summary>
	readonly Effects.Loop _water = new( 0x0211A9, 400 );

	protected override void OnDisabled() => _water.Stop();

	protected override void OnUpdate()
	{
		if ( Frames is not { Count: > 0 } || !Renderer.IsValid() ) return;
		_water.From( Scene, WorldPosition + Frames[0].Bounds.Center );
		var frame = Frames[(int)(Time.Now * 30) % Frames.Count];
		if ( Renderer.Model != frame ) Renderer.Model = frame;
	}
}
