using GoldSrc.HalfLife;
namespace GoldSrc.OpposingForce;

[Hide]
public sealed class DisplacerTravel : Component
{
	internal readonly record struct Destination( Vector3 Position, Rotation Rotation );

	internal static Destination? SelectMultiplayerSpawn( PlayerController player )
	{
		var candidates = player.Scene.GetAllComponents<SpawnPoint>()
			.Where( spawn => spawn.Active )
			.OrderBy( _ => Game.Random.Float() );
		foreach ( var spawn in candidates )
		{
			if ( FindLanding( player, spawn ) is { } landing ) return landing;
		}
		return null;
	}

	internal static Destination? FindLanding( PlayerController player, SpawnPoint spawn )
	{
		var floor = player.Scene.Trace.Ray( spawn.WorldPosition, spawn.WorldPosition + Vector3.Down * 100 )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "player", "playercontroller", "npc" ).Run();
		var landing = (floor.Hit ? floor.EndPosition : spawn.WorldPosition) + Vector3.Up;
		var hull = BBox.FromPositionAndSize( Vector3.Up * 35, new Vector3( 30, 30, 68 ) );
		var blocked = player.Scene.Trace.Box( hull, landing, landing ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		return blocked.Hit || blocked.StartedSolid ? null : new( landing, spawn.WorldRotation );
	}

	internal static void Depart( PlayerController player, Destination destination )
		=> MovePlayer( player, destination.Position, destination.Rotation.Angles() );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void MovePlayer( PlayerController player, Vector3 position, Angles angles )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.PreventGrounding( 0.1f );
		player.WorldPosition = position;
		player.WorldRotation = Rotation.FromYaw( angles.yaw );
		player.EyeAngles = angles;
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.Transform.ClearInterpolation();
	}
}
