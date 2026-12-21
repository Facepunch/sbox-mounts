namespace Quake;

[Hide]
public sealed class SwitchableWall : Component
{
	[RequireComponent] public ModelRenderer Renderer { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnFrameChanged ) )]
	public bool Alternate { get; set; }

	protected override void OnStart() => Apply( Alternate );
	private void OnFrameChanged( bool previous, bool current ) => Apply( current );

	private void Apply( bool alternate )
	{
		if ( Renderer.IsValid() ) Renderer.MaterialGroup = alternate ? "Alternate" : "Normal";
	}

	public void SetNormal() { if ( Networking.IsHost ) Alternate = false; }
	public void SetAlternate() { if ( Networking.IsHost ) Alternate = true; }

	public void Toggle()
	{
		if ( Networking.IsHost ) Alternate = !Alternate;
	}
}
