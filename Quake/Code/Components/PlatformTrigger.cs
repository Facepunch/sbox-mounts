namespace Quake;

[Hide]
public sealed class PlatformTrigger : Component
{
	[Property] public PlatformLift Lift { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public bool AwaitActivation { get; set; }
	[Property] public bool Copper { get; set; }
	[Property] public float TopWait { get; set; } = 3;

	private readonly List<Collider> touching = [];
	private TimeUntil descend;
	private bool atTop;
	private bool locked, releaseEnabled;

	public void SetLocked( bool value )
	{
		if ( !Networking.IsHost ) return;
		locked = value;
		releaseEnabled = !value;
	}

	public void Activate()
	{
		if ( !Networking.IsHost || locked || (!AwaitActivation && !releaseEnabled) || !Lift.IsValid() ) return;
		AwaitActivation = false;
		releaseEnabled = false;
		Lift.Close();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || AwaitActivation || !Lift.IsValid() ) return;
		if ( Lift.State is PlatformLift.TravelState.Rising or PlatformLift.TravelState.Descending )
		{
			atTop = false;
			return;
		}

		touching.Clear();
		if ( !locked && Field.IsValid() && Field.Enabled ) Field.GetTouching( touching );
		var occupied = touching.Exists( static c => c.IsValid() && c.GetComponentInParent<PlayerController>().IsValid() );
		if ( Lift.State == PlatformLift.TravelState.AtBottom )
		{
			if ( occupied ) Lift.Open();
			return;
		}

		if ( !atTop ) descend = TopWait;
		atTop = true;
		if ( occupied )
		{
			if ( !Copper || descend < 1 ) descend = 1;
		}
		else if ( descend <= 0 ) Lift.Close();
	}
}
