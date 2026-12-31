using Sandbox;

namespace ShadowsOfTheEmpire;

// Changing MapInstance.MapName in a running Sandbox scene keeps the old
// pawn, including its old coordinates and velocity. A SpawnPoint alone
// only handles new pawns. Move the local pawn once on arrival in Gall or the city campaign.
public sealed class GallArrival : Component
{
	protected override void OnStart()
	{
		PlaceLocalPlayers( this, 2 );
	}

	internal static void PlaceLocalPlayers( Component start, float offset )
	{
		if ( start.Scene.IsEditor ) return;
		foreach ( var player in start.Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.Body.IsValid() || !player.Active ) continue;
			if ( player.GetComponentInParent<BaseChair>().IsValid() ) continue;
			player.WorldPosition = start.WorldPosition + Vector3.Up * offset;
			player.EyeAngles = start.WorldRotation.Angles();
			player.Body.Velocity = Vector3.Zero;
			player.Transform.ClearInterpolation();
		}
	}
}
