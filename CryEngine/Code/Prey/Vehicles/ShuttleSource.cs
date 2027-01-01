using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Formats;
using Prey.Maps;
using Numerics = System.Numerics;

namespace Prey.Vehicles;

/// <summary>
/// The TranStar shuttle as it hangs in the shuttle bay, put together from the game's parts. The level has its outside, its engines, its
/// cockpit, its cabin and every chair as things of their own. Here they're one model. What's solid of it is all in convex pieces, as
/// physics can't move anything else, and those leave the rooms inside and the way through the door free.
/// </summary>
internal sealed class ShuttleSource( PreyGameMount host )
{
	const string Folder = "objects/environment/props/space/shuttle_transtar_a/";
	const string Chair = "objects/environment/props/space/chair_shuttle_a/chair_shuttle_a.cgf";
	const string Hull = Folder + "shuttle_transtar_a.cgf";

	/// <summary>The parts that have the shuttle's own middle as theirs.</summary>
	static readonly string[] Whole =
	{
		Hull, Folder + "shuttle_transter_a_engine.cgf", Folder + "shuttle_transtar_a_cockpit.cgf", Folder + "shuttle_transtar_a_interior.cgf",
		Folder + "shuttle_transtar_a_cabin_floor.cgf", Folder + "shuttle_transtar_a_cabin_roof.cgf", Folder + "shuttle_transtar_a_cabin_seats_cabinets.cgf",
		Folder + "shuttle_transtar_a_cabin_uppercabinets_stairs.cgf", Folder + "shuttle_transtar_a_screens.cgf",
	};

	const string PilotChairs = Folder + "shuttle_transtar_a_chair_controls.skinm", PilotChairsCover = Folder + "shuttle_transtar_a_cockpit.mtl";
	static readonly Numerics.Vector3 PilotChairsAt = new( -0.02f, 12.80f, 1.94f );

	/// <summary>Where the level has the cabin's chairs in the shuttle, in metres to the right, ahead and up, and how far to the left they're turned.</summary>
	public static readonly (float X, float Y, float Z, float Turn)[] Chairs =
	{
		(-1.55f, 8.60f, 2.60f, 180), (1.50f, 8.55f, 2.60f, 180), (1.65f, 6.25f, 2.60f, 48), (-1.60f, 6.15f, 2.60f, -40),
		(-1.50f, 5.20f, 2.10f, 180), (1.55f, 5.20f, 2.10f, 180), (1.65f, 2.90f, 2.10f, 40),
	};

	public const string DoorFile = Folder + "shuttle_transtar_a_ext_door.cdf", InnerDoorFile = Folder + "shuttle_transtar_a_interior_door.cdf";

	/// <summary>The door in its right side, and those between the cabin and the hold, and between the hold and the engines.</summary>
	public static readonly Transform DoorAt = At( 3.53f, 1.51f, 1.24f, -90 ), HoldDoorAt = At( 0.74f, -0.48f, 1.99f, 180 ), EngineDoorAt = At( 0.73f, -11.46f, 1.58f, 180 );

	/// <summary>Somewhere in the shuttle, from metres to the right, ahead and up, and how far it's turned to the left.</summary>
	public static Transform At( float x, float y, float z, float turn = 0 ) => new( Space.Point( new Numerics.Vector3( x, y, z ) ), Rotation.FromYaw( turn ) );

	public static bool IsThere( PreyGameMount host ) => host.Files.Exists( Hull ) && host.Files.Exists( Chair );

	sealed class Piece
	{
		public readonly List<StationModels.Vertex> Vertices = new();
		public readonly List<int> Indices = new();
	}

	/// <summary>How much of a thickness what's solid but has none is given, to either side.</summary>
	const float Half = 0.03f * Space.Metre;

	Dictionary<(string Material, int Index), Piece> pieces;
	List<Vector3[]> hulls;

	/// <summary>The outer sides of its windows, which aren't to be seen from inside.</summary>
	Piece panes;
	Task reading;
	Model made;

	/// <summary>The door in its side, and the ones inside. Null for what can't be read.</summary>
	public DoorSource Door { get; private set; }
	public DoorSource InnerDoor { get; private set; }

	/// <summary>What there is to it, for tests.</summary>
	internal IReadOnlyList<Vector3[]> Hulls => hulls;
	internal IEnumerable<(string Material, int Index, StationModels.Vertex[] Vertices, int[] Indices)> Pieces => pieces.Select( x => (x.Key.Material, x.Key.Index, x.Value.Vertices.ToArray(), x.Value.Indices.ToArray()) );

	/// <summary>Reads all of it, but for its textures. Any thread.</summary>
	internal void Read()
	{
		var (faces, solids, glass) = (new Dictionary<(string, int), Piece>(), new List<Vector3[]>(), new Piece());
		foreach ( var file in Whole )
			Add( file, global::Transform.Zero );
		foreach ( var chair in Chairs )
			Add( Chair, At( chair.X, chair.Y, chair.Z, chair.Turn ) );
		AddPilotChairs();
		(pieces, hulls, panes) = (faces, solids, glass);
		Door = host.Station.PrepareDoor( DoorFile, "open", "close" );
		InnerDoor = host.Station.PrepareDoor( InnerDoorFile, "interior_open", "interior_close" );

		Piece Of( string material, int index ) => faces.TryGetValue( (material, index), out var known ) ? known : faces[(material, index)] = new Piece();

		void Add( string path, Transform at )
		{
			if ( host.Files.Read( path ) is not { } data )
				return;
			var file = StaticFile.Read( data );
			var material = host.Station.Materials.Find( file.Material, path );
			foreach ( var piece in file.Pieces )
			{
				var into = Of( material, piece.Material );
				int first = into.Vertices.Count;
				foreach ( var from in piece.Vertices )
					into.Vertices.Add( Corner( at, from.Position, from.Normal, from.Tangent, from.Side, from.Uv ) );
				if ( path != Hull || piece.Material != Windows )
				{
					into.Indices.AddRange( piece.Indices.Select( x => x + first ) );
					continue;
				}
				var (rest, outer) = SeeThrough( piece );
				into.Indices.AddRange( rest.Select( x => x + first ) );
				foreach ( int i in outer )
				{
					glass.Indices.Add( glass.Vertices.Count );
					glass.Vertices.Add( into.Vertices[first + i] );
				}
			}
			foreach ( var solid in file.Solids )
				AddSolid( solids, solid, at );
		}

		void AddPilotChairs()
		{
			if ( host.Files.Read( PilotChairs ) is not { } data )
				return;
			var file = SkinFile.Read( data );
			var at = new Transform( Space.Point( PilotChairsAt ), Rotation.Identity );
			var cover = host.Station.Materials.Find( PilotChairsCover, PilotChairs );
			foreach ( var part in file.Parts.Where( x => x.IndexCount > 0 ) )
			{
				var into = Of( cover, part.Material );
				var numbers = new Dictionary<int, int>();
				for ( int i = part.FirstIndex; i < part.FirstIndex + part.IndexCount; i++ )
				{
					int from = file.Indices[i];
					if ( !numbers.TryGetValue( from, out int to ) )
					{
						numbers[from] = to = into.Vertices.Count;
						ref var its = ref file.Vertices[from];
						into.Vertices.Add( Corner( at, its.Position, its.Normal, its.Tangent, its.Side, its.Uv ) );
					}
					into.Indices.Add( to );
				}
			}
		}
	}

	/// <summary>Which of the hull's materials its windows have.</summary>
	const int Windows = 8;

	/// <summary>
	/// Its windows are plates as black on the inside as on the outside, as nobody in the game ever looks out of them from in here. Without
	/// their inner sides there's a view, and from outside they're as black as before.
	/// </summary>
	/// <returns>What stays the way it is, and the outer sides of the panes.</returns>
	static (int[] Others, int[] Outer) SeeThrough( StaticFile.Piece piece )
	{
		// What hangs together, by where its corners are. Each pane is by itself, inside of a frame
		var (all, its) = (piece.Vertices, piece.Indices);
		var places = new Dictionary<(int, int, int), int>();
		var above = new List<int>();
		int Top( int i )
		{
			while ( above[i] != i )
				i = above[i] = above[above[i]];
			return i;
		}
		var place = Array.ConvertAll( all, x =>
		{
			var key = ((int)MathF.Round( x.Position.X * 5000 ), (int)MathF.Round( x.Position.Y * 5000 ), (int)MathF.Round( x.Position.Z * 5000 ));
			if ( !places.TryGetValue( key, out int known ) )
			{
				places[key] = known = above.Count;
				above.Add( known );
			}
			return known;
		} );
		for ( int i = 0; i + 2 < its.Length; i += 3 )
		{
			above[Top( place[its[i]] )] = Top( place[its[i + 1]] );
			above[Top( place[its[i + 1]] )] = Top( place[its[i + 2]] );
		}
		// The panes have a corner of the picture that no frame keeps to
		var frames = new HashSet<int>();
		foreach ( int i in its )
		{
			if ( all[i].Uv.X > 0.9f || all[i].Uv.Y > 0.45f || all[i].Position.Y < 5 )
				frames.Add( Top( place[i] ) );
		}
		var (left, outer) = (new List<int>(), new List<int>());
		for ( int i = 0; i + 2 < its.Length; i += 3 )
		{
			var (a, b, c) = (all[its[i]].Position, all[its[i + 1]].Position, all[its[i + 2]].Position);
			var middle = (a + b + c) / 3;
			var inside = new Numerics.Vector3( 0, MathF.Min( middle.Y, 12.4f ), 3.4f ) - middle;
			var into = frames.Contains( Top( place[its[i]] ) ) ? left : Numerics.Vector3.Dot( Numerics.Vector3.Cross( b - a, c - a ), inside ) <= 0 ? outer : null;
			into?.AddRange( new[] { its[i], its[i + 1], its[i + 2] } );
		}
		return (left.ToArray(), outer.ToArray());
	}

	static StationModels.Vertex Corner( Transform at, Numerics.Vector3 position, Numerics.Vector3 normal, Numerics.Vector3 tangent, float side, Numerics.Vector2 uv ) => new()
	{
		Position = at.PointToWorld( Space.Point( position ) ),
		Normal = at.Rotation * Space.Direction( normal ),
		Tangent = new Vector4( at.Rotation * Space.Direction( tangent ), side ),
		TexCoord = new Vector4( uv.X, uv.Y, 0, 0 ),
		Color = new Color32( 255, 255, 255, 255 ),
	};

	/// <summary>
	/// Something solid, as pieces that bulge everywhere. Most of the game's are that already. Its shells aren't, which go around the
	/// cabin and the cockpit, and filling those would leave no room for anybody: each of their faces is a thin plate of its own.
	/// </summary>
	static void AddSolid( List<Vector3[]> into, StaticFile.Solid solid, Transform at )
	{
		// There are no balls or bars on it
		if ( solid.Radius > 0 || solid.Points.Length < 3 )
			return;
		var points = Array.ConvertAll( solid.Points, x => at.PointToWorld( Space.Point( x ) ) );
		if ( solid.Triangles is null || Bulges( points, solid.Triangles ) )
		{
			into.Add( points.Distinct().ToArray() );
			return;
		}
		for ( int i = 0; i + 2 < solid.Triangles.Length; i += 3 )
		{
			var (a, b, c) = (points[solid.Triangles[i]], points[solid.Triangles[i + 1]], points[solid.Triangles[i + 2]]);
			var out1 = Vector3.Cross( b - a, c - a );
			if ( out1.Length < 0.5f )
				continue;
			out1 = out1.Normal * Half;
			into.Add( new[] { a + out1, b + out1, c + out1, a - out1, b - out1, c - out1 } );
		}
	}

	/// <summary>Whether everything of it is on one side of each of its faces, give or take a few centimetres.</summary>
	static bool Bulges( Vector3[] points, int[] triangles )
	{
		const float near = 0.05f * Space.Metre;
		for ( int i = 0; i + 2 < triangles.Length; i += 3 )
		{
			var a = points[triangles[i]];
			var way = Vector3.Cross( points[triangles[i + 1]] - a, points[triangles[i + 2]] - a );
			if ( way.Length < 0.5f )
				continue;
			way = way.Normal;
			float before = 0, behind = 0;
			foreach ( var point in points )
			{
				float off = way.Dot( point - a );
				before = MathF.Max( before, off );
				behind = MathF.Max( behind, -off );
			}
			if ( MathF.Min( before, behind ) > near )
				return false;
		}
		return true;
	}

	/// <summary>Reads all of it on other threads, with its textures.</summary>
	Task Prepare()
	{
		if ( reading is null || reading.IsFaulted || reading.IsCanceled )
			reading = PrepareNow();
		return reading;
	}

	async Task PrepareNow()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			Read();
			return true;
		} );
		// Three at a time, so that there's something left for the game
		var all = pieces.Keys.ToArray();
		foreach ( var work in Enumerable.Range( 0, 3 ).Select( share => GameTask.RunInThreadAsync( () =>
		{
			for ( int i = share; i < all.Length; i += 3 )
				host.Station.Materials.Prepare( all[i].Material, all[i].Index );
			return true;
		} ) ).ToArray() )
			await work;
	}

	/// <summary>The shuttle as a model. Its textures are read by other threads and handed over a few in each frame.</summary>
	public async Task<Model> Load()
	{
		if ( made is { IsError: false } )
			return made;
		if ( ThreadSafe.IsMainThread )
		{
			// Somebody waits for it, and holds up everything else until it's there
			if ( pieces is null )
				Read();
			foreach ( var (material, index) in pieces.Keys )
				host.Station.Materials.Prepare( material, index );
			return Make();
		}
		await Prepare();
		await GameTask.MainThread();
		var pause = Stopwatch.StartNew();
		foreach ( var (material, index) in pieces.Keys )
		{
			host.Station.Materials.Get( material, index );
			if ( pause.Elapsed.TotalMilliseconds < 6 )
				continue;
			await GameTask.DelayRealtime( 1 );
			await GameTask.MainThread();
			pause.Restart();
		}
		return Make();
	}

	/// <summary>Main thread only.</summary>
	Model Make()
	{
		if ( made is { IsError: false } )
			return made;
		var materials = host.Station.Materials;
		var builder = Model.Builder.WithName( ShuttleModel.Uri );
		foreach ( var ((material, index), piece) in pieces )
			Add( material, index, piece, false );
		if ( pieces.Keys.FirstOrDefault( x => x.Index == Windows && x.Material.EndsWith( "/shuttle_transtar_a.mtl", StringComparison.OrdinalIgnoreCase ) ) is { Material: { } windows } )
			Add( windows, Windows, panes, true );

		void Add( string material, int index, Piece piece, bool outer )
		{
			if ( piece.Indices.Count == 0 || materials.Get( material, index ) is not { } cover )
				return;
			if ( outer )
			{
				// The game has everything on the hull drawn from both sides
				cover = cover.CreateCopy();
				cover.SetFeature( "F_RENDER_BACKFACES", 0 );
			}
			var vertices = piece.Vertices.ToArray();
			if ( materials.IsOverlay( material, index ) )
			{
				for ( int i = 0; i < vertices.Length; i++ )
					vertices[i].Position += vertices[i].Normal * 0.12f;
			}
			var mesh = new Mesh( cover, MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
			mesh.CreateIndexBuffer( piece.Indices.Count, piece.Indices.ToArray().AsSpan() );
			mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
			builder.AddMesh( mesh );
		}
		foreach ( var hull in hulls )
			builder.AddCollisionHull( hull.AsSpan(), Vector3.Zero, Rotation.Identity );
		return made = builder.WithSurface( "metal" ).Create();
	}
}

/// <summary>The shuttle's model.</summary>
internal sealed class ShuttleModel : ResourceLoader<PreyGameMount>
{
	public static string Uri => $"mount://{PreyGameMount.Id}/vehicles/shuttle_hull.vmdl";

	protected override async Task<object> LoadAsync() => await Host.Shuttle.Load();
}
