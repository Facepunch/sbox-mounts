namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Counter : Component
{
	[System.Flags]
	public enum Options { Toggle = 1, Loop = 2, Step = 4, Reset = 8, Random = 16, FinishCount = 32, StartOn = 64 }
	[Property] public Options Behavior { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float StartDelay { get; set; }
	[Property] public Doo OnCount { get; set; }
	public int Value { get; private set; }
	private int step;
	private bool running, finishCycle, autoStart;
	private TimeUntil next;

	protected override void OnStart()
	{
		autoStart = Behavior.HasFlag( Options.StartOn );
		next = 0.1f;
	}

	public void Activate()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		autoStart = false;
		if ( running )
		{
			if ( Behavior.HasFlag( Options.Toggle ) ) Stop();
			return;
		}
		running = true;
		finishCycle = false;
		if ( Behavior.HasFlag( Options.Reset ) ) step = Value = 0;
		next = StartDelay;
		if ( StartDelay == 0 ) Tick();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 ) return;
		if ( autoStart ) Activate();
		else if ( running ) Tick();
	}

	private void Stop()
	{
		if ( step != 0 && Behavior.HasFlag( Options.FinishCount ) ) finishCycle = true;
		else running = finishCycle = false;
	}

	private void Tick()
	{
		step++;
		Value = Behavior.HasFlag( Options.Random ) ? Game.Random.Int( 1, Limit ) : step;
		next = Interval;
		RunDoo( OnCount, c => c.SetArgument( "user", GameObject ) );
		if ( Behavior.HasFlag( Options.Step ) ) Stop();
		if ( step < Limit ) return;
		step = 0;
		if ( finishCycle || !Behavior.HasFlag( Options.Loop ) )
		{
			if ( Behavior.HasFlag( Options.Toggle ) ) Stop();
			else GameObject.Destroy();
		}
	}
}

[Hide]
public sealed class OnCount : Component
{
	[Property] public int Count { get; set; }
	[Property] public Doo OnMatch { get; set; }

	public void Activate( GameObject user )
	{
		if ( Networking.IsHost && user.IsValid() && user.GetComponent<Counter>()?.Value == Count )
			RunDoo( OnMatch, c => c.SetArgument( "user", user ) );
	}
}
