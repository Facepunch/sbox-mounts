using System.Globalization;
using System.Text.RegularExpressions;

namespace IdTech3.jedi;

/// <summary>Original MP botroutes/*.wnt graph; positions in the file are player origins (mins.z = -24).</summary>
public sealed class JediBotRoute
{
	public sealed record Node( int Id, int Flags, float Weight, Vector3 Position, int[] Neighbors, float DistanceToNext );
	public Node[] Nodes { get; private set; } = Array.Empty<Node>();
	private Dictionary<int, int> indices = new();
	// Jump, duck, wait-for-func and no-move-func need movement actions we do not implement yet.
	public bool Walkable( int i ) => (Nodes[i].Flags & (0x10 | 0x20 | 0x1000 | 0x200000)) == 0;
	public static JediBotRoute Parse( string text )
	{
		var result = new JediBotRoute();
		var nodes = new List<Node>();
		foreach ( var line in (text ?? "").Split( '\n' ) )
		{
			if ( string.IsNullOrWhiteSpace( line ) || line.TrimStart().StartsWith( "l" ) )
				continue;
			var m = Regex.Match( line, @"^\s*(\d+)\s+(\d+)\s+(\S+)\s+\(([^)]+)\)\s+\{([^}]*)\}\s+(\S+)\s*$" );
			if ( !m.Success )
				throw new FormatException( "Invalid Jedi Academy bot waypoint." );
			float Number( string value )
			{
				var n = float.Parse( value, CultureInfo.InvariantCulture );
				if ( !float.IsFinite( n ) )
					throw new FormatException( "Nonfinite waypoint." );
				return n;
			}
			var xyz = m.Groups[4].Value.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( xyz.Length != 3 || nodes.Count >= 16384 )
				throw new FormatException( "Invalid waypoint position/count." );
			var links = new List<int>();
			foreach ( var token in m.Groups[5].Value.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ) )
			{
				// LoadPathData uses the dash suffix for forceJumpTo. Never make that a walking shortcut.
				var parts = token.Split( '-' );
				int id = int.Parse( parts[0], CultureInfo.InvariantCulture );
				if ( parts.Length == 1 )
					links.Add( id );
			}
			nodes.Add( new( int.Parse( m.Groups[1].Value ), int.Parse( m.Groups[2].Value ), Number( m.Groups[3].Value ), new Vector3( Number( xyz[0] ), Number( xyz[1] ), Number( xyz[2] ) ) - Vector3.Up * 24, links.ToArray(), Number( m.Groups[6].Value ) ) );
		}
		result.Nodes = nodes.OrderBy( n => n.Id ).ToArray();
		for ( int i = 0; i < result.Nodes.Length; i++ )
			if ( !result.indices.TryAdd( result.Nodes[i].Id, i ) )
				throw new FormatException( "Duplicate waypoint index." );
		return result;
	}
	public IEnumerable<int> Edges( int i )
	{
		if ( !Walkable( i ) )
			yield break;
		var n = Nodes[i];
		if ( (n.Flags & 0x8000) == 0 && indices.TryGetValue( n.Id + 1, out int next ) && Walkable( next ) && (Nodes[next].Flags & 0x8000) == 0 )
			yield return next;
		if ( (n.Flags & 0x4000) == 0 && indices.TryGetValue( n.Id - 1, out int previous ) && Walkable( previous ) && (Nodes[previous].Flags & 0x4000) == 0 )
			yield return previous;
		foreach ( int id in n.Neighbors )
			if ( indices.TryGetValue( id, out int link ) && Walkable( link ) )
				yield return link;
	}
	public List<int> FindPath( int start, int goal, Func<int, int, bool> canTraverse = null )
	{
		var path = new List<int>();
		if ( start < 0 || goal < 0 || start >= Nodes.Length || goal >= Nodes.Length )
			return path;
		var costs = Enumerable.Repeat( float.PositiveInfinity, Nodes.Length ).ToArray();
		var previous = Enumerable.Repeat( -1, Nodes.Length ).ToArray();
		var open = new PriorityQueue<int, float>();
		costs[start] = 0;
		open.Enqueue( start, 0 );
		var closed = new HashSet<int>();
		while ( open.TryDequeue( out int current, out _ ) )
		{
			if ( !closed.Add( current ) )
				continue;
			if ( current == goal )
			{
				for ( int p = goal; p != -1; p = previous[p] )
					path.Add( p );
				path.Reverse();
				return path;
			}
			foreach ( int next in Edges( current ) )
			{
				if ( canTraverse != null && !canTraverse( current, next ) )
					continue;
				float cost = costs[current] + Nodes[current].Position.Distance( Nodes[next].Position );
				if ( cost >= costs[next] )
					continue;
				costs[next] = cost;
				previous[next] = current;
				open.Enqueue( next, cost + Nodes[next].Position.Distance( Nodes[goal].Position ) );
			}
		}
		return path;
	}
}

/// <summary>One shared graph per imported map, with no per-waypoint scene objects.</summary>
public sealed class JediMapNavigation : Component
{
	internal static void Import( GameObject root, string mapPath, Func<string, byte[]> read )
	{
		var routeSource = "botroutes/" + mapPath[5..^4] + ".wnt";
		if ( read( routeSource ) is { Length: > 0 } routeBytes )
		{
			var text = System.Text.Encoding.UTF8.GetString( routeBytes );
			try
			{
				var route = JediBotRoute.Parse( text );
				if ( route.Nodes.Length > 0 )
				{
					var navigation = root.AddComponent<JediMapNavigation>();
					navigation.Source = routeSource;
					navigation.RouteText = text;
					Log.Info( $"Jedi Academy: {route.Nodes.Length} original bot waypoints loaded from {routeSource}." );
				}
			}
			catch ( Exception e ) { Log.Warning( $"Jedi Academy navigation {routeSource}: {e.Message}" ); }
		}
	}

	[Property, ReadOnly]
	public string Source
	{
		get; set;
	}
	[Property, Hide]
	public string RouteText
	{
		get; set;
	}
	private string parsedText;
	private JediBotRoute graph;
	public JediBotRoute Graph
	{
		get
		{
			if ( parsedText != RouteText )
			{
				parsedText = RouteText;
				try
				{
					graph = JediBotRoute.Parse( RouteText );
				}
				catch ( Exception e ) { graph = null; Log.Warning( $"Jedi Academy navigation {Source}: {e.Message}" ); }
			}
			return graph;
		}
	}
	public Vector3 Point( int index ) => WorldTransform.PointToWorld( Graph.Nodes[index].Position );
}
