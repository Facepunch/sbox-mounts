namespace Quake;

[Hide]
public sealed class LevelExit : Component, Component.ITriggerListener
{
	[Property] public LevelTransition Transition { get; set; }
	[Property] public string Destination { get; set; }
	[Property] public string AlternateDestination { get; set; }
	[Property] public int RequiredFlags { get; set; }
	[Property] public bool Immediate { get; set; }
	[Property] public string IntermissionText { get; set; }
	[Property] public bool ResetInventory { get; set; }
	[Property] public Collider CopperField { get; set; }
	[Property] public bool AwaitingUse { get; set; }
	[Property] public Doo OnExit { get; set; }

	private bool locked;

	public void Arm()
	{
		if ( !Networking.IsHost || !AwaitingUse ) return;
		AwaitingUse = false;
		CopperField.Enabled = !locked;
	}

	internal void SetLocked( bool value )
	{
		locked = value;
		CopperField.Enabled = !locked && !AwaitingUse;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !Transition.IsValid() || !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player ) return;
		if ( CopperField.IsValid() && (locked || AwaitingUse || CampaignLoadout.Vitals( player ) is not { Health: > 0 }
			|| (player.Body.IsValid() && player.Body.Tags.Has( "noclip" ))) ) return;
		Transition.Begin( this, player.GameObject );
	}

	public void Activate()
	{
		if ( Networking.IsHost && Transition.IsValid() ) Transition.Begin( this );
	}
}
