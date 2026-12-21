namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class Counter : Component
{
	[Property] public int Capacity { get; set; }
	[Property] public int Remaining { get; set; }
	[Property] public bool Silent { get; set; }
	[Property] public bool Exact { get; set; }
	[Property] public bool Locked { get; set; }
	[Property] public bool AwaitingUse { get; set; }
	[Property] public float IntroTime { get; set; }
	[Property] public string Intro { get; set; }
	[Property] public string Completion { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public float Volume { get; set; }
	[Property] public Doo Output { get; set; }
	private bool pending;
	private TimeUntil resume;
	private GameObject introUser;

	public void TurnOn() { if ( Networking.IsHost ) Locked = false; }
	public void TurnOff() { if ( Networking.IsHost ) Locked = true; }
	public void ResetCount() { if ( Networking.IsHost ) Remaining = Capacity; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Locked || Remaining <= 0 ) return;
		if ( AwaitingUse )
		{
			AwaitingUse = false;
			return;
		}
		bool player = user.IsValid() && user.GetComponent<PlayerController>().IsValid();
		if ( !string.IsNullOrEmpty( Intro ) )
		{
			if ( player ) MapSecrets.ShowMessage( Intro, user.Network.Owner );
			Intro = null;
			introUser = user;
			resume = IntroTime;
			pending = true;
			return;
		}
		Remaining--;
		if ( Remaining > 0 )
		{
			if ( player && !Silent ) MapSecrets.ShowMessage( Exact || Remaining < 4
				? $"Only {Remaining} more to go..." : "There are more to go...", user.Network.Owner );
			return;
		}
		if ( player )
		{
			MapSecrets.ShowMessage( Completion ?? (Silent ? null : "Sequence completed!"), user.Network.Owner );
			MapSecrets.ShowMessage( Message, user.Network.Owner );
		}
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition, Volume );
		if ( Output is not null ) this.RunDoo( Output, c => c.SetArgument( "user", user ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !pending || resume > 0 ) return;
		pending = false;
		Activate( introUser );
		introUser = null;
	}
}
