namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class RepeatingRelay : Component
{
	[Property] public bool AutoStart { get; set; }
	[Property] public bool Locked { get; set; }
	[Property] public bool NextIsSecond { get; set; }
	[Property] public int EndState { get; set; }
	[Property] public float FirstWait { get; set; }
	[Property] public float SecondWait { get; set; }
	[Property] public float FirstDelay { get; set; }
	[Property] public float SecondDelay { get; set; }
	[Property] public string FirstSound { get; set; }
	[Property] public string SecondSound { get; set; }
	[Property] public float Volume { get; set; } = 1;
	[Property] public Doo First { get; set; }
	[Property] public Doo Second { get; set; }

	private bool running;
	private TimeUntil next;

	protected override void OnStart()
	{
		if ( AutoStart ) Activate();
	}

	public void TurnOn() { if ( Networking.IsHost ) Locked = false; }

	public void ResetCycle()
	{
		if ( !Networking.IsHost ) return;
		running = NextIsSecond = Locked = false;
	}

	public void TurnOff()
	{
		if ( !Networking.IsHost ) return;
		Locked = true;
		running = false;
	}

	public void Activate()
	{
		if ( !Networking.IsHost || Locked ) return;
		running = !running;
		if ( running ) Advance();
		else if ( EndState > 0 && NextIsSecond != (EndState == 2) )
		{
			NextIsSecond = EndState == 2;
			Fire( NextIsSecond );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && running && next <= 0 ) Advance();
	}

	private void Advance()
	{
		bool current = NextIsSecond;
		NextIsSecond = !current;
		next = current ? SecondWait + Game.Random.Float() * SecondDelay : FirstWait + Game.Random.Float() * FirstDelay;
		Fire( current );
	}

	private void Fire( bool useSecond )
	{
		var sound = useSecond ? SecondSound : FirstSound;
		if ( sound is not null ) MapAudio.Play( sound, WorldPosition, Volume );
		var output = useSecond ? Second : First;
		if ( output is not null ) this.RunDoo( output, c => c.SetArgument( "user", GameObject ) );
	}
}
