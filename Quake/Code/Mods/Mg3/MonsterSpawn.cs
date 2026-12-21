namespace Quake.Mods.Mg3;

[Hide]
public sealed class MonsterSpawn : Component
{
	[Property] public Monster Monster { get; set; }
	[Property] public bool WakeOnArrival { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public string[] Sounds { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || !Monster.IsValid() ) return;
		if ( Monster.GameObject.Enabled )
		{
			Monster.Wake( user );
			return;
		}

		Monster.GameObject.Enabled = true;
		if ( Monster.GetComponent<BoxCollider>() is { } hull )
			Telefrag.Place( Monster.GameObject, Monster.WorldPosition, BBox.FromPositionAndSize( hull.Center, hull.Scale ), false );
		if ( Colors is { Length: > 0 } ) ShowArrival();
		if ( WakeOnArrival && Monster.IsValid() ) Monster.Wake( user );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowArrival()
	{
		if ( Application.IsHeadless ) return;
		Splash.Teleport( WorldPosition, Colors );
		if ( Sounds is { Length: > 0 } ) MapAudio.PlayLocal( Game.Random.FromArray( Sounds ), WorldPosition, 1 );
	}
}
