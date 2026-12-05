namespace GoldSrc.Maps;

[Title( "GoldSrc Movement Trigger" )]
[Icon( "move_up" )]
public sealed class MovementTrigger : MapEntity, Component.ITriggerListener
{
	public enum TriggerKind
	{
		Teleport,
		Gravity
	}

	[Property] public TriggerKind Kind { get; set; }
	[Property] public bool NoClients { get; set; }
	[Property] public bool AllowMonsters { get; set; }
	[Property] public bool HostPlayerTeleport { get; set; }
	[Property] public bool RemoveAfterTouch { get; set; }
	[Property] public float Gravity { get; set; } = 1f;

	private Collider _collider;
	private bool _missingDestination;
	private readonly List<Collider> _touching = [];

	protected override void OnStart()
	{
		_collider = GetComponent<Collider>();
	}

	void ITriggerListener.OnTriggerEnter( Collider other ) => Touch( other );

	protected override void OnFixedUpdate()
	{
		if ( !CanTrigger || !_collider.IsValid() || !_collider.Enabled ) return;
		_touching.Clear();
		_touching.AddRange( _collider.Touching );
		foreach ( var other in _touching )
			Touch( other );
	}

	private void Touch( Collider other )
	{
		if ( !CanTrigger || !other.IsValid() || (HostPlayerTeleport && !Networking.IsHost) ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( Kind == TriggerKind.Gravity )
		{
			if ( player.IsValid() && player.Body.IsValid() )
				player.Body.GravityScale = Gravity == 0f ? 1f : Gravity;
			return;
		}

		var monster = other.GetComponentInParent<Monster>();
		if ( player.IsValid() ? NoClients : !AllowMonsters || !monster.IsValid() ) return;
		var subject = player.IsValid() ? player.GameObject : monster.GameObject;
		if ( !IsMasterTriggered( subject ) ) return;
		var destination = Map.Find( Target );
		if ( !destination.IsValid() )
		{
			if ( !_missingDestination )
				Log.Trace( $"GoldSrc: teleport destination '{Target}' was not found." );
			_missingDestination = true;
			if ( RemoveAfterTouch ) Kill();
			return;
		}
		_missingDestination = false;
		if ( HostPlayerTeleport && player.IsValid() )
			TeleportFromHost( player, destination.WorldTransform );
		else
			Teleport( subject, destination.WorldTransform );

		if ( RemoveAfterTouch ) Kill();
	}

	internal static void TeleportFromHost( PlayerController player, Transform destination )
	{
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) )
			TeleportOwner( player, destination );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TeleportOwner( PlayerController player, Transform destination )
	{
		if ( player.IsValid() && !player.IsProxy ) Teleport( player.GameObject, destination );
	}

	internal static void Teleport( GameObject subject, Transform destination )
	{
		var player = subject.GetComponent<PlayerController>();
		var body = player.IsValid() ? player.Body : subject.GetComponent<Rigidbody>();
		if ( player.IsValid() ) player.PreventGrounding( 0.1f );
		subject.WorldPosition = destination.Position + Vector3.Up;
		subject.WorldRotation = destination.Rotation;
		if ( player.IsValid() ) player.EyeAngles = destination.Rotation.Angles();
		if ( body.IsValid() ) body.Velocity = Vector3.Zero;
		subject.Transform.ClearInterpolation();
	}
}
