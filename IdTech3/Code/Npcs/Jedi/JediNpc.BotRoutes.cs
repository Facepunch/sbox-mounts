using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

public sealed partial class JediNpc
{
	private JediMapNavigation routeMap;
	private List<int> routePath = new();
	private readonly Dictionary<(int From, int To), float> blockedRouteEdges = new();
	private int routeCursor;
	private int lastPatrolGoal = -1;
	private Vector3 routeGoal;
	private float routeRepath, nextRouteLookup;

	private JediMapNavigation OriginalNavigation()
	{
		if ( routeMap.IsValid() && routeMap.Enabled )
			return routeMap;
		if ( clock < nextRouteLookup )
			return null;

		nextRouteLookup = clock + 1;
		routeMap = Scene.GetAllComponents<JediMapNavigation>().FirstOrDefault( n => n.Enabled && n.Graph?.Nodes.Length > 0 );
		routePath.Clear();
		blockedRouteEdges.Clear();
		lastPatrolGoal = -1;
		routeRepath = 0;
		return routeMap;
	}

	private IEnumerable<int> NearbyRoutePoints( JediMapNavigation map, Vector3 position, float radius )
	{
		return Enumerable.Range( 0, map.Graph.Nodes.Length )
			.Where( map.Graph.Walkable )
			.Select( i => (Index: i, Distance: (map.Point( i ) - position).LengthSquared) )
			.Where( x => x.Distance <= radius * radius )
			.OrderBy( x => x.Distance )
			.Select( x => x.Index );
	}

	private bool CanWalkToRoutePoint( Vector3 start, Vector3 point )
	{
		var offset = (point - start).WithZ( 0 );
		float distance = offset.Length;
		if ( Math.Abs( point.z - start.z ) > 72 )
			return false;
		if ( distance < 8 )
			return Math.Abs( point.z - start.z ) < 18;

		return TryProbeGroundPath( start, offset.Normal, distance, out var end ) && Math.Abs( end.z - point.z ) < 20;
	}

	private bool TryProbeGroundPath( Vector3 start, Vector3 direction, float distance, out Vector3 end )
	{
		// Short sweeps follow slopes and stair risers like live NPC movement.
		end = start;
		while ( distance > .01f )
		{
			float step = Math.Min( 16, distance );
			if ( !TryGroundMoveFrom( end, direction, step, out var next ) )
				return false;
			end = next;
			distance -= step;
		}
		return true;
	}

	private IEnumerable<int> RouteEntries( JediMapNavigation map )
	{
		foreach ( int i in NearbyRoutePoints( map, WorldPosition, 192 ).Take( 16 ) )
		{
			if ( CanWalkToRoutePoint( WorldPosition, map.Point( i ) ) )
				yield return i;
		}
	}

	private bool CanTraverseRouteEdge( int from, int to )
	{
		var key = (from, to);
		if ( !blockedRouteEdges.TryGetValue( key, out float until ) )
			return true;
		if ( clock < until )
			return false;
		blockedRouteEdges.Remove( key );
		return true;
	}

	private void SetOriginalRoute( List<int> path, Vector3 goal )
	{
		routePath = path;
		routeGoal = goal;
		routeCursor = 0;
	}

	private bool ChooseOriginalSearchGoal( out Vector3 goal )
	{
		goal = default;
		var map = OriginalNavigation();
		if ( !map.IsValid() )
			return false;

		int start = RouteEntries( map ).FirstOrDefault( -1 );
		if ( start < 0 )
			return false;

		// Keep patrol trips short in travelled distance, not just as the crow flies.
		// Across a wall or another floor, a nearby point can be a long detour.
		const float travelBudget = 2400;
		var costs = new Dictionary<int, float> { [start] = 0 };
		var pending = new PriorityQueue<int, float>();
		pending.Enqueue( start, 0 );
		while ( pending.TryDequeue( out int from, out float cost ) )
		{
			if ( cost > costs[from] )
				continue;
			foreach ( int to in map.Graph.Edges( from ) )
			{
				if ( !CanTraverseRouteEdge( from, to ) )
					continue;
				float nextCost = cost + map.Point( from ).Distance( map.Point( to ) );
				if ( nextCost > travelBudget || (costs.TryGetValue( to, out float previous ) && previous <= nextCost) )
					continue;
				costs[to] = nextCost;
				pending.Enqueue( to, nextCost );
			}
		}

		// A short trail can cover only one strip of a much larger walkable area.
		if ( costs.Values.Max() < 560 && TryChooseLocalPatrolGoal( out goal ) )
		{
			SetOriginalRoute( [], goal );
			directSearchGoal = true;
			return true;
		}

		var candidates = costs.Keys.Where( i => i != lastPatrolGoal && map.Point( i ).Distance( WorldPosition ) is >= 64 and <= 1024 ).ToArray();
		if ( candidates.Length == 0 )
			return false;

		var heading = WorldRotation.Forward.WithZ( 0 );
		var ahead = candidates.Where( i => (map.Point( i ) - WorldPosition).WithZ( 0 ).Dot( heading ) >= 0 ).ToArray();
		if ( ahead.Length > 0 )
			candidates = ahead;
		int destination = candidates[Game.Random.Int( 0, candidates.Length - 1 )];
		var path = map.Graph.FindPath( start, destination, CanTraverseRouteEdge );
		if ( path.Count < 2 )
			return false;

		lastPatrolGoal = destination;
		goal = map.Point( destination );
		SetOriginalRoute( path, goal );
		return true;
	}

	private void PlanOriginalRoute( JediMapNavigation map, Vector3 goal )
	{
		SetOriginalRoute( [], goal );
		routeRepath = clock + .35f;
		var destinations = NearbyRoutePoints( map, goal, 512 ).Take( 5 ).ToArray();
		foreach ( int start in RouteEntries( map ).Take( 3 ) )
		{
			foreach ( int destination in destinations )
			{
				var path = map.Graph.FindPath( start, destination, CanTraverseRouteEdge );
				if ( path.Count == 0 )
					continue;
				SetOriginalRoute( path, goal );
				return;
			}
		}
	}

	private bool FollowOriginalRoute( NavigationLayer navigation, Vector3 goal, float speed, float dt )
	{
		if ( ridePlatform.IsValid() && FollowPlatform( navigation, goal, goal, speed, dt ) )
			return true;

		var map = OriginalNavigation();
		if ( !map.IsValid() )
			return FollowPlatform( navigation, goal, goal, speed, dt );

		if ( clock >= routeRepath && (goal.Distance( routeGoal ) > 64 || routePath.Count == 0) )
			PlanOriginalRoute( map, goal );

		while ( routeCursor < routePath.Count )
		{
			var point = map.Point( routePath[routeCursor] );
			if ( (point - WorldPosition).WithZ( 0 ).Length >= 16 || Math.Abs( point.z - WorldPosition.z ) >= 24 )
				break;
			routeCursor++;
		}
		if ( routeCursor >= routePath.Count )
			return FollowPlatform( navigation, goal, goal, speed, dt );

		var delta = (map.Point( routePath[routeCursor] ) - WorldPosition).WithZ( 0 );
		float step = Math.Min( speed * dt, delta.Length );
		if ( step < .01f || !TryGroundMove( delta.Normal, step, out var next ) )
		{
			if ( WaitForDoor( navigation, delta.Normal ) || FollowPlatform( navigation, map.Point( routePath[routeCursor] ), goal, speed, dt ) )
				return true;
			if ( routeCursor > 0 )
				blockedRouteEdges[(routePath[routeCursor - 1], routePath[routeCursor])] = clock + 3;
			routePath.Clear();
			routeRepath = clock + .2f;
			return false;
		}

		navigation.Stop();
		ApplyGroundMove( navigation, next, delta.Normal * (step / dt) );
		return true;
	}
}
