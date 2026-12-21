namespace Quake.Mods.Rogue;

[Hide]
public sealed class Platform : Component
{
	[Property] public PlatformLift Lift { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public float ReturnDelay { get; set; }
	[Property] public bool AwaitActivation { get; set; }

	private readonly List<Collider> touching = [];
	private bool moving, called;
	private TimeUntil? depart, returnHome;
	private TimeUntil acceptTouch;

	protected override void OnStart() => acceptTouch = 2;

	public void Activate()
	{
		if ( Networking.IsHost ) AwaitActivation = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || AwaitActivation || !Lift.IsValid() || !Field.IsValid() ) return;
		if ( Lift.State is PlatformLift.TravelState.Rising or PlatformLift.TravelState.Descending ) return;
		bool atTop = Lift.State == PlatformLift.TravelState.AtTop;
		if ( moving )
		{
			moving = false;
			acceptTouch = called ? 0 : 2;
			returnHome = called ? 1.5f : atTop != Lift.StartOpen ? ReturnDelay : null;
			called = false;
		}

		if ( returnHome is { Relative: <= 0 } )
		{
			Travel( atTop );
			return;
		}
		if ( acceptTouch > 0 ) return;
		touching.Clear();
		Field.GetTouching( touching );
		foreach ( var collider in touching )
		{
			if ( !collider.IsValid() || collider.GetComponentInParent<PlayerController>() is not { } player ) continue;
			if ( player.GetComponent<IDamageable>() is { Health: <= 0 } ) continue;
			if ( depart is null )
			{
				// Quake measures from the middle of the player hull when deciding which floor called.
				float playerZ = player.WorldPosition.z + 24;
				called = atTop ? playerZ < Lift.WorldPosition.z : playerZ > Lift.WorldPosition.z + Lift.SlideOffset.z;
				depart = called ? 0.1f : 0.5f;
			}
			else if ( depart.Value <= 0 ) Travel( atTop );
			return;
		}
	}

	private void Travel( bool atTop )
	{
		returnHome = depart = null;
		moving = true;
		if ( atTop ) Lift.Close();
		else Lift.Open();
	}
}
