namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class EntitySwitch : Component
{
	[Property] public Component[] Controls { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( OnStateChanged ) )]
	public bool IsOn { get; set; }

	protected override void OnStart() => Apply( IsOn );
	private void OnStateChanged( bool previous, bool current ) => Apply( current );

	private void Apply( bool on )
	{
		if ( Controls is null ) return;
		foreach ( var control in Controls )
			if ( control.IsValid() ) control.Enabled = on;
	}

	[Property] public bool AwaitingFirstUse { get; set; }

	public void TurnOn()
	{
		if ( !Networking.IsHost ) return;
		AwaitingFirstUse = false;
		IsOn = true;
	}
	public void TurnOff() { if ( Networking.IsHost ) IsOn = false; }
	public void Toggle() { if ( Networking.IsHost ) IsOn = !IsOn; }
}
