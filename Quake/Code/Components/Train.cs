namespace Quake;

[Hide]
public sealed class Train : Component
{
	public sealed record Stop( Vector3 Position, float Wait, float Speed = 0 )
	{
		public Doo OnDepart { get; set; }
	}

	[Property] public Stop[] Route { get; set; }
	[Property] public int LoopTo { get; set; } = -1;
	[Property] public float Speed { get; set; } = 100;
	[Property] public bool RestartAtEnd { get; set; }
	[Property] public bool Resumable { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }

	internal bool IsMoving => moving;
	private bool running;
	private bool moving;
	private bool teleport;
	private int index;
	private TimeUntil depart;
	private SoundHandle sound;

	protected override void OnStart()
	{
		if ( Automatic ) Activate();
	}

	public void Activate() => TryStart();

	internal bool TryStart()
	{
		if ( !Networking.IsHost || (running && (!Resumable || moving)) || !Enabled || Route is not { Length: > 0 } ) return false;
		running = true;
		depart = Automatic ? 0.1f : 0;
		return true;
	}

	internal void MoveToStop( int destination )
	{
		index = destination;
		moving = running = true;
		depart = 0;
		if ( MoveSound is not null ) Play( true );
	}

	protected override void OnFixedUpdate()
	{
		if ( !running || depart > 0 ) return;
		if ( !moving )
		{
			var from = Route[index];
			index = index + 1 < Route.Length ? index + 1 : LoopTo;
			if ( (uint)index >= Route.Length )
			{
				Enabled = false;
				return;
			}
			moving = true;
			teleport = from.Speed == -1;
			if ( from.Speed > 0 ) Speed = from.Speed;
			if ( from.OnDepart is not null ) RunDoo( from.OnDepart, c => c.SetArgument( "user", GameObject ) );
			if ( !IsValid ) return;
			if ( MoveSound is not null ) Play( true );
		}

		var stop = Route[index];
		var delta = stop.Position - WorldPosition;
		var step = Speed * Time.Delta;
		if ( !teleport && delta.LengthSquared > step * step )
		{
			WorldPosition += delta.Normal * step;
			return;
		}
		WorldPosition = stop.Position;
		moving = false;
		depart = stop.Wait == 0 ? (Resumable ? 0 : 0.1f) : stop.Wait;
		if ( stop.Wait != 0 && StopSound is not null ) Play( false );
		if ( RestartAtEnd && index == Route.Length - 1 )
		{
			index = 0;
			running = false;
		}
		else if ( stop.Wait < 0 )
		{
			running = false;
			if ( !Resumable ) Enabled = false;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Play( bool move )
	{
		if ( Application.IsHeadless ) return;
		sound?.Stop();
		sound = GameObject.PlaySound( move ? MoveSound : StopSound );
	}

	protected override void OnDestroy() => sound?.Stop();
}
