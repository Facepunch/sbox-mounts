namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class RotatingTrain : RotatingBrush
{
	public readonly record struct Stop( Vector3 Position, Angles Angles, Angles RotationRate, int Flags, float Speed, float Wait, float Damage,
		SoundEvent MoveSound, SoundEvent StopSound, Doo OnLeave );
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }
	private SoundHandle playback;
	private int moveSoundStop = -1;
	[Property] public Stop[] Stops { get; set; }
	[Property] public int Loop { get; set; }
	[Property] public float Speed { get; set; } = 100;
	[Property] public bool AutoStart { get; set; }
	private int current, destination;
	private bool moving, waiting;
	private TimeUntil next;
	private TimeSince elapsed;
	private float duration;
	private Angles angles, rate;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost || Stops is not { Length: > 0 } ) return;
		WorldPosition = Stops[0].Position;
		if ( (Stops[0].Flags & 2) != 0 ) angles = Stops[0].Angles;
		Turn( angles );
		if ( AutoStart ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost || moving || Stops is not { Length: > 0 } ) return;
		destination = current + 1 < Stops.Length ? current + 1 : Loop;
		if ( destination < 0 ) return;
		var stop = Stops[current];
		var end = Stops[destination];
		if ( (stop.Flags & 1) != 0 ) rate = stop.RotationRate;
		if ( (stop.Flags & 32) == 0 && stop.Speed > 0 ) Speed = stop.Speed;
		duration = stop.Speed == -1 ? 0 : (stop.Flags & 32) != 0 ? stop.Speed : stop.Position.Distance( end.Position ) / System.MathF.Max( Speed, 1 );
		if ( (end.Flags & 2) != 0 && duration > 0 ) rate = (end.Angles - angles).Normal / duration;
		elapsed = 0;
		waiting = false;
		moving = true;
		if ( stop.MoveSound.IsValid() ) moveSoundStop = current;
		Play( moveSoundStop, true );
		if ( (stop.Flags & 16) != 0 ) ContactDamage = stop.Damage;
		if ( (stop.Flags & 64) != 0 )
			foreach ( var wall in Walls )
				if ( wall.IsValid() && wall.GetComponent<WallContact>() is { } contact ) contact.Damage = stop.Damage;
		RunDoo( stop.OnLeave, c => c.SetArgument( "user", GameObject ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Stops is not { Length: > 0 } ) return;
		if ( waiting && next <= 0 ) Activate();
		if ( !moving && rate == Angles.Zero ) return;
		angles += rate * Time.Delta;
		if ( moving )
		{
			var end = Stops[destination];
			WorldPosition = duration > 0 ? Vector3.Lerp( Stops[current].Position, end.Position, System.Math.Clamp( (float)elapsed / duration, 0f, 1f ) ) : end.Position;
			if ( elapsed >= System.MathF.Max( 0.1f, duration ) )
			{
				current = destination;
				moving = false;
				if ( (end.Flags & 2) != 0 ) angles = end.Angles;
				if ( (end.Flags & 10) != 0 ) rate = Angles.Zero;
				waiting = (end.Flags & 4) == 0 && (current + 1 < Stops.Length || Loop >= 0);
				next = end.Wait;
				if ( (end.Flags & 4) != 0 || end.Wait != 0 ) Play( current, false );
			}
		}
		Turn( angles );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Play( int index, bool move )
	{
		if ( Application.IsHeadless ) return;
		playback?.Stop();
		var sound = move ? (index >= 0 ? Stops[index].MoveSound : MoveSound) : Stops[index].StopSound ?? StopSound;
		if ( sound.IsValid() ) playback = GameObject.PlaySound( sound );
	}

	protected override void OnDisabled() => playback?.Stop();
}
