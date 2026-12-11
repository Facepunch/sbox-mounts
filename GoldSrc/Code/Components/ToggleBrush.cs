using Sandbox;

namespace GoldSrc.Maps;

[Title( "GoldSrc Toggle Brush" )]
[Category( "GoldSrc" )]
[Icon( "visibility" )]
public sealed class ToggleBrush : MapEntity
{
	[Property] public bool StartHidden { get; set; }
	internal bool Visible { get; private set; } = true;

	protected override void OnStart() => ResetRound();
	internal void ResetRound() => SetVisible( !StartHidden );
	public override void Trigger( GameObject activator = null ) => SetVisible( !Visible );
	public override void TurnOn( GameObject activator = null ) => SetVisible( true );
	public override void TurnOff( GameObject activator = null ) => SetVisible( false );

	internal void SetVisible( bool visible )
	{
		if ( !CanTrigger ) return;
		Visible = visible;
		foreach ( var renderer in GetComponentsInChildren<Renderer>( true ) )
			renderer.Enabled = visible;
		foreach ( var collider in GetComponentsInChildren<Collider>( true ) )
			collider.Enabled = visible;
	}
}
