namespace Diesel;

/// <summary>Local interaction affordances from source types and mission declarations, without executing the heist.</summary>
static class MapInteractionDefinition
{
	public enum PointKind { Escape, Alarm }
	public sealed record Point( PointKind Kind, int Id, Vector3 Position, Rotation Rotation );

	public static bool IsCamera( XmlNode unit ) => unit.Element( "extensions" )?.Elements( "extension" )
		.Any( e => e.Attribute( "name" ) == "base" && e.Attribute( "class" ) == "SecurityCamera" ) == true;

	public static IEnumerable<Point> ReadPoints( MissionData mission )
	{
		var seen = new HashSet<(PointKind, Vector3, Rotation)>();
		foreach ( var element in mission.Elements.Values.OrderBy( e => e.Id ) )
		{
			if ( !element.Enabled || element.Values.GetValueOrDefault( "position" ) is not Vector3 position
				|| !float.IsFinite( position.x ) || !float.IsFinite( position.y ) || !float.IsFinite( position.z ) ) continue;
			PointKind kind;
			if ( element.Class == "ElementFleePoint" ) kind = PointKind.Escape;
			else if ( element.Class == "ElementSpecialObjective" && !element.Flag( "is_navigation_link" )
				&& element.Text( "so_action" ) is "so_press_alarm" or "so_press_alarm_low" ) kind = PointKind.Alarm;
			else continue;
			// Merge shared male/female stations, retaining distinct positions and directions.
			if ( seen.Add( (kind, position, element.Rotation) ) )
				yield return new( kind, element.Id, position, element.Rotation );
		}
	}
}
