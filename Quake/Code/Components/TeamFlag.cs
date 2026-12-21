namespace Quake;

[Hide]
public sealed class TeamFlag : Component, Component.ITriggerListener
{
	[Property] public FlagMatch Match { get; set; }
	[Property] public FlagMatch.Team Team { get; set; }
	[Property] public float ReturnDelay { get; set; }
	[Property] public string TakeSound { get; set; }
	[Property] public string ReturnSound { get; set; }
	[Property] public string CaptureSound { get; set; }
	[Property] public GameObject BaseModel { get; set; }

	internal PlayerController Carrier { get; private set; }
	private enum Status { Home, Carried, Dropped }
	private Status state;
	private Transform home;
	private TimeUntil autoReturn;
	private Vector3 velocity;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 6, WorldPosition + Vector3.Down * 256 ).WithTag( "world" ).Run();
		if ( floor.Hit ) WorldPosition = floor.EndPosition;
		home = WorldTransform;
		if ( BaseModel.IsValid() ) BaseModel.WorldPosition = WorldPosition;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || state == Status.Carried || !Match.IsValid() ) return;
		if ( other.GetComponentInParent<PlayerController>() is not { } player || player.Network.Owner is not { } owner
			|| CampaignLoadout.Vitals( player ) is not { Health: > 0 } ) return;
		if ( Match.TeamFor( owner ) == Team )
		{
			if ( state == Status.Home ) Match.Capture( Team, Team == FlagMatch.Team.Red ? FlagMatch.Team.Blue : FlagMatch.Team.Red, player, CaptureSound, WorldPosition );
			else
			{
				Match.Score.Award( owner, 1 );
				ReturnHome();
				MapAudio.Play( ReturnSound, WorldPosition );
				MapSecrets.ShowMessage( $"{owner.DisplayName} returned the {Team} flag!", null );
			}
			return;
		}

		Carrier = player;
		state = Status.Carried;
		MapAudio.Play( TakeSound, WorldPosition );
		MapSecrets.ShowMessage( $"{owner.DisplayName} took the {Team} flag!", null );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || state == Status.Home ) return;
		if ( state == Status.Carried )
		{
			if ( Carrier.IsValid() && CampaignLoadout.Vitals( Carrier ) is { Health: > 0 } )
			{
				WorldPosition = Carrier.WorldPosition + Vector3.Up * 24;
				WorldRotation = Rotation.FromYaw( Carrier.EyeAngles.yaw );
				return;
			}
			Carrier = null;
			state = Status.Dropped;
			autoReturn = ReturnDelay;
			velocity = Vector3.Up * 300;
		}
		if ( autoReturn <= 0 )
		{
			ReturnHome();
			MapAudio.Play( ReturnSound, WorldPosition );
			MapSecrets.ShowMessage( $"The {Team} flag returned to base", null );
			return;
		}
		if ( velocity == Vector3.Zero ) return;
		velocity += Vector3.Down * (800 * Time.Delta);
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * Time.Delta ).WithTag( "world" ).Run();
		WorldPosition = trace.EndPosition;
		if ( trace.Hit ) velocity = Vector3.Zero;
	}

	internal void ReturnHome()
	{
		Carrier = null;
		state = Status.Home;
		WorldTransform = home;
		Transform.ClearInterpolation();
	}
}
