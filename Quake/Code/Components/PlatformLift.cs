namespace Quake;

[Hide]
public sealed class PlatformLift : Component
{
	public enum TravelState { AtTop, AtBottom, Rising, Descending }

	[Property] public Vector3 SlideOffset { get; set; }
	[Property] public bool StartOpen { get; set; }
	[Property] public float Speed { get; set; } = 150;
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }
	[Sync] public TravelState State { get; private set; }

	private Vector3 bottom;
	private Collider brush;
	private SoundHandle sound;

	protected override void OnStart()
	{
		bottom = LocalPosition;
		brush = GetComponent<Collider>();
		if ( !Networking.IsHost ) return;
		LocalPosition = StartOpen ? bottom + SlideOffset : bottom;
		State = StartOpen ? TravelState.AtTop : TravelState.AtBottom;
	}

	public void Open() => Travel( true );
	public void Close() => Travel( false );

	public void Toggle( GameObject user = null )
	{
		if ( State == TravelState.AtBottom ) Open();
		else if ( State == TravelState.AtTop ) Close();
	}

	private void Travel( bool up )
	{
		if ( !Networking.IsHost || (up ? State is TravelState.AtTop or TravelState.Rising : State is TravelState.AtBottom or TravelState.Descending) ) return;
		State = up ? TravelState.Rising : TravelState.Descending;
		Play( MoveSound );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || State is not (TravelState.Rising or TravelState.Descending) ) return;
		bool up = State == TravelState.Rising;
		var end = up ? bottom + SlideOffset : bottom;
		var remaining = end - LocalPosition;
		float distance = Speed * Time.Delta;
		bool arrived = remaining.LengthSquared <= distance * distance;
		var step = arrived ? remaining : remaining.Normal * distance;
		if ( FindBlocker( step ) is { } actor )
		{
			actor.OnDamage( new DamageInfo( 1, GameObject, GameObject ) { Position = WorldPosition, Tags = ["crush"] } );
			Travel( !up );
			return;
		}

		LocalPosition += step;
		if ( !arrived ) return;
		State = up ? TravelState.AtTop : TravelState.AtBottom;
		Play( StopSound );
	}

	private IDamageable FindBlocker( Vector3 step )
	{
		if ( !brush.IsValid() || step.IsNearlyZero() ) return null;
		var bounds = brush.GetWorldBounds();
		var next = new BBox( bounds.Mins + step, bounds.Maxs + step );
		foreach ( var other in Scene.FindInPhysics( next.Grow( 1 ) ) )
		{
			var actor = other.GetComponentInParent<IDamageable>();
			if ( actor is not Component body || actor.MaxHealth <= 0 || actor.Health <= 0 ) continue;
			var player = body.GetComponent<PlayerController>();
			BBox hull;
			if ( player.IsValid() )
			{
				var radius = player.BodyRadius;
				hull = new BBox( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, player.CurrentHeight ) );
			}
			else if ( other.GetComponent<Collider>() is { IsTrigger: false } collider )
			{
				var box = collider.GetWorldBounds();
				hull = new BBox( box.Mins - body.WorldPosition, box.Maxs - body.WorldPosition );
			}
			else continue;

			var pos = body.WorldPosition;
			var center = pos + hull.Center;
			if ( Vector3.Dot( center - bounds.Center, step ) <= 0 ) continue;
			var blocked = Scene.Trace.Box( hull.Grow( -0.125f ), pos, pos + step )
				.WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( body.GameObject ).Run();
			if ( blocked.StartedSolid || blocked.Hit ) return actor;
		}
		return null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Play( SoundEvent sample )
	{
		if ( Application.IsHeadless ) return;
		sound?.Stop();
		if ( sample is not null ) sound = GameObject.PlaySound( sample );
	}

	protected override void OnDestroy() => sound?.Stop();
}
