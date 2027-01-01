using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Utility;

namespace Prey;

/// <summary>A sheet of fine coral: where it goes, which way it's wide, half how wide, and where along its pattern it is.</summary>
internal readonly record struct CoralStrand( Vector3[] Path, Vector3[] Side, float[] Half, float[] Along, float Row );

/// <summary>A filament: where it goes, which way that is, how thick it is, where along its pattern, and how much there is of it.</summary>
internal readonly record struct CoralTube( Vector3[] Path, Vector3[] Ahead, float[] Radius, float[] Along, float[] There, float Row );

/// <summary>Where filaments meet. The large ones shine on what's around them.</summary>
internal readonly record struct CoralKnot( Vector3 Position, float Radius, float Span, bool Large );

/// <summary>
/// Works out how coral hangs in a map: a web through the open, away from walls and floors, in which every filament
/// begins and ends on another. Here and there one of them reaches out to hold on to something. The same seed on the same
/// map always comes out the same, so each machine works it out for itself. What asks the map takes many small steps, so
/// that the game goes on meanwhile. The rest is for another thread.
/// </summary>
internal sealed class CoralPlan
{
	/// <summary>A map is looked over in this many columns each way, and closer around where it begins.</summary>
	const int Across = 25;
	const int MostSpots = 2600, MostLarge = 90;
	const float Metre = Space.Metre, SmallestCell = 3.4f * Metre, LargestCell = 75 * Metre;

	/// <summary>How much further apart the joints are for every bit further from where it began.</summary>
	const float Thinning = 0.19f;

	/// <summary>How many have to hang together to be worth keeping.</summary>
	const int FewestJoined = 3;

	/// <summary>About how many specks may drift about it all.</summary>
	const int MostMotes = 24000;
	int motes;

	/// <summary>How far from the one that was spawned it's held still, as that stands on something.</summary>
	public const float HeldAtRoot = 90;

	/// <summary>How many steps a filament has from one joint to the next.</summary>
	const int Steps = 10;

	readonly Scene scene;
	readonly Vector3 origin, shift;
	readonly int seed;
	Random random;

	/// <summary>A joint, somewhere in the open.</summary>
	sealed class Spot
	{
		public Vector3 At;

		/// <summary>About how far the next ones are, and how much room there is around it.</summary>
		public float Span, Clear;
		public float Lush;

		/// <summary>Those it hangs from or that hang from it, and those it has another way to.</summary>
		public readonly List<int> Near = new(), Also = new();
		public bool Kept = true, Still;
		public int Parent = -1, Size = 1;

		public IEnumerable<int> All => Near.Concat( Also );
	}

	/// <summary>The first is over the one that was spawned, and the second is that one itself.</summary>
	readonly List<Spot> spots = new();
	const int First = 0, Root = 1;

	readonly List<(int A, int B)> loops = new();
	readonly List<(int Spot, Vector3 At, Vector3 Normal)> holds = new();

	/// <summary>The thickest filament between two joints, from the lower number to the higher.</summary>
	readonly Dictionary<(int, int), Vector3[]> mains = new();

	/// <summary>What could move counts as well, for maps whose makers didn't say that nothing there does.</summary>
	bool loose;

	CoralMesh.Parts parts;

	/// <summary>Whether there's little enough of it for all of it to be smooth.</summary>
	bool few;

	public float Cell { get; private set; } = SmallestCell;
	public List<CoralKnot> Knots { get; } = new();
	public int Traces { get; private set; }

	/// <summary>How it hangs together, for looking into.</summary>
	public string Shape { get; private set; } = "";

	public CoralPlan( Scene scene, Vector3 origin, int seed )
	{
		(this.scene, this.origin, this.seed) = (scene, origin, seed);
		random = new Random( seed );
		shift = new Vector3( Between( 0, 5000 ), Between( 0, 5000 ), Between( 0, 5000 ) );
	}

	/// <summary>
	/// Begins the chances for one part anew. If a trace goes another way on another machine, then only that part differs.
	/// </summary>
	void Part( int kind, int number ) => random = new Random( unchecked( seed * 31 + kind * 1000003 + number * 7919 ) );

	float Between( float from, float to ) => from + (to - from) * (float)random.NextDouble();
	bool Chance( float of ) => random.NextDouble() < of;

	Vector3 AnyWay()
	{
		float z = Between( -1, 1 ), around = Between( 0, MathF.Tau ), flat = MathF.Sqrt( MathF.Max( 1 - z * z, 0 ) );
		return new Vector3( MathF.Cos( around ) * flat, MathF.Sin( around ) * flat, z );
	}

	/// <summary>Something between 0 and 1 that comes and goes, about once every 6.</summary>
	static float Wave( float x, float which ) => 0.5f + 0.27f * MathF.Sin( x + which ) + 0.23f * MathF.Sin( x * 1.73f + which * 2.1f );

	/// <summary>Only what stays where it is counts: anything else isn't in the same place on every machine.</summary>
	SceneTraceResult Trace( Vector3 from, Vector3 to )
	{
		Traces++;
		var trace = scene.Trace.Ray( from, to ).IgnoreDynamic().WithoutTags( "trigger", "player", "npc", "ragdoll", "water", "skybox", "prey_coral" );
		return (loose ? trace : trace.IgnoreKeyframed()).Run();
	}

	bool Open( Vector3 from, Vector3 to ) => !Trace( from, to ).Hit;

	/// <summary>Finds its way through the map, bit by bit. Main thread only.</summary>
	public IEnumerable<bool> Work()
	{
		foreach ( var step in FindSpots() )
			yield return step;
		if ( spots.Count < 5 )
		{
			loose = true;
			spots.Clear();
			foreach ( var step in FindSpots() )
				yield return step;
		}
		foreach ( var step in Center() )
			yield return step;
		foreach ( var step in Join() )
			yield return step;
		Prune();
		yield return true;
		foreach ( var step in Relax() )
			yield return step;
		foreach ( var step in Close() )
			yield return step;
		foreach ( var step in FindHolds() )
			yield return step;
	}

	/// <summary>How far the map goes, as far as it's solid.</summary>
	BBox Extent()
	{
		var far = new Vector3( Across * LargestCell / 2 );
		var most = new BBox( origin - far, origin + far );
		BBox? all = null;
		void Add( BBox box )
		{
			var size = box.Size;
			if ( float.IsNaN( size.x + size.y + size.z ) || size.x + size.y < Metre )
				return;
			box = new BBox( Vector3.Max( box.Mins, most.Mins ), Vector3.Min( box.Maxs, most.Maxs ) );
			if ( box.Mins.x < box.Maxs.x && box.Mins.y < box.Maxs.y && box.Mins.z <= box.Maxs.z )
				all = all?.AddBBox( box ) ?? box;
		}

		foreach ( var collider in scene.GetAllComponents<Collider>() )
		{
			if ( collider.Active && !collider.IsTrigger && (collider.Static || loose && !collider.IsDynamic && collider.GetComponentInParent<Rigidbody>() is null)
				&& !collider.Tags.HasAny( "npc", "player", "prey_coral" ) )
				Add( collider.GetWorldBounds() );
		}
		// Some maps are one whole, with no colliders but those of the things in them
		foreach ( var map in scene.GetAllComponents<MapInstance>() )
		{
			if ( map.IsLoaded )
				Add( map.Bounds );
		}
		return all ?? new BBox( origin - new Vector3( 60 * Metre ), origin + new Vector3( 60 * Metre ) );
	}

	/// <summary>Looks down through the map in columns, for every floor with room above it.</summary>
	IEnumerable<bool> FindSpots()
	{
		var extent = Extent();
		yield return true;
		Cell = Math.Clamp( MathF.Max( extent.Size.x, extent.Size.y ) / Across, SmallestCell, LargestCell );
		float top = extent.Maxs.z + 2 * Metre, bottom = extent.Mins.z - 2 * Metre;

		// It all begins over the one that was spawned
		var over = Trace( origin, origin + Vector3.Up * 12 * Metre );
		yield return true;
		float rise = over.StartedSolid ? 0 : over.Hit ? MathF.Min( over.Distance * 0.6f, 2.5f * Metre ) : 2.5f * Metre;
		spots.Add( new Spot { At = origin + Vector3.Up * rise, Span = SmallestCell, Clear = MathF.Max( rise * 0.7f, 8 ), Lush = 1, Still = true } );
		spots.Add( new Spot { At = origin, Span = SmallestCell, Clear = 8, Lush = 1, Still = true } );

		// Close together near there, and as far apart as they need to be to reach the ends of the map
		var columns = new List<(Vector3 At, float Span)>();
		float from = 0;
		for ( float span = SmallestCell; ; span *= 2 )
		{
			bool last = span * 1.5f >= Cell;
			if ( last )
				span = Cell;
			float to = last ? float.MaxValue : span * 2 / Thinning;
			var least = Vector3.Max( extent.Mins, origin - new Vector3( MathF.Min( to, 1e6f ) ) );
			var most = Vector3.Min( extent.Maxs, origin + new Vector3( MathF.Min( to, 1e6f ) ) );
			int nx = (int)MathF.Ceiling( (most.x - least.x) / span ), ny = (int)MathF.Ceiling( (most.y - least.y) / span );
			for ( int y = 0; y < ny; y++ )
			for ( int x = 0; x < nx; x++ )
			{
				var at = least.WithZ( 0 ) + new Vector3( x + Between( 0.15f, 0.85f ), y + Between( 0.15f, 0.85f ), 0 ) * span;
				float away = at.Distance( origin.WithZ( 0 ) );
				if ( away >= from && away < to )
					columns.Add( (at, span) );
			}
			yield return true;
			if ( last )
				break;
			from = to;
		}
		var mixed = columns.ToArray();
		random.Shuffle( mixed );
		mixed = mixed.OrderBy( x => x.Span ).ToArray();

		for ( int column = 0; column < mixed.Length; column++ )
		{
			Part( 1, column );
			var (at, span) = mixed[column];
			float z = top, through = 1.5f * Metre, sky = MathF.Max( 40 * Metre, span * 1.6f );
			for ( int level = 0; level < 5 && z > bottom && spots.Count < MostSpots; level++ )
			{
				var floor = Trace( at.WithZ( z ), at.WithZ( bottom ) );
				yield return true;
				if ( floor.StartedSolid )
				{
					// Inside something: out through the bottom of it, which may be a long way down
					z -= through;
					through *= 1.7f;
					level--;
					if ( z <= bottom )
						break;
					continue;
				}
				if ( !floor.Hit )
					break;
				z = floor.HitPosition.z - 0.4f * Metre;
				through = 1.5f * Metre;
				if ( floor.Normal.z < 0.4f )
					continue;

				var above = Trace( floor.HitPosition + Vector3.Up * 4, floor.HitPosition + Vector3.Up * sky );
				float room = above.Hit ? above.Distance : sky;
				if ( above.StartedSolid || room < 1.9f * Metre )
					continue;
				float slow = Noise.Perlin( (at.x + shift.x) / (span * 0.09f), (at.y + shift.y) / (span * 0.09f) );
				float wave = (slow + Between( 0, 1 )) / 2;
				// Over people's heads, more or less, and higher the further apart they are
				float high = above.Hit && room < 5 * Metre ? room * (0.42f + 0.4f * wave) : 2.1f * Metre + span * (0.05f + 0.85f * wave);
				for ( int layer = 0; layer < 3; layer++ )
				{
					if ( layer == 0 )
						high = MathF.Min( high, room * 0.75f );
					else if ( high > room - span * 0.35f )
						break;
					var p = (at + shift + Vector3.Up * high) / (Cell * 0.055f);
					spots.Add( new Spot { At = floor.HitPosition + Vector3.Up * high, Span = span, Clear = MathF.Min( high, room - high ), Lush = Noise.Perlin( p.x, p.y, p.z ) * 0.25f + Between( 0, 0.75f ) } );
					if ( !Chance( 0.36f ) )
						break;
					high += span * Between( 0.7f, 1.2f );
				}
			}
		}
	}

	/// <summary>Moves each one away from what's beside it, to the middle of the room, the passage or the door it's in.</summary>
	IEnumerable<bool> Center()
	{
		for ( int i = 0; i < spots.Count; i++ )
		{
			var spot = spots[i];
			if ( spot.Still )
				continue;
			Part( 5, i );
			float turn = Between( 0, MathF.PI / 2 ), far = Math.Clamp( spot.Span * 0.8f, 2 * Metre, 14 * Metre );
			var push = Vector3.Zero;
			for ( int a = 0; a < 2; a++ )
			{
				var way = new Vector3( MathF.Cos( turn + a * MathF.PI / 2 ), MathF.Sin( turn + a * MathF.PI / 2 ), 0 );
				float one = Room( spot.At, way * far ), other = Room( spot.At, -way * far );
				yield return true;
				float shift = (one - other) * 0.42f;
				push += way * shift;
				spot.Clear = MathF.Min( spot.Clear, MathF.Min( one - shift, other + shift ) );
			}
			if ( push.Length > 6 && Open( spot.At, spot.At + push * 1.1f ) )
				spot.At += push;
			spot.Clear = MathF.Max( spot.Clear, 6 );
		}
	}

	float Room( Vector3 at, Vector3 way )
	{
		var hit = Trace( at, at + way );
		return hit.StartedSolid ? 0 : hit.Hit ? hit.Distance : way.Length;
	}

	/// <summary>Joins them all into one, by the shortest ways there are. What's round a corner is joined by way of that corner.</summary>
	IEnumerable<bool> Join()
	{
		spots[First].Near.Add( Root );
		spots[Root].Near.Add( First );

		float size = Cell * 2.1f;
		var cells = new Dictionary<(int, int), List<int>>();
		(int, int) CellOf( Vector3 at ) => ((int)MathF.Floor( at.x / size ), (int)MathF.Floor( at.y / size ));
		for ( int i = 0; i < spots.Count; i++ )
		{
			if ( i == Root )
				continue;
			var key = CellOf( spots[i].At );
			if ( !cells.TryGetValue( key, out var list ) )
				cells[key] = list = new List<int>();
			list.Add( i );
		}

		Part( 2, 0 );
		var edges = new List<(float Worth, int A, int B)>();
		for ( int i = 0; i < spots.Count; i++ )
		{
			if ( i == Root )
				continue;
			var (x, y) = CellOf( spots[i].At );
			for ( int dx = -1; dx <= 1; dx++ )
			for ( int dy = -1; dy <= 1; dy++ )
			{
				if ( !cells.TryGetValue( (x + dx, y + dy), out var others ) )
					continue;
				foreach ( int j in others )
				{
					float away = j <= i ? 0 : spots[i].At.Distance( spots[j].At ), span = MathF.Max( spots[i].Span, spots[j].Span );
					if ( j > i && away < span * 2.1f )
						edges.Add( (away * Between( 0.75f, 1.25f ), i, j) );
				}
			}
			yield return true;
		}
		edges.Sort( ( a, b ) => a.Worth.CompareTo( b.Worth ) );
		yield return true;

		var group = Enumerable.Range( 0, spots.Count ).ToList();
		int GroupOf( int i )
		{
			while ( group[i] != i )
				i = group[i] = group[group[i]];
			return i;
		}
		void Link( int a, int b )
		{
			group[GroupOf( a )] = GroupOf( b );
			spots[a].Near.Add( b );
			spots[b].Near.Add( a );
		}
		group[Root] = First;

		var blocked = new List<(int A, int B)>();
		foreach ( var (_, a, b) in edges )
		{
			if ( GroupOf( a ) == GroupOf( b ) )
				continue;
			bool open = Open( spots[a].At, spots[b].At );
			yield return true;
			if ( open )
				Link( a, b );
			else
				blocked.Add( (a, b) );
		}

		// Through doors and round corners
		int tries = 15000;
		for ( int e = 0; e < blocked.Count && tries > 0; e++ )
		{
			var (a, b) = blocked[e];
			if ( GroupOf( a ) == GroupOf( b ) )
				continue;
			Part( 6, e );
			Spot one = spots[a], two = spots[b];
			var way = two.At - one.At;
			var beside = way.Cross( Vector3.Up ).Normal;
			for ( int i = 0; i < 40; i++, tries-- )
			{
				var by = one.At + way * Between( 0.25f, 0.75f ) + beside * way.Length * Between( -0.8f, 0.8f ) + Vector3.Up * way.Length * Between( -0.4f, 0.3f );
				bool open = Open( one.At, by ) && Open( by, two.At );
				yield return true;
				if ( !open )
					continue;
				int number = spots.Count;
				float span = MathF.Min( one.Span, two.Span );
				spots.Add( new Spot { At = by, Span = span, Clear = span * 0.08f, Lush = MathF.Max( one.Lush, two.Lush ), Still = true } );
				group.Add( number );
				Link( a, number );
				Link( number, b );
				break;
			}
		}

		// Bits that hang on nothing else. A room that's closed off has a web of its own
		var sizes = Enumerable.Range( 0, spots.Count ).GroupBy( GroupOf ).ToDictionary( x => x.Key, x => x.Count() );
		for ( int i = 0; i < spots.Count; i++ )
			spots[i].Kept = GroupOf( i ) == GroupOf( First ) || sizes[GroupOf( i )] >= FewestJoined;
		var kept = sizes.Where( x => x.Key == GroupOf( First ) || x.Value >= FewestJoined ).ToArray();
		Shape = $"{spots.Count} joints in {kept.Length} webs, {sizes[GroupOf( First )] * 100 / Math.Max( spots.Count, 1 )}% in the first, {spots.Count - kept.Sum( x => x.Value )} left out";
	}

	/// <summary>A few of the ends that stick out are left away, here and there.</summary>
	void Prune()
	{
		var ranked = spots.Where( x => x.Kept ).Select( x => x.Lush ).OrderBy( x => x ).ToArray();
		float bare = ranked.Length == 0 ? 0 : ranked[(int)(ranked.Length * 0.06f)];
		var ends = new Queue<int>( Enumerable.Range( 0, spots.Count ).Where( x => spots[x].Near.Count <= 1 ) );
		while ( ends.TryDequeue( out int i ) )
		{
			var spot = spots[i];
			if ( !spot.Kept || spot.Lush >= bare || i is First or Root )
				continue;
			spot.Kept = false;
			foreach ( int j in spot.Near )
			{
				spots[j].Near.Remove( i );
				if ( spots[j].Near.Count <= 1 )
					ends.Enqueue( j );
			}
			spot.Near.Clear();
		}
	}

	/// <summary>Pulls each one towards those it's joined to, as they would if they hung on each other.</summary>
	IEnumerable<bool> Relax()
	{
		foreach ( var spot in spots )
		{
			if ( !spot.Kept || spot.Still || spot.Near.Count < 2 || spot.Clear < spot.Span * 0.25f )
				continue;
			var middle = Vector3.Zero;
			foreach ( int j in spot.Near )
				middle += spots[j].At / spot.Near.Count;
			var to = spot.At + (middle - spot.At) * 0.35f;
			if ( Open( spot.At, to ) )
				spot.At = to;
			yield return true;
		}
	}

	/// <summary>More ways between those that are near each other, so that it's a web rather than a tree.</summary>
	IEnumerable<bool> Close()
	{
		var cells = new Dictionary<(int, int), List<int>>();
		float size = Cell * 1.5f;
		(int, int) CellOf( Vector3 at ) => ((int)MathF.Floor( at.x / size ), (int)MathF.Floor( at.y / size ));
		for ( int i = 0; i < spots.Count; i++ )
		{
			if ( !spots[i].Kept || i == Root )
				continue;
			var key = CellOf( spots[i].At );
			if ( !cells.TryGetValue( key, out var list ) )
				cells[key] = list = new List<int>();
			list.Add( i );
		}

		// Not beside one that's there already
		bool Apart( int a, int b )
		{
			var way = (spots[b].At - spots[a].At).Normal;
			foreach ( int j in spots[a].All )
			{
				if ( j == b || (spots[j].At - spots[a].At).Normal.Dot( way ) > 0.75f )
					return false;
			}
			return true;
		}

		var found = new List<(float Away, int B)>();
		for ( int i = 0; i < spots.Count; i++ )
		{
			var spot = spots[i];
			if ( !spot.Kept || i == Root )
				continue;
			Part( 7, i );
			found.Clear();
			var (x, y) = CellOf( spot.At );
			for ( int dx = -1; dx <= 1; dx++ )
			for ( int dy = -1; dy <= 1; dy++ )
			{
				if ( !cells.TryGetValue( (x + dx, y + dy), out var others ) )
					continue;
				foreach ( int j in others )
				{
					float away = spot.At.Distance( spots[j].At );
					if ( j != i && away < MathF.Max( spot.Span, spots[j].Span ) * 1.6f && away > spot.Span * 0.3f )
						found.Add( (away, j) );
				}
			}
			found.Sort( ( a, b ) => a.Away.CompareTo( b.Away ) );
			// An end always goes on to somewhere, if it can
			int more = spot.Near.Count <= 1 ? 2 : Chance( 0.55f ) ? 1 : 0, looks = 6;
			foreach ( var (_, j) in found )
			{
				if ( more == 0 || looks == 0 || spot.Near.Count + spot.Also.Count >= 5 )
					break;
				if ( spots[j].Near.Count + spots[j].Also.Count >= 5 || !Apart( i, j ) || !Apart( j, i ) )
					continue;
				looks--;
				bool open = Open( spot.At, spots[j].At );
				yield return true;
				if ( !open )
					continue;
				loops.Add( (Math.Min( i, j ), Math.Max( i, j )) );
				spot.Also.Add( j );
				spots[j].Also.Add( i );
				more--;
			}
		}
	}

	/// <summary>What it holds on to: a few places on walls, ceilings and floors.</summary>
	IEnumerable<bool> FindHolds()
	{
		for ( int i = 0; i < spots.Count; i++ )
		{
			var spot = spots[i];
			if ( !spot.Kept || i is First or Root )
				continue;
			Part( 4, i );
			int wanted = spot.Near.Count + spot.Also.Count <= 1 ? 2 : Chance( 0.4f ) ? 1 : 0;
			float reach = MathF.Max( spot.Span * 1.5f, 5 * Metre );
			for ( int look = 0; look < 4 && wanted > 0; look++ )
			{
				float which = Between( 0, 1 );
				var way = (AnyWay() * 0.8f + (which < 0.35f ? Vector3.Down : which < 0.7f ? Vector3.Up : Vector3.Zero)).Normal;
				var hit = Trace( spot.At, spot.At + way * reach );
				yield return true;
				if ( !hit.Hit || hit.StartedSolid || hit.Distance < 0.6f * Metre || hit.Normal.Dot( way ) > -0.45f )
					continue;
				holds.Add( (i, hit.HitPosition, hit.Normal) );
				wanted--;
			}
		}
	}

	/// <summary>Makes it all, once it's known where it goes. Any thread.</summary>
	public List<CoralMesh.Chunk> Build()
	{
		parts = new CoralMesh.Parts( SmallestCell, 14 * Metre );
		few = spots.Count( x => x.Kept ) < 900;
		parts.Pin( origin, HeldAtRoot );
		foreach ( var hold in holds )
			parts.Pin( hold.At, 60 );
		Streams();
		for ( int i = 0; i < loops.Count; i++ )
		{
			Part( 8, i );
			Stream( new List<int> { loops[i].A, loops[i].B }, 1, true );
		}
		Webs();
		for ( int i = 0; i < holds.Count; i++ )
		{
			Part( 9, i );
			Hold( spots[holds[i].Spot], holds[i].At, holds[i].Normal );
		}
		Meet();
		Shape += $", {loops.Count} loops, {holds.Count} holds, {motes} motes";
		return parts.Finish();
	}

	/// <summary>The tree as long streams, each through as many joints as it can.</summary>
	void Streams()
	{
		var visited = new bool[spots.Count];
		for ( int start = 0; start < spots.Count; start++ )
		{
			if ( visited[start] || !spots[start].Kept || spots[start].Near.Count == 0 )
				continue;

			// How much hangs on each, from the outside in
			var order = new List<int> { start };
			visited[start] = true;
			for ( int i = 0; i < order.Count; i++ )
			{
				foreach ( int next in spots[order[i]].Near )
				{
					if ( visited[next] )
						continue;
					visited[next] = true;
					spots[next].Parent = order[i];
					order.Add( next );
				}
			}
			for ( int i = order.Count - 1; i > 0; i-- )
				spots[spots[order[i]].Parent].Size += spots[order[i]].Size;

			Part( 3, start );
			var heads = new Stack<(int From, int To)>();
			heads.Push( (-1, start) );
			while ( heads.TryPop( out var head ) )
			{
				var way = new List<int>();
				if ( head.From >= 0 )
					way.Add( head.From );
				int size = head.To == Root ? 14 : spots[head.To].Size;
				for ( int at = head.To; at >= 0; )
				{
					way.Add( at );
					int parent = spots[at].Parent, main = -1;
					foreach ( int next in spots[at].Near )
					{
						if ( next != parent && (main < 0 || spots[next].Size > spots[main].Size) )
							main = next;
					}
					foreach ( int next in spots[at].Near )
					{
						if ( next != parent && next != main )
							heads.Push( (at, next) );
					}
					at = main;
				}
				if ( way.Count > 1 )
					Stream( way, size, false );
			}
		}
	}

	/// <summary>How thick the thickest filament is, for how far apart its joints are.</summary>
	const float Thick = 0.0062f;

	/// <summary>How far filaments stray from each other, likewise.</summary>
	const float Stray = 0.15f;

	/// <summary>How much of what it would like there's room for around a joint.</summary>
	static float Fits( Spot spot ) => Math.Clamp( spot.Clear / (spot.Span * 0.3f), 0.12f, 1 );

	/// <summary>Several filaments that wind about each other, and come together at every joint.</summary>
	void Stream( List<int> way, int size, bool loop )
	{
		int count = (way.Count - 1) * Steps + 1;
		var line = Smooth( way.Select( x => spots[x].At ).ToArray(), Steps );
		var span = new float[count];
		var fits = new float[count];
		var apart = new float[count];
		var one = new Vector3[count];
		var two = new Vector3[count];
		var across = Vector3.Zero;
		for ( int i = 0; i < count; i++ )
		{
			Spot a = spots[way[i / Steps]], b = spots[way[Math.Min( i / Steps + 1, way.Count - 1 )]];
			float t = (float)(i % Steps) / Steps;
			span[i] = MathX.Lerp( a.Span, b.Span, t );
			fits[i] = MathX.Lerp( Fits( a ), Fits( b ), t );
			// Between those that are close to each other there isn't much room to stray
			apart[i] = MathF.Pow( MathF.Sin( MathF.PI * t ), 0.75f ) * MathF.Min( a.At.Distance( b.At ) * 1.3f / span[i], 1 );
			var ahead = (line[Math.Min( i + 1, count - 1 )] - line[Math.Max( i - 1, 0 )]).Normal;
			across = Beside( across, ahead );
			(one[i], two[i]) = (across, ahead.Cross( across ));
		}

		// It wanders, but not at the joints
		float lost = Between( 0, 1000 );
		for ( int i = 0; i < count; i++ )
			line[i] += (one[i] * (Wave( i * 0.45f, lost ) - 0.5f) + two[i] * (Wave( i * 0.4f, lost + 50 ) - 0.5f)) * span[i] * 0.3f * fits[i] * apart[i];

		float fat = MathF.Min( 1 + 0.17f * MathF.Log2( MathF.Max( size, 1 ) ), 2.1f ) * (loop ? 0.75f : 1);
		// Those far from where it began are less often seen from near by
		bool far = !few && line[count / 2].Distance( origin ) > 150 * Metre;
		int filaments = loop ? 3 : Math.Clamp( 3 + (int)(MathF.Log2( MathF.Max( size, 1 ) ) / 2.2f), 3, far ? 4 : 6 );
		bool ends = spots[way[^1]].Near.Count + spots[way[^1]].Also.Count <= 1 && way[^1] != Root;
		var paths = new Vector3[filaments][];
		for ( int f = 0; f < filaments; f++ )
		{
			float turn = Between( 0, MathF.Tau ), twist = Between( 0.08f, 0.26f ) * (Chance( 0.5f ) ? 1 : -1), which = Between( 0, 1000 );
			float strays = f == 0 ? 0.3f : Between( 0.6f, 1.15f ), thick = Thick * fat * (f == 0 ? 1 : Between( 0.26f, 0.55f ));
			var path = paths[f] = new Vector3[count];
			var radius = new float[count];
			for ( int i = 0; i < count; i++ )
			{
				float middle = MathF.Abs( (float)(i % Steps) / Steps * 2 - 1 );
				float angle = turn + i * twist + (Wave( i * 0.32f, which ) - 0.5f) * 3;
				float off = span[i] * Stray * fits[i] * strays * (0.04f + 0.96f * apart[i]) * (0.4f + 1.1f * Wave( i * 0.42f, which + 30 ));
				path[i] = line[i] + (one[i] * MathF.Cos( angle ) + two[i] * MathF.Sin( angle )) * off;
				radius[i] = span[i] * thick * (0.6f + middle * middle * middle) * (0.7f + 0.6f * Wave( i * 1.1f, which + 60 ));
				if ( ends )
					radius[i] *= MathF.Min( (count - 1 - i) / 6f, 1 );
			}
			// Now and then a thin one doesn't quite hold
			var breaks = new List<int>();
			for ( int part = 0; f > 1 && part < way.Count - 1; part++ )
			{
				if ( Chance( 0.13f ) )
					breaks.Add( part * Steps + random.Next( 3, Steps - 3 ) );
			}
			int from = 0;
			foreach ( int at in breaks )
			{
				radius[at] = radius[at + 1] = 0;
				radius[at - 1] *= 0.6f;
				radius[at + 2] *= 0.6f;
				AddTube( path[from..(at + 1)], radius[from..(at + 1)], span[at], true );
				from = at + 1;
			}
			AddTube( path[from..], radius[from..], span[from], f > (far ? 0 : 1), from == 0 ? span : null );
		}

		for ( int part = 0; part < way.Count - 1; part++ )
		{
			int a = way[part], b = way[part + 1], from = part * Steps;
			var main = paths[0][from..(from + Steps + 1)];
			if ( a > b )
				Array.Reverse( main );
			mains[(Math.Min( a, b ), Math.Max( a, b ))] = main;

			// From one filament to another
			for ( int link = 0; link < (loop ? 1 : 2); link++ )
			{
				int f = random.Next( filaments ), g = (f + random.Next( 1, filaments )) % filaments, i = from + random.Next( 2, Steps - 4 ), j = i + random.Next( 2, 4 );
				Bridge( paths[f][i], paths[f][i + 1] - paths[f][i - 1], paths[g][j], paths[g][j + 1] - paths[g][j - 1], span[i] * Thick * Between( 0.2f, 0.36f ), span[i] );
			}
		}

		// Veils, that are only just there
		int sheets = loop || far ? 1 : 2;
		for ( int s = 0; s < sheets; s++ )
		{
			float roll = Between( 0, MathF.Tau ), rolls = Between( 0.05f, 0.16f ) * (Chance( 0.5f ) ? 1 : -1), which = Between( 0, 1000 );
			var side = new Vector3[count];
			var half = new float[count];
			for ( int i = 0; i < count; i++ )
			{
				float angle = roll + i * rolls;
				side[i] = one[i] * MathF.Cos( angle ) + two[i] * MathF.Sin( angle );
				half[i] = span[i] * 0.26f * fits[i] * (0.55f + 0.8f * Wave( i * 0.5f, which )) * MathF.Min( MathF.Min( i, count - 1 - i ) / 4f, 1 );
			}
			AddSheet( line, side, half, span );
		}

		// And what drifts about it. What's far apart has no more of it, but larger
		float share = MathF.Min( MostMotes / (float)(Steps * 2 * Math.Max( spots.Count( x => x.Kept ) + loops.Count, 1 )), 1 );
		for ( int i = 0; i < count - 1; i++ )
		{
			for ( int m = 0; m < (far ? 1 : 2); m++ )
			{
				if ( !Chance( share ) )
					continue;
				float room = span[i] * fits[i];
				motes++;
				parts.AddMote( line[i] + AnyWay() * room * Between( 0.04f, 0.26f ), MathF.Max( span[i] * Between( 0.002f, 0.0055f ), 0.35f ), MathF.Min( room * Between( 0.04f, 0.12f ), 60 ), Between( 0, 1 ), span[i] );
			}
		}
	}

	/// <summary>A way across, as near as can be to the last one.</summary>
	internal static Vector3 Beside( Vector3 last, Vector3 ahead )
	{
		var across = last - ahead * last.Dot( ahead );
		if ( across.Length < 0.1f )
			across = ahead.Cross( MathF.Abs( ahead.z ) > 0.9f ? Vector3.Forward : Vector3.Up );
		return across.Normal;
	}

	/// <summary>Cuts what's long into pieces, so that one that's out of sight needn't be drawn.</summary>
	void AddTube( Vector3[] path, float[] radius, float span, bool fine, float[] spans = null )
	{
		int count = path.Length;
		if ( count < 2 )
			return;
		int longest = Steps * 2;
		float away = few ? 0 : path[count / 2].Distance( origin );
		float straight = away < 32 * Metre ? 0.993f : away < 70 * Metre ? 0.96f : 0.85f;
		for ( int pass = 0; pass < (away < 32 * Metre ? 2 : 1) && Sharpest( path ) < straight; pass++ )
		{
			// Rounder, where that's seen
			path = Smooth( path, 2 );
			radius = Halfway( radius );
			spans = spans is null ? null : Halfway( spans );
			count = path.Length;
			longest *= 2;
		}
		var ahead = new Vector3[count];
		var along = new float[count];
		var there = new float[count];
		along[0] = Between( 0, 1 );
		float row = Between( 0, 1 );
		float least = MathF.Max( span * 0.0024f, 0.25f );
		for ( int i = 0; i < count; i++ )
		{
			ahead[i] = (path[Math.Min( i + 1, count - 1 )] - path[Math.Max( i - 1, 0 )]).Normal;
			if ( i > 0 )
				along[i] = along[i - 1] + path[i].Distance( path[i - 1] ) / (0.55f * (spans?[i] ?? span));
			if ( radius[i] > 0 )
				radius[i] = MathF.Max( radius[i], least );
			// It comes from nothing and goes to nothing
			float left = MathF.Min( i, count - 1 - i ) / MathF.Min( (count - 1) * 0.3f, longest * 0.2f );
			there[i] = CoralMesh.Loose( left, 1 );
		}
		for ( int from = 0; from < count - 1; from += longest )
		{
			var part = from..(Math.Min( from + longest, count - 1 ) + 1);
			parts.Add( new CoralTube( path[part], ahead[part], radius[part], along[part], there[part], row ), spans?[(from + Math.Min( from + longest, count - 1 )) / 2] ?? span, fine );
		}
	}

	/// <summary>How far it goes on the same way at its sharpest bend: 1 is straight on.</summary>
	static float Sharpest( Vector3[] path )
	{
		float least = 1;
		for ( int i = 1; i < path.Length - 1; i++ )
			least = MathF.Min( least, (path[i] - path[i - 1]).Normal.Dot( (path[i + 1] - path[i]).Normal ) );
		return least;
	}

	/// <summary>With one more between every two.</summary>
	static float[] Halfway( float[] values )
	{
		var all = new float[values.Length * 2 - 1];
		for ( int i = 0; i < all.Length; i++ )
			all[i] = (values[i / 2] + values[(i + 1) / 2]) / 2;
		return all;
	}

	void AddSheet( Vector3[] path, Vector3[] side, float[] half, float[] span )
	{
		int longest = Steps * 2;
		if ( few || path[path.Length / 2].Distance( origin ) < 40 * Metre )
		{
			// Rounder, where that's seen
			(path, side, half, span) = (Smooth( path, 2 ), Smooth( side, 2 ), Halfway( half ), Halfway( span ));
			longest *= 2;
		}
		var along = new float[path.Length];
		along[0] = Between( 0, 1 );
		float row = Between( 0, 1 );
		// The pattern is a bit longer than it's wide
		for ( int i = 1; i < path.Length; i++ )
			along[i] = along[i - 1] + path[i].Distance( path[i - 1] ) / (span[i] * 0.75f);
		for ( int from = 0; from < path.Length - 1; from += longest )
		{
			var part = from..(Math.Min( from + longest, path.Length - 1 ) + 1);
			parts.Add( new CoralStrand( path[part], side[part], half[part], along[part], row ), span[(from + Math.Min( from + longest, path.Length - 1 )) / 2] );
		}
	}

	/// <summary>A thin filament that leaves one and joins another, thicker where it does.</summary>
	void Bridge( Vector3 from, Vector3 leaves, Vector3 to, Vector3 arrives, float thick, float span, int steps = 6 )
	{
		float length = from.Distance( to );
		if ( length < 1 )
			return;
		Vector3 b = from + leaves.Normal * length * 0.4f, c = to - arrives.Normal * length * 0.4f;
		var path = new Vector3[steps + 1];
		var radius = new float[steps + 1];
		for ( int i = 0; i <= steps; i++ )
		{
			float t = (float)i / steps, middle = t * 2 - 1;
			path[i] = Bend( from, b, c, to, t );
			radius[i] = thick * (0.7f + 1.1f * middle * middle);
		}
		AddTube( path, radius, span, true );
	}

	internal static Vector3 Bend( Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t )
	{
		float u = 1 - t;
		return a * (u * u * u) + b * (3 * u * u * t) + c * (3 * u * t * t) + d * (t * t * t);
	}

	/// <summary>Across the corners, from one way out of a joint to the next.</summary>
	void Webs()
	{
		for ( int i = 0; i < spots.Count; i++ )
		{
			var spot = spots[i];
			if ( !spot.Kept || i == Root || spot.Still && i != First )
				continue;
			var ways = spot.All.Where( x => spots[x].Kept ).ToArray();
			if ( ways.Length < 2 )
				continue;
			Part( 10, i );
			random.Shuffle( ways );
			int most = Math.Min( ways.Length, 4 );
			for ( int w = 0; w < most; w++ )
			{
				if ( Main( i, ways[w] ) is not { } one || Main( i, ways[(w + 1) % ways.Length] ) is not { } two )
					continue;
				for ( int thread = 0; thread < (few || spot.At.Distance( origin ) < 150 * Metre ? 2 : 1); thread++ )
				{
					int a = random.Next( 1, 5 ) + thread, b = Math.Clamp( a + random.Next( -1, 2 ), 1, 6 );
					Vector3 from = one[a], to = two[b], middle = (from + to) / 2;
					// Straight across from what goes the other way would lie on top of it
					if ( (from - spot.At).Normal.Dot( (to - spot.At).Normal ) < -0.85f )
						break;
					var sag = (spot.At - middle) * Between( 0.3f, 0.75f ) + AnyWay() * spot.Span * 0.03f;
					Bridge( from, middle + sag - from, to, to - middle - sag, spot.Span * Thick * Between( 0.2f, 0.42f ), spot.Span, 8 );
				}
				if ( ways.Length == 2 )
					break;
			}
		}
	}

	/// <summary>The thickest filament from one joint to another, in that order.</summary>
	Vector3[] Main( int from, int to )
	{
		if ( !mains.TryGetValue( (Math.Min( from, to ), Math.Max( from, to )), out var path ) )
			return null;
		if ( from < to )
			return path;
		path = path.ToArray();
		Array.Reverse( path );
		return path;
	}

	/// <summary>Reaches out to something, and spreads out only just before it gets there.</summary>
	void Hold( Spot spot, Vector3 to, Vector3 normal )
	{
		const int steps = 12;
		float length = spot.At.Distance( to ), span = MathF.Min( spot.Span, length * 1.5f );
		var ways = spot.All.Where( x => spots[x].Kept ).ToArray();
		var leaves = ways.Length > 0 ? (spot.At - spots[ways[random.Next( ways.Length )]].At).Normal : AnyWay();
		Vector3 b = spot.At + (leaves + (to - spot.At).Normal).Normal * length * 0.35f, c = to + (normal + AnyWay() * 0.25f).Normal * length * 0.4f;
		int filaments = random.Next( 2, 4 );
		Vector3[] first = null;
		for ( int f = 0; f < filaments; f++ )
		{
			float which = Between( 0, 1000 ), thick = span * Thick * (f == 0 ? 0.8f : Between( 0.25f, 0.45f ));
			var path = new Vector3[steps + 1];
			var radius = new float[steps + 1];
			var across = Vector3.Zero;
			for ( int i = 0; i <= steps; i++ )
			{
				float t = (float)i / steps, middle = t * 2 - 1;
				var ahead = (Bend( spot.At, b, c, to, MathF.Min( t + 0.05f, 1 ) ) - Bend( spot.At, b, c, to, MathF.Max( t - 0.05f, 0 ) )).Normal;
				across = Beside( across, ahead );
				float angle = which + i * 0.4f, off = span * 0.09f * Fits( spot ) * MathF.Sin( MathF.PI * t ) * Wave( i * 0.6f, which );
				path[i] = Bend( spot.At, b, c, to, t ) + (across * MathF.Cos( angle ) + ahead.Cross( across ) * MathF.Sin( angle )) * off;
				radius[i] = thick * (0.6f + MathF.Abs( middle * middle * middle )) * (0.7f + 0.6f * Wave( i * 1.1f, which ));
			}
			first ??= path;
			AddTube( path, radius, span, f > 0 );
		}

		int roots = random.Next( 3, 6 );
		float begins = Between( 0, MathF.Tau ), spread = Math.Clamp( length * 0.09f, 0.1f * Metre, 1.6f * Metre );
		var one = Beside( Vector3.Zero, normal );
		var two = normal.Cross( one );
		for ( int r = 0; r < roots; r++ )
		{
			float angle = begins + MathF.Tau * (r + Between( 0, 0.5f )) / roots;
			var out_ = (one * MathF.Cos( angle ) + two * MathF.Sin( angle )) * spread * Between( 0.6f, 1.2f );
			var from = first[steps - random.Next( 2, 4 )];
			float high = MathF.Max( (from - to).Dot( normal ), 1 );
			Bridge( from, first[steps] - from, to + out_ - normal, -normal * high * 0.5f + out_ * 0.6f, span * Thick * Between( 0.25f, 0.4f ), span );
		}
	}

	/// <summary>Where many meet, the largest first.</summary>
	void Meet()
	{
		var ranked = Enumerable.Range( 0, spots.Count ).Where( x => x != Root && spots[x].Kept && (x == First || spots[x].Near.Count + spots[x].Also.Count >= 3) )
			.OrderByDescending( x => x == First ? 2 : spots[x].Lush + (spots[x].Near.Count + spots[x].Also.Count) * 0.05f ).ToArray();
		int large = 0;
		foreach ( int i in ranked )
		{
			var spot = spots[i];
			Part( 11, i );
			float radius = spot.Span * Thick * Between( 1.8f, 2.4f );
			bool one = large < MostLarge && !spot.Still | i == First && Knots.All( x => x.Position.Distance( spot.At ) > MathF.Max( spot.Span, x.Span ) * 2.2f );
			if ( one )
			{
				large++;
				radius = MathF.Min( spot.Span * Between( 0.022f, 0.036f ), spot.Clear * 0.5f );
				Knots.Add( new CoralKnot( spot.At, radius, spot.Span, true ) );
				Rays( i, radius );
			}
			parts.Add( new CoralKnot( spot.At, radius, spot.Span, one ), Between( 0, 1 ) );
		}
	}

	/// <summary>Short filaments all around a large joint, back to those that lead away from it if there are any.</summary>
	void Rays( int joint, float radius )
	{
		const int steps = 7;
		var spot = spots[joint];
		var ways = spot.All.Where( x => spots[x].Kept ).ToArray();
		for ( int r = 0; r < 12; r++ )
		{
			var way = AnyWay();
			float length = MathF.Min( spot.Span * Between( 0.12f, 0.3f ), MathF.Max( spot.Clear * 0.9f, radius * 1.5f ) );
			if ( r % 3 != 0 && ways.Length > 0 && Main( joint, ways[random.Next( ways.Length )] ) is { } main )
			{
				int to = random.Next( 2, 6 );
				Bridge( spot.At, way, main[to], main[to + 1] - main[to - 1], spot.Span * Thick * Between( 0.25f, 0.5f ), spot.Span, steps );
				continue;
			}
			var bend = AnyWay() * length * 0.35f;
			var path = new Vector3[steps + 1];
			var thick = new float[steps + 1];
			for ( int i = 0; i <= steps; i++ )
			{
				float t = (float)i / steps;
				path[i] = spot.At + way * length * t + bend * t * t;
				thick[i] = radius * 0.4f * (1 - t) * (1 - t);
			}
			AddTube( path, thick, spot.Span, true );
		}
	}

	/// <summary>A curve through points.</summary>
	static Vector3[] Smooth( IReadOnlyList<Vector3> points, int steps )
	{
		var line = new Vector3[(points.Count - 1) * steps + 1];
		for ( int i = 0; i < points.Count - 1; i++ )
		{
			Vector3 b = points[i], c = points[i + 1], a = i > 0 ? points[i - 1] : b - (c - b), d = i + 2 < points.Count ? points[i + 2] : c + (c - b);
			for ( int s = 0; s <= steps; s++ )
			{
				float t = (float)s / steps, t2 = t * t, t3 = t2 * t;
				line[i * steps + s] = 0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t2 + (3 * b - a - 3 * c + d) * t3);
			}
		}
		return line;
	}
}
