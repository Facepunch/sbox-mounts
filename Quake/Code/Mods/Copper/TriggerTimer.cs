namespace Quake.Mods.Copper;

[Hide]
public sealed class TriggerTimer : Component
{
	[Property] public Component Map { get; set; }
	[Property] public Doo Output { get; set; }
	[Property] public bool StartsOn { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Variation { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string MessageSound { get; set; }

	private bool running;
	private TimeUntil next;
	private int fired;
	private GameObject activator;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !StartsOn ) return;
		running = true;
		next = Interval;
	}

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		activator = user;
		fired = 0;
		if ( running && next > 0 ) running = false;
		else Tick();
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && running && next <= 0 ) Tick();
	}

	private void Tick()
	{
		if ( Limit == -4 ) Limit = PlayerCount.ForMode( Cooperative );
		if ( fired == Limit )
		{
			running = false;
			return;
		}
		running = true;
		next = Interval + Variation * Game.Random.Float();
		fired++;
		_ = Fire( activator );
	}

	private async Task Fire( GameObject user )
	{
		var map = Map;
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !map.IsValid() ) return;
		TriggerMessage.Show( map, user, Message, MessageSound );
		if ( Output is not null ) map.RunDoo( Output, c => c.SetArgument( "user", user.IsValid() ? user : null ) );
	}
}
