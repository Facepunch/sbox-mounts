namespace Quake.Mods.Copper;

[Hide]
public sealed class BobbingPlatform : Component, Component.ICollisionListener
{
	[Property] public Vector3 First { get; set; }
	[Property] public Vector3 Second { get; set; }
	[Property] public float Period { get; set; }
	[Property] public float StartPhase { get; set; }
	[Property] public bool StartsOff { get; set; }
	[Property] public bool Crusher { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public string MoveSound { get; set; }
	[Property] public string StopSound { get; set; }
	private bool moving;
	private float phase;
	private float segmentTime, elapsed, initialWait;
	private Vector3 from, to;
	private Vector3 displacement;

	internal Vector3 PositionAt( float cycle ) =>
		First + (Second - First) * ((1 - System.MathF.Cos( cycle * System.MathF.Tau )) * 0.5f);

	protected override void OnStart()
	{
		phase = StartPhase - System.MathF.Floor( StartPhase );
		segmentTime = System.MathF.Min( 0.1f, Period / 6 );
		initialWait = segmentTime;
		StartSegment();
		moving = !StartsOff;
	}

	public void Toggle()
	{
		if ( !Networking.IsHost ) return;
		moving = !moving;
		initialWait = 0;
		Play( moving ? MoveSound : StopSound );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !moving || Period <= 0 ) return;
		float delta = Time.Delta;
		if ( initialWait > 0 )
		{
			float pause = System.MathF.Min( delta, initialWait );
			delta -= pause;
			initialWait -= pause;
		}
		elapsed += delta;
		if ( elapsed >= segmentTime )
		{
			float advanced = elapsed - elapsed % segmentTime;
			float next = phase + advanced / Period;
			if ( (phase < 0.5f && next >= 0.5f) || next >= 1 )
			{
				Play( MoveSound );
				Play( StopSound );
			}
			phase = next % 1;
			elapsed %= segmentTime;
			StartSegment();
		}
		var destination = from + (to - from) * (elapsed / segmentTime);
		displacement = destination - LocalPosition;
		LocalPosition = destination;
	}

	private void StartSegment()
	{
		from = PositionAt( phase );
		to = PositionAt( phase + segmentTime / Period );
	}

	void ICollisionListener.OnCollisionStart( Collision hit ) => CheckBlocked( hit );
	void ICollisionListener.OnCollisionUpdate( Collision hit ) => CheckBlocked( hit );

	private void CheckBlocked( Collision hit )
	{
		if ( !Networking.IsHost || !moving || displacement.IsNearlyZero() || !hit.Other.Collider.IsValid() ) return;
		if ( hit.Other.GameObject.GetComponentInParent<IDamageable>() is not Component actor ) return;
		var bounds = hit.Other.Collider.GetWorldBounds();
		var center = bounds.Center;
		if ( Vector3.Dot( displacement, center - hit.Contact.Point ) <= 0 ) return;
		var hull = new BBox( bounds.Mins - center, bounds.Maxs - center ).Grow( -0.03125f );
		var blocked = Scene.Trace.Box( hull, center, center + displacement ).WithoutTags( "trigger" )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( actor.GameObject ).Run();
		if ( !blocked.Hit && !blocked.StartedSolid ) return;
		LocalPosition -= displacement;
		phase = (phase + (elapsed - Time.Delta) / Period + 1) % 1;
		if ( !Crusher ) phase = 1 - phase;
		elapsed = 0;
		StartSegment();
		from = LocalPosition;
		displacement = Vector3.Zero;
		if ( Damage > 0 ) ((IDamageable)actor).OnDamage( new DamageInfo( Damage, GameObject, GameObject )
			{ Origin = WorldPosition, Position = hit.Contact.Point, Tags = ["crush"] } );
	}

	private void Play( string sample )
	{
		if ( sample is not null ) MapAudio.Play( sample, WorldPosition );
	}
}
