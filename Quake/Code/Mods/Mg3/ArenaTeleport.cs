namespace Quake.Mods.Mg3;

[Hide]
public sealed class ArenaTeleport : Component
{
	[Property] public Transform[] Spots { get; set; } = [];
	[Property] public Chthon Boss { get; set; }
	[Property] public Vector3 BossOrigin { get; set; }
	[Property] public Color32[] Colors { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		if ( Boss.IsValid() && Boss.Action != Chthon.Activity.Finished )
		{
			Boss.WorldPosition = WorldTransform.PointToWorld( BossOrigin ) - Vector3.Up * 24;
			Boss.Transform.ClearInterpolation();
			Boss.Rise();
		}
		int index = 0;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( index >= Spots.Length ) break;
			var spot = WorldTransform.ToWorld( Spots[index++] );
			Teleporter.RelocatePlayer( player, spot.Position + Vector3.Up * 3, spot.Rotation, Vector3.Up * 300 );
			ShowFog( spot.Position + Vector3.Up * 27 + spot.Rotation.Forward * 32 );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowFog( Vector3 position )
	{
		if ( !Application.IsHeadless && Colors is { Length: > 0 } ) Splash.Teleport( position, Colors );
	}
}
