using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private Vector3? flightHome;

	private void HoverAtSpawn( FlyingLayer flight )
	{
		flightHome ??= WorldPosition.WithZ( HoverFloor( WorldPosition, 32, ensureLift: true ) );
		flight.MoveTo( flightHome.Value, 3, PatrolSpeed );
	}

	private void FlyForCombat( FlyingLayer flight, Vector3 targetPoint, bool visible )
	{
		if ( !SearchAndDestroy )
		{
			HoverAtSpawn( flight );
			return;
		}

		flightHome ??= WorldPosition.WithZ( HoverFloor( WorldPosition, 32, ensureLift: true ) );
		var offset = (targetPoint - WorldPosition).WithZ( 0 );
		float spacing = InnateAttack == JediNpcAttack.Melee ? 40 : 128;
		float advance = Math.Max( 0, offset.Length - (visible ? spacing : 0) );
		var goal = WorldPosition + offset.Normal * advance;
		float targetHeight = targetPoint.z - EyeHeight;
		goal.z = Math.Max( targetHeight, HoverFloor( goal.WithZ( targetHeight ), 12 ) );
		flight.MoveTo( goal, 3, CombatSpeed );
	}

	private float HoverFloor( Vector3 point, float clearance, bool ensureLift = false )
	{
		var floor = MovementTrace( Scene.Trace.Ray( point + Vector3.Up * 8, point - Vector3.Up * 96 ) )
			.WithoutTags( "npc", "player" ).Run();
		float bottom = GetComponent<BoxCollider>() is { } box ? box.Center.z - box.Scale.z * .5f : 0;
		return floor.Hit && floor.Normal.z > .7f
			? floor.EndPosition.z + clearance - bottom
			: point.z + (ensureLift ? clearance : 0);
	}
}