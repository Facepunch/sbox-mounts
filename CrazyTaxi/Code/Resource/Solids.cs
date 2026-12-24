using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>
/// Shapes for the models one spawns by hand. The game has a single box or ball for each; here people stand on them, sit in
/// them and throw them about, so they're made of several convex solids that follow the model.
/// </summary>
static class Solids
{
	/// <summary>The triangles of a model, in engine space.</summary>
	public static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Triangles( DcModel model ) =>
		model.Meshes.SelectMany( m => m.Triangles ).Select( t => (Conv.Position( t.A.Position ), Conv.Position( t.B.Position ), Conv.Position( t.C.Position )) );

	public static List<Vector3> Points( IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> triangles ) =>
		triangles.SelectMany( t => new[] { t.A, t.B, t.C } ).Distinct().ToList();

	/// <summary>One solid for each part that hangs together: a barrel of a stack, a table's top, a chair's leg.</summary>
	public static List<List<Vector3>> Parts( List<(Vector3 A, Vector3 B, Vector3 C)> triangles, int most = 32 )
	{
		// Corners in the same place belong together
		var index = new Dictionary<Vector3Int, int>();
		var points = new List<Vector3>();
		var parent = new List<int>();
		int Root( int i ) { while ( parent[i] != i ) i = parent[i] = parent[parent[i]]; return i; }
		int Corner( Vector3 p )
		{
			var key = new Vector3Int( (int)MathF.Round( p.x * 20 ), (int)MathF.Round( p.y * 20 ), (int)MathF.Round( p.z * 20 ) );
			if ( index.TryGetValue( key, out int i ) ) return i;
			index[key] = i = points.Count;
			points.Add( p );
			parent.Add( i );
			return i;
		}
		foreach ( var (a, b, c) in triangles )
		{
			int ra = Root( Corner( a ) );
			parent[Root( Corner( b ) )] = ra;
			parent[Root( Corner( c ) )] = ra;
		}
		var parts = Enumerable.Range( 0, points.Count ).GroupBy( Root ).Select( g => g.Select( i => points[i] ).ToList() ).ToList();

		// What lies inside another one is only a picture on it, or its inside
		var boxes = parts.Select( p => BBox.FromPoints( p ) ).ToList();
		var kept = new List<List<Vector3>>();
		for ( int i = 0; i < parts.Count; i++ )
		{
			bool inside = false;
			for ( int j = 0; j < parts.Count && !inside; j++ )
				inside = i != j && Within( boxes[i], boxes[j] ) && (!Within( boxes[j], boxes[i] ) || j < i);
			if ( !inside ) kept.Add( parts[i] );
		}
		if ( kept.Count > most ) return [Thick( Points( triangles ) )];
		return kept.Select( Thick ).ToList();
	}

	static bool Within( BBox a, BBox b )
	{
		const float slack = 0.6f;
		return a.Mins.x > b.Mins.x - slack && a.Mins.y > b.Mins.y - slack && a.Mins.z > b.Mins.z - slack
			&& a.Maxs.x < b.Maxs.x + slack && a.Maxs.y < b.Maxs.y + slack && a.Maxs.z < b.Maxs.z + slack;
	}

	/// <summary>A flat shape can't be solid: it's given an inch.</summary>
	static List<Vector3> Thick( List<Vector3> points )
	{
		if ( points.Count < 3 ) return points;
		var a = points[0];
		var b = points.MaxBy( p => p.DistanceSquared( a ) );
		var c = points.MaxBy( p => Vector3.Cross( p - a, b - a ).LengthSquared );
		var normal = Vector3.Cross( c - a, b - a ).Normal;
		if ( points.Max( p => MathF.Abs( Vector3.Dot( p - a, normal ) ) ) > 0.5f ) return points;
		return points.SelectMany( p => new[] { p - normal * 0.5f, p + normal * 0.5f } ).ToList();
	}

	/// <summary>
	/// A car's body or a seat, cut lengthwise into slices and those into its two sides and the middle: the bonnet, the
	/// windscreen, the seats and the boot are all as high as they look. Filled, each reaches down to the underside.
	/// </summary>
	public static List<List<Vector3>> Body( List<(Vector3 A, Vector3 B, Vector3 C)> triangles, int slices, float side, bool filled = true )
	{
		var solids = new List<List<Vector3>>();
		var box = BBox.FromPoints( Points( triangles ) );
		float length = box.Size.x / slices;
		float[] across = [box.Mins.y, box.Mins.y + box.Size.y * side, box.Maxs.y - box.Size.y * side, box.Maxs.y];
		var cut = new List<Vector3>();
		for ( int i = 0; i < slices; i++ )
			for ( int k = 0; k < 3; k++ )
			{
				float x0 = box.Mins.x + length * i, y0 = across[k];
				float x1 = x0 + length, y1 = across[k + 1];
				var inside = new List<Vector3>();
				foreach ( var (a, b, c) in triangles )
				{
					cut.Clear();
					cut.Add( a ); cut.Add( b ); cut.Add( c );
					Clip( cut, p => p.x - x0 );
					Clip( cut, p => x1 - p.x );
					Clip( cut, p => p.y - y0 );
					Clip( cut, p => y1 - p.y );
					inside.AddRange( cut );
				}
				if ( inside.Count < 3 ) continue;
				var cell = BBox.FromPoints( inside );
				if ( cell.Size.x < 0.2f || cell.Size.y < 0.2f || cell.Maxs.z - (filled ? box.Mins.z : cell.Mins.z) < 0.5f ) continue;
				if ( !filled ) { solids.Add( Thick( inside ) ); continue; }
				foreach ( var (x, y) in new[] { (cell.Mins.x, cell.Mins.y), (cell.Mins.x, cell.Maxs.y), (cell.Maxs.x, cell.Mins.y), (cell.Maxs.x, cell.Maxs.y) } )
					inside.Add( new Vector3( x, y, box.Mins.z ) );
				solids.Add( inside );
			}
		return solids;
	}

	/// <summary>Leaves the part of a polygon where a distance isn't negative.</summary>
	static void Clip( List<Vector3> polygon, Func<Vector3, float> distance )
	{
		var was = polygon.ToArray();
		polygon.Clear();
		for ( int i = 0; i < was.Length; i++ )
		{
			var (p, q) = (was[i], was[(i + 1) % was.Length]);
			float dp = distance( p ), dq = distance( q );
			if ( dp >= 0 ) polygon.Add( p );
			if ( dp >= 0 != dq >= 0 ) polygon.Add( Vector3.Lerp( p, q, dp / (dp - dq), false ) );
		}
	}
}

/// <summary>The game's loose props, by name, for spawning.</summary>
static class Props
{
	/// <summary>Object type, variant and stage (0: any). The names follow the GameCube version's (oy_danboxa, oz_kanban01).</summary>
	public static readonly (string Name, int Type, int Variant, int Stage, string Surface)[] Named =
	[
		("cardboard_box", 0, 0, 0, "cardboard"),
		("chair", 1, 0, 0, "plastic"),
		("table", 2, 0, 0, "plastic"),
		("bench", 3, 0, 0, "wood"),
		("newspaper_box", 4, 0, 0, "metal"),
		("mailbox", 5, 0, 0, "metal"),
		("sandwich_board_01", 6, 0, 0, "wood"),
		("sandwich_board_02", 6, 1, 0, "wood"),
		("sandwich_board_03", 6, 2, 0, "wood"),
		("sandwich_board_04", 6, 3, 0, "wood"),
		("sandwich_board_05", 6, 4, 0, "wood"),
		("sandwich_board_06", 6, 5, 0, "wood"),
		("sandwich_board_07", 6, 6, 0, "wood"),
		("sandwich_board_08", 6, 7, 0, "wood"),
		("sandwich_board_09", 6, 8, 0, "wood"),
		("sandwich_board_10", 6, 9, 0, "wood"),
		("parasol", 7, 0, 0, "plastic"),
		("wooden_box", 8, 0, 0, "wood"),
		("wooden_boxes_01", 8, 1, 0, "wood"),
		("wooden_boxes_02", 8, 2, 0, "wood"),
		("wooden_boxes_03", 8, 3, 0, "wood"),
		("wooden_boxes_04", 8, 4, 0, "wood"),
		("drums_3", 9, 0, 0, "metal"),
		("table_with_parasol", 10, 0, 0, "plastic"),
		("phone_booth", 11, 0, 0, "glass"),
		("dumpster", 12, 0, 0, "metal"),
		("drum", 13, 0, 0, "metal"),
		("drums_4", 14, 0, 0, "metal"),
		("drums_6", 14, 1, 0, "metal"),
		("drums_8", 14, 2, 0, "metal"),
		("hot_dog_stand", 15, 0, 0, "metal"),
		("beach_steps", 16, 0, 1, "wood"),
		("bowling_pin", 17, 1, 3, "wood"),
		("ball", 18, 0, 0, "plastic"),
		("flag", 19, 0, 3, "wood"),
		("surfboard_01", 20, 0, 0, "plastic"),
		("surfboard_02", 20, 1, 0, "plastic"),
		("surfboard_03", 20, 2, 0, "plastic"),
		("surfboard_04", 20, 3, 0, "plastic"),
		("surfboard_05", 20, 4, 0, "plastic"),
		("surfboard_06", 20, 5, 0, "plastic"),
		("surfboard_07", 20, 6, 0, "plastic"),
	];

	/// <summary>
	/// What s&box takes an object type to be made of, for bullet holes, footsteps and the like. The game has no such thing: only
	/// a sound for each type, of wood, metal or glass.
	/// </summary>
	public static string Surface( int type ) => type switch
	{
		// The pieces of others: a side of a sandwich board, the sign and the rest of a phone booth, a hot dog stand's two, a step
		21 or 27 => "wood",
		22 or 25 or 26 => "metal",
		23 or 24 => "glass",
		_ => Named.FirstOrDefault( p => p.Type == type ).Surface,
	};
}

/// <summary>One of <see cref="Props"/>: standing as it does in the game, as heavy as there.</summary>
sealed class PropLoader( int prop ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var (_, type, variant, stage, surface) = Props.Named[prop];
		uint address = Host.Exe.ObjectModel( type, variant );
		bool own = address >= GameExe.StagePolBase;
		int file = own ? stage : 0, offset = (int)(address - (own ? GameExe.StagePolBase : GameExe.CommonPolBase));
		var model = DcModel.Read( Host.PolFile( file ), offset );
		float tilt = (Host.Exe.ObjectTilt( type ) & 0xFFFF) * MathF.PI * 2 / 65536f;
		if ( tilt != 0 )
		{
			// About the game's X, as D3DX turns a row vector
			Vector3 Turn( Vector3 v ) => new( v.x, v.y * MathF.Cos( tilt ) - v.z * MathF.Sin( tilt ), v.y * MathF.Sin( tilt ) + v.z * MathF.Cos( tilt ) );
			DcVertex Put( DcVertex v ) => v with { Position = Turn( v.Position ), Normal = Turn( v.Normal ) };
			foreach ( var mesh in model.Meshes ) mesh.Triangles = mesh.Triangles.Select( t => (Put( t.A ), Put( t.B ), Put( t.C ), t.DoubleSided) ).ToList();
		}
		var triangles = Solids.Triangles( model ).ToList();
		// A chair and a bench are one piece each, with nothing where one sits
		var solids = type is 1 or 3 ? Solids.Body( triangles, 6, 0.1f ) : Solids.Parts( triangles );
		return ModelFactory.Build( Host, [(model, CrazyTaxiMount.IsSolid( file, offset ))], (TextureSet)file, Path, Collision.None, solids, Host.Exe.ObjectMass( type ), surface );
	}
}
