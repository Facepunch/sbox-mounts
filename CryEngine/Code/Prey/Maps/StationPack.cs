using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// All of Talos I, for putting it on any map. It's loaded once, a little at a time while everyone plays on: first what it looks like from
/// far away, then its outside, and then all the areas in it. They're where the station has them, with its middle at nothing.
/// </summary>
internal sealed class StationPack( PreyGameMount host )
{
	/// <summary>How many threads read it, and how many milliseconds of a frame there are for what only the main thread can do.</summary>
	const int Workers = 4;
	const double Share = 8;

	public StationLevel Outside { get; private set; }
	public IReadOnlyList<StationLevel> Areas { get; private set; } = Array.Empty<StationLevel>();

	/// <summary>The station in rough, all in one, for its hologram.</summary>
	public Model Shape { get; private set; }

	/// <summary>How large it is.</summary>
	public BBox Size { get; private set; } = new( new Vector3( -9000, -9000, -9000 ), new Vector3( 9000, 9000, 9000 ) );

	/// <summary>How much of it is there, from 0 to 1.</summary>
	public float Done { get; private set; }
	public bool Ready { get; private set; }
	public string Failed { get; private set; }

	/// <summary>How long each part of it took, for looking into.</summary>
	internal string Report { get; private set; } = "";

	Task loading;
	bool stop;

	public static bool IsThere( PreyGameMount host ) => StationArea.All.All( x => x.Id != StationArea.Exterior && x.Id != "lobby" || host.Files.HasArchive( x.Archive ) );

	/// <summary>Begins with it, unless it has been. Main thread only.</summary>
	public void Load()
	{
		if ( Ready || loading is { IsCompleted: false } || Failed is not null )
			return;
		stop = false;
		loading = LoadNow();
	}

	/// <summary>Has it not go on. Whoever wants it later has it begin again.</summary>
	public async Task Stop()
	{
		if ( loading is not { IsCompleted: false } going )
			return;
		stop = true;
		await going;
	}

	async Task LoadNow()
	{
		var clock = Stopwatch.StartNew();
		void Tell( string what ) => Report += $"{what} {clock.ElapsedMilliseconds} ms; ";
		try
		{
			Report = "";
			host.Station.Materials.MaxSize = StationMaterials.Small;
			var outside = Outside ?? await GameTask.RunInThreadAsync( () => StationLoader.Read( host, StationArea.Find( StationArea.Exterior ), true ) );
			if ( outside is null )
				throw new InvalidOperationException( "its outside can't be read" );
			Tell( "read outside" );
			await StationLoader.Prepare( host, new[] { outside }, Workers, told: x => Done = x * 0.25f, stop: () => stop );
			if ( stop )
				return;
			Tell( "prepared outside" );
			if ( Shape is null )
			{
				var rough = await GameTask.RunInThreadAsync( () => StationShape.Make( outside, host.Station ) );
				await GameTask.MainThread();
				(Shape, Size) = (rough.Create(), rough.Size);
				Tell( $"shape of {rough.Triangles} triangles, {rough.Size.Mins:0} to {rough.Size.Maxs:0}" );
			}
			Outside = outside;
			await StationLoader.Make( host, new[] { outside }, Share, x => Done = 0.25f + x * 0.1f, () => stop, true );
			if ( stop )
				return;
			Tell( "made outside" );

			var all = new List<StationLevel> { outside };
			// Not all at once, as each needs a good deal of memory while it's read
			foreach ( var some in StationArea.All.Where( x => x.Id != StationArea.Exterior && host.Files.HasArchive( x.Archive ) ).Chunk( Workers ) )
			{
				foreach ( var task in some.Select( x => GameTask.RunInThreadAsync( () => stop ? null : StationLoader.Read( host, x, true ) ) ).ToArray() )
				{
					if ( await task is { } level )
						all.Add( level );
				}
			}
			if ( stop )
				return;
			Tell( "read inside" );
			await StationLoader.Prepare( host, all, Workers, told: x => Done = 0.4f + x * 0.4f, stop: () => stop );
			if ( stop )
				return;
			Tell( "prepared inside" );
			await StationLoader.FindBlocks( host, all );
			Tell( "blocks" );
			await StationLoader.Make( host, all, Share, x => Done = 0.8f + x * 0.2f, () => stop, true );
			if ( stop )
				return;
			host.Station.Forget();
			Tell( "made inside" );
			Areas = all;
			(Done, Ready) = (1, true);
			Log.Info( $"Prey: Talos I is ready after {clock.Elapsed.TotalSeconds:0.0} s: {Report}" );
		}
		catch ( Exception e )
		{
			Failed = e.Message;
			Log.Warning( $"Prey: couldn't load Talos I: {e.Message} {e.StackTrace}" );
		}
	}
}

/// <summary>
/// What the station looks like from far away, as one thing of few enough triangles to be moved about every frame. All of its outer parts
/// are put together, and points that are near each other become the same one.
/// </summary>
internal sealed class StationShape
{
	const string Look = "shaders/prey_hologram.shader";

	/// <summary>How far apart its points are at least, how large a part has to be to be in it, and how many triangles are too many.</summary>
	const float Grid = 30, Least = 60;
	const int Most = 900000;

	readonly List<StationModels.Vertex> vertices = new();
	readonly List<int> indices = new();

	public BBox Size { get; private set; }
	public int Triangles => indices.Count / 3;

	static Material material;
	static Material Hologram => material.IsValid() ? material : material = Material.Create( $"mount://{PreyGameMount.Id}/station/hologram.vmat", Look );

	/// <summary>Any thread.</summary>
	public static StationShape Make( StationLevel outside, StationModels models )
	{
		var its = new StationShape();
		for ( float grid = Grid; ; grid *= 1.5f )
		{
			its.Build( outside, models, grid );
			if ( its.Triangles <= Most )
				return its;
		}
	}

	void Build( StationLevel outside, StationModels models, float grid )
	{
		vertices.Clear();
		indices.Clear();
		var points = new Dictionary<(int, int, int), int>();
		var known = new HashSet<(int, int, int)>();
		var faces = new Dictionary<ModelKey, ((StationModels.Vertex[] Vertices, int[] Indices)[] Parts, BBox? Bounds)>();
		var size = new BBox();
		bool any = false;
		for ( int i = 0; i < outside.Models.Count; i++ )
		{
			var (key, world) = (outside.Models[i].Model, outside.Models[i].World);
			if ( outside.Views.Contains( i ) || outside.Models[i].Loose || outside.Models[i].Breaks )
				continue;
			if ( !faces.TryGetValue( key, out var look ) )
				faces[key] = look = (models.FacesOf( key ).ToArray(), models.SizeOf( key ));
			var parts = look.Parts;
			if ( parts.Length == 0 || look.Bounds is not { } bounds || (bounds.Size * world.Scale.Abs()).Length < Least )
				continue;
			// What drifts about far from it, or is only there to be looked at from it, isn't part of it
			if ( IsApart( world.PointToWorld( bounds.Center ) ) )
				continue;
			var around = bounds.Transform( world );
			(size, any) = (any ? size.AddBBox( around ) : around, true);
			foreach ( var (its, order) in parts )
			{
				var numbers = new int[its.Length];
				for ( int v = 0; v < its.Length; v++ )
				{
					var at = world.PointToWorld( its[v].Position );
					var cell = ((int)MathF.Round( at.x / grid ), (int)MathF.Round( at.y / grid ), (int)MathF.Round( at.z / grid ));
					var normal = world.Rotation * its[v].Normal;
					if ( !points.TryGetValue( cell, out int number ) )
					{
						points[cell] = number = vertices.Count;
						vertices.Add( new StationModels.Vertex { Position = at, Normal = normal, Tangent = new Vector4( 1, 0, 0, 1 ), Color = new Color32( 255, 255, 255, 255 ) } );
					}
					else
					{
						var there = vertices[number];
						there.Normal += normal;
						vertices[number] = there;
					}
					numbers[v] = number;
				}
				for ( int t = 0; t + 2 < order.Length; t += 3 )
				{
					var (a, b, c) = (numbers[order[t]], numbers[order[t + 1]], numbers[order[t + 2]]);
					if ( a == b || b == c || a == c )
						continue;
					int least = Math.Min( a, Math.Min( b, c ) ), most = Math.Max( a, Math.Max( b, c ) );
					if ( !known.Add( (least, a + b + c - least - most, most) ) )
						continue;
					indices.Add( a );
					indices.Add( b );
					indices.Add( c );
				}
			}
		}
		for ( int i = 0; i < vertices.Count; i++ )
		{
			var its = vertices[i];
			its.Normal = its.Normal.Length > 0.01f ? its.Normal.Normal : Vector3.Up;
			vertices[i] = its;
		}
		Size = size;
	}

	/// <summary>The station is this far across from its middle, and nothing of it is further away.</summary>
	const float Reach = 13500;
	static bool IsApart( Vector3 at ) => at.WithZ( 0 ).Length > Reach || MathF.Abs( at.z ) > Reach * 1.3f;

	/// <summary>Main thread only.</summary>
	public Model Create()
	{
		var mesh = new Mesh( Hologram, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices.ToArray().AsSpan() );
		mesh.Bounds = Size;
		return Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/hologram.vmdl" ).AddMesh( mesh ).Create();
	}
}
