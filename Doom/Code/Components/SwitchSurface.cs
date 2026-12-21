namespace Doom;

public sealed class SwitchSurface : Component
{
	[Property] public Material ActiveMaterial { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPressedChanged ) )] public bool Pressed { get; set; }

	protected override void OnStart() => Apply();
	private void OnPressedChanged( bool before, bool after ) => Apply();

	private void Apply()
	{
		if ( GetComponent<ModelRenderer>() is { } renderer )
			renderer.MaterialOverride = Pressed ? ActiveMaterial : null;
	}
}
