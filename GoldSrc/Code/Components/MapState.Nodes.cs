namespace GoldSrc.Maps;

public sealed partial class MapState
{
	[Property, Hide] public List<Vector3> GroundNodes { get; set; } = [];
	[Property, Hide] public List<Vector3> AirNodes { get; set; } = [];

	internal Vector3? NearestVisibleNode( Vector3 origin, bool airborne )
	{
		Vector3? nearest = null;
		var best = float.PositiveInfinity;
		foreach ( var local in airborne ? AirNodes : GroundNodes )
		{
			var point = WorldTransform.PointToWorld( local );
			if ( (point - origin).WithZ( 0 ).LengthSquared >= best ) continue;
			var peek = point;
			if ( !airborne && !WaterBody.Find( Scene, point ).IsValid() )
			{
				var floor = Scene.Trace.Ray( point, point + Vector3.Down * 384 )
					.WithoutTags( "npc", "player", "playercontroller", "trigger", "debris" ).Run();
				if ( !floor.Hit || floor.StartedSolid ) continue;
				point = floor.EndPosition;
				peek = point + Vector3.Up * 8;
			}
			var distance = origin.DistanceSquared( peek );
			if ( distance >= best || Scene.Trace.Ray( origin, peek )
				.WithoutTags( "npc", "player", "playercontroller", "trigger", "debris", "projectile" ).Run().Hit ) continue;
			nearest = point;
			best = distance;
		}
		return nearest;
	}
}
