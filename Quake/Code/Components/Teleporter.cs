namespace Quake;

[Hide]
public sealed class Teleporter : Component, Component.ITriggerListener
{
	[Property] public GameObject Destination { get; set; }
	[Property] public bool NeedsActivation { get; set; }
	[Property] public Doo OnTeleport { get; set; }
	[Property] public float ExitSpeed { get; set; } = 300;
	[Property] public bool SuppressEffects { get; set; }
	[Property] public bool PlayersOnly { get; set; }
	[Property] public string[] Sounds { get; set; }
	[Property] public Color32[] Colors { get; set; }
	private TimeUntil activeUntil;
	private Queue<PlayerController> arrivals;

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		activeUntil = 0.2f;
		if ( GetComponent<Collider>() is { } trigger )
			foreach ( var other in trigger.Touching.ToArray() ) Touch( other );
	}

	void ITriggerListener.OnTriggerEnter( Collider other ) => Touch( other );

	private void Touch( Collider other )
	{
		if ( !Networking.IsHost || !Destination.IsValid() || !other.IsValid() || (NeedsActivation && activeUntil <= 0) ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( player.IsValid() )
		{
			if ( DamageRules.IsDead( player ) ) return;
			arrivals ??= new();
			if ( !arrivals.Contains( player ) ) arrivals.Enqueue( player );
			return;
		}

		if ( PlayersOnly || other.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not { } npc || npc.Health <= 0 ) return;
		RunDoo( OnTeleport, c => c.SetArgument( "user", npc.GameObject ) );
		if ( !Destination.IsValid() || !npc.IsValid() ) return;
		var npcArrival = Destination.WorldTransform;
		PlayEffects( npc.WorldPosition, npcArrival );
		var bounds = other.GetWorldBounds();
		Telefrag.Place( npc.GameObject, npcArrival.Position, new BBox( bounds.Mins - npc.WorldPosition, bounds.Maxs - npc.WorldPosition ), false );
		if ( !npc.IsValid() || npc.Health <= 0 ) return;
		npc.WorldPosition = npcArrival.Position;
		npc.WorldRotation = npcArrival.Rotation;
		npc.GetComponent<NavMeshAgent>()?.SetAgentPosition( npc.WorldPosition );
		npc.Transform.ClearInterpolation();
	}

	protected override void OnDisabled() => arrivals?.Clear();

	protected override void OnFixedUpdate()
	{
		// Touches arrive during physics. Move the player before the next simulation starts.
		int count = arrivals?.Count ?? 0;
		for ( int i = 0; i < count && arrivals.TryDequeue( out var player ); i++ )
			TeleportPlayer( player );
	}

	private void TeleportPlayer( PlayerController player )
	{
		if ( !player.IsValid() || !Destination.IsValid() ) return;
		RunDoo( OnTeleport, c => c.SetArgument( "user", player.GameObject ) );
		if ( !player.IsValid() || !Destination.IsValid() ) return;
		var arrival = Destination.WorldTransform;
		PlayEffects( player.WorldPosition, arrival );
		PlacePlayer( player, arrival.Position, arrival.Rotation, ExitSpeed );
	}

	private void PlayEffects( Vector3 feet, Transform arrival )
	{
		if ( SuppressEffects ) return;
		var from = feet + Vector3.Up * 24;
		var to = arrival.Position + Vector3.Up * 24 + arrival.Rotation.Forward * 32;
		ShowSplash( from, to );
		if ( Sounds is not { Length: > 0 } sounds ) return;
		MapAudio.Play( Game.Random.FromArray( sounds ), from, delay: 0.2f );
		MapAudio.Play( Game.Random.FromArray( sounds ), to, delay: 0.2f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSplash( Vector3 from, Vector3 to )
	{
		if ( Application.IsHeadless || Colors is not { Length: > 0 } ) return;
		Splash.Teleport( from, Colors );
		Splash.Teleport( to, Colors );
	}

	internal static void PlacePlayer( PlayerController player, Vector3 position, Rotation? rotation = null, float speed = 300 )
	{
		float radius = player.BodyRadius;
		Telefrag.Place( player.GameObject, position, new BBox( new Vector3( -radius, -radius, 0 ), new Vector3( radius, radius, player.CurrentHeight ) ), true );
		RelocatePlayer( player, position, rotation, rotation?.Forward * speed );
	}

	internal static void RelocatePlayer( PlayerController player, Vector3 position, Rotation? rotation, Vector3? velocity )
	{
		if ( player.IsProxy && player.Network.Owner is { } owner )
		{
			using var recipient = Rpc.FilterInclude( owner );
			MoveOwner( player.GameObject, position, rotation, velocity );
		}
		else MovePlayer( player, position, rotation, velocity );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void MoveOwner( GameObject actor, Vector3 position, Rotation? rotation, Vector3? velocity )
	{
		if ( actor.IsValid() && !actor.IsProxy && actor.GetComponent<PlayerController>() is { } player )
			MovePlayer( player, position, rotation, velocity );
	}

	private static void MovePlayer( PlayerController player, Vector3 position, Rotation? rotation, Vector3? velocity )
	{
		player.WorldPosition = position;
		if ( rotation is { } direction )
		{
			player.EyeAngles = direction.Angles();
			player.PreventGrounding( Time.Delta );
			if ( player.Body.IsValid() ) player.Body.Velocity = velocity.GetValueOrDefault();
		}
		player.Transform.ClearInterpolation();
	}
}
