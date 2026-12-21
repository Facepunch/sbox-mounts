namespace Quake.Mods.Mg3;

[Hide]
public sealed class OffsetTeleport : Component, Component.ITriggerListener
{
	[Property] public float Height { get; set; }

	[Property] public Color32[] Colors { get; set; }
	[Property] public string[] Sounds { get; set; }

	private HashSet<PlayerController> arrivals;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player ) return;
		(arrivals ??= []).Add( player );
	}

	protected override void OnFixedUpdate()
	{
		if ( arrivals is not { Count: > 0 } ) return;
		foreach ( var player in arrivals )
			if ( player.IsValid() ) Move( player );
		arrivals.Clear();
	}

	private void Move( PlayerController player )
	{
		var feet = player.WorldPosition + Vector3.Up * (Height < 0 ? Height + 1 : Height);
		Teleporter.PlacePlayer( player, feet );
		if ( Colors is { Length: > 0 } ) Arrive( feet + Vector3.Up * 24 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Arrive( Vector3 center )
	{
		if ( Application.IsHeadless ) return;
		Splash.Teleport( center, Colors );
		if ( Sounds is { Length: > 0 } ) MapAudio.PlayLocal( Game.Random.FromArray( Sounds ), center, 1, 0.2f );
	}
}
