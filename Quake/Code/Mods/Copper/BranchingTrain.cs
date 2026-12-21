namespace Quake.Mods.Copper;

[Hide]
public sealed class BranchingTrain : Component
{
	[Property] public PathCorner[] Starts { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public bool InheritSpeed { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Pause { get; set; }
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }

	private enum Motion { Idle, Waiting, Moving }
	private Motion motion;
	private PathCorner corner;
	private Vector3 start, end;
	private float duration;
	private TimeSince elapsed;
	private TimeUntil depart;
	private SoundHandle sound;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		corner = FirstUnlocked( Starts );
		if ( !corner.IsValid() ) { GameObject.Destroy(); return; }
		WorldPosition = corner.WorldPosition + Offset;
		UpdateSpeed();
		if ( Automatic )
		{
			motion = Motion.Waiting;
			depart = 0.1f;
		}
	}

	private static PathCorner FirstUnlocked( PathCorner[] choices )
	{
		foreach ( var choice in choices )
			if ( choice.IsValid() && !choice.Locked ) return choice;
		return null;
	}

	public void Activate()
	{
		if ( !Networking.IsHost || motion == Motion.Moving || !corner.IsValid() ) return;
		bool teleport = corner.Speed == -1;
		corner = FirstUnlocked( corner.Next );
		if ( !corner.IsValid() ) { GameObject.Destroy(); return; }
		start = WorldPosition;
		end = corner.WorldPosition + Offset;
		duration = teleport ? 0 : (end - start).Length / Speed;
		elapsed = 0;
		motion = Motion.Moving;
		if ( teleport ) Arrive();
		else if ( MoveSound is not null ) Play( MoveSound );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( motion == Motion.Waiting && depart <= 0 ) Activate();
		if ( motion != Motion.Moving ) return;
		if ( elapsed >= System.MathF.Max( duration, 0.1f ) ) Arrive();
		else if ( duration >= 0.1f ) WorldPosition = start + (end - start) * (elapsed / duration);
	}

	private void Arrive()
	{
		WorldPosition = end;
		if ( !corner.IsValid() ) { GameObject.Destroy(); return; }
		if ( corner.Arrival is not null )
		{
			PlayerController player = null;
			foreach ( var candidate in Scene.GetAllComponents<PlayerController>() )
			{
				player ??= candidate;
				if ( candidate.GroundObject != GameObject ) continue;
				player = candidate;
				break;
			}
			RunDoo( corner.Arrival, c => c.SetArgument( "user", player?.GameObject ) );
			if ( !this.IsValid() || !corner.IsValid() ) return;
		}
		UpdateSpeed();
		float wait = corner.Wait == 0 ? Pause : corner.Wait;
		motion = wait == -1 ? Motion.Idle : Motion.Waiting;
		depart = wait;
		if ( (wait == -1 || wait > 0.1f) && StopSound is not null ) Play( StopSound );
	}

	private void UpdateSpeed()
	{
		if ( InheritSpeed && corner.Speed > 0 ) Speed = corner.Speed;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Play( SoundEvent sample )
	{
		if ( Application.IsHeadless ) return;
		sound?.Stop();
		sound = GameObject.PlaySound( sample );
	}

	protected override void OnDestroy() => sound?.Stop();
}
