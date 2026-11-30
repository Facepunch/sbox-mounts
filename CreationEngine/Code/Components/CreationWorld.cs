using System.Diagnostics;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Loads the cells of a worldspace that are near to players, and shows the rest of it from afar. Everyone has their own
/// land and fixtures, but what can be moved or used belongs to the host, who loads cells around every player.
/// </summary>
[Title( "Creation Engine World" )]
[Category( "Creation Engine" )]
[Icon( "public" )]
public sealed partial class CreationWorld : Component, Component.ExecuteInEditor
{
	/// <summary>How many cells can be read at the same time.</summary>
	const int MaxReads = 4;

	/// <summary>How much further away cells have to be to be unloaded, in cells.</summary>
	const int UnloadMargin = 1;

	/// <summary>How often the host is told where a player is, in seconds.</summary>
	const float ReportInterval = 0.5f;

	const GameObjectFlags LocalFlags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

	/// <summary>The game that has the worldspace.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The editor ID of the worldspace.</summary>
	[Property] public string World { get; set; }

	/// <summary>How many cells are loaded to each side of the one that a player is in.</summary>
	[Property, Range( 1, 6 )] public int LoadRadius { get; set; } = 2;

	/// <summary>How long can be spent on adding what's been read in each frame, in milliseconds.</summary>
	[Property, Range( 1, 20 )] public float LoadBudget { get; set; } = 4;

	readonly Dictionary<CellIndex, LoadedCell> cells = [];
	readonly List<CellIndex> centers = [];

	CreationMount host;
	Worldspace world;
	LoadOrder.WorldIndex index;
	CellBuilder builder;
	CreationAggregates aggregates;
	float scale = 1;
	bool isOpening, isPreloading;
	int reads;

	/// <summary>A cell that's loaded, or on its way to be.</summary>
	sealed class LoadedCell
	{
		public required CellIndex Index { get; init; }
		public GameObject Root { get; init; }
		public bool IsRemoved { get; set; }

		// What was read.
		public bool IsRead { get; set; }
		public LandBuilder Land { get; set; }
		public (float Height, uint Form)? Water { get; set; }
		public IReadOnlyList<Reference> References { get; set; } = [];
		public List<GrassPatch> Grass { get; set; } = [];

		/// <summary>What has to be kept until it's all been added.</summary>
		public List<object> Prepared { get; } = [];

		// How much of it was added.
		public bool HasLand { get; set; }
		public int Added { get; set; }
		public bool IsDone { get; set; }

		public List<GrassBatch> Batches { get; } = [];
	}

	/// <summary>How long can be spent on adding what's been read in each frame while there's nothing else to do, in milliseconds.</summary>
	const float PreloadBudget = 100;

	/// <summary>
	/// Loading isn't over until there's something to stand on.
	/// </summary>
	protected override async Task OnLoad()
	{
		if ( !Active || Scene.IsEditor )
			return;

		isPreloading = true;
		try
		{
			await Open();
			while ( IsValid && isPreloading && index is not null )
			{
				centers.Clear();
				centers.AddRange( Scene.GetAllComponents<SpawnPoint>().Select( x => CellAt( x.WorldPosition ) ).Distinct() );
				UpdateCells( PreloadBudget );
				if ( cells.Values.All( x => x.IsDone ) )
					break;
				await GameTask.Yield();
			}
		}
		finally
		{
			isPreloading = false;
		}
	}

	async Task Open()
	{
		if ( isOpening || index is not null || Sandbox.Mounting.Directory.Get( Mount ) is not CreationMount { IsMounted: true } mount || mount.FindWorld( World ) is not { } found )
			return;

		isOpening = true;
		try
		{
			var opened = await GameTask.RunInThreadAsync( () =>
			{
				// Everything that's read later on depends on these.
				_ = (mount.LoadOrder.Models, mount.LoadOrder.LandTextures, mount.LoadOrder.Grasses, mount.LoadOrder.Waters);
				var parent = mount.LoadOrder.ResolveParent( found, Worldspace.ParentUse.Land );
				mount.LoadOrder.OpenWorld( parent );
				return mount.LoadOrder.OpenWorld( found );
			} );
			if ( !IsValid || !Active )
				return;

			(host, world, index, scale) = (mount, found, opened, mount.Units.Scale);
			builder = host.CreateCellBuilder();
			if ( CreationFixture.AreMerged && !Application.IsDedicatedServer && Graphics.IsAvailable )
				aggregates = new GameObject( GameObject, true, "Aggregates" ) { Flags = LocalFlags }.AddComponent<CreationAggregates>();
			OpenLod();
		}
		finally
		{
			isOpening = false;
		}
	}

	protected override void OnDisabled()
	{
		isPreloading = false;
		foreach ( var cell in cells.Values.ToArray() )
			Unload( cell );
		CloseLod();
		CloseWater();
		cells.Clear();
		shared.Clear();
		remembered.Clear();
		aggregates?.GameObject?.Destroy();
		(host, world, index, builder, aggregates) = (null, null, null, null, null);
	}

	protected override void OnUpdate()
	{
		if ( index is null )
		{
			_ = Open();
			return;
		}
		// The game was unmounted, or mounted again.
		if ( host.LoadOrder is null || !host.IsMounted )
		{
			OnDisabled();
			return;
		}
		if ( isPreloading && !Scene.IsEditor )
			return;

		FindCenters();
		UpdateCells( LoadBudget );
		UpdateLod();
		UpdateWater();
		UpdateGrass();
	}

	/// <summary>The cell at a position in the scene.</summary>
	CellIndex CellAt( Vector3 position ) => CellIndex.At( ToGame( position ) );

	Vector3 ToGame( Vector3 position ) => new Vector3( -position.y, position.x, position.z ) / scale;

	/// <summary>The camera that everything is seen by, or null if there's none.</summary>
	CameraComponent Camera => Scene.IsEditor
		? Scene.GetAllComponents<CameraComponent>().FirstOrDefault( x => (x.GameObject.Flags & GameObjectFlags.EditorOnly) != 0 ) ?? Scene.Camera
		: Scene.Camera;

	// Where players other than the host are, by connection.
	static readonly Dictionary<Guid, Vector3> views = [];
	CellIndex? reported;
	TimeUntil nextReport;

	/// <summary>
	/// Cells are loaded around what's seen here, and around everyone else on the host.
	/// </summary>
	void FindCenters()
	{
		centers.Clear();
		if ( Camera is { } camera )
			centers.Add( CellAt( camera.WorldPosition ) );
		if ( Scene.IsEditor || !Networking.IsActive )
			return;

		if ( Networking.IsHost )
		{
			foreach ( var id in views.Keys.Where( x => Connection.All.All( y => y.Id != x ) ).ToArray() )
				views.Remove( id );
			centers.AddRange( views.Values.Select( CellAt ) );
		}
		else if ( centers.Count > 0 && reported != centers[0] && nextReport )
		{
			reported = centers[0];
			nextReport = ReportInterval;
			ReportView( Camera.WorldPosition );
		}
	}

	[Rpc.Host]
	static void ReportView( Vector3 position ) => views[Rpc.Caller.Id] = position;

	bool IsWanted( CellIndex cell, int margin ) => centers.Any( x => x.DistanceTo( cell ) <= LoadRadius + margin );

	/// <summary>
	/// Unload cells that are far away, and go on with loading those that are near.
	/// </summary>
	/// <param name="budget">How long can be spent on it, in milliseconds.</param>
	void UpdateCells( float budget )
	{
		if ( centers.Count == 0 )
			return;

		foreach ( var cell in cells.Values.Where( x => !IsWanted( x.Index, UnloadMargin ) ).ToArray() )
			Unload( cell );

		foreach ( var near in centers.Distinct().ToArray() )
		{
			for ( int distance = 0; distance <= LoadRadius; distance++ )
			{
				for ( int x = -distance; x <= distance && reads < MaxReads; x++ )
				{
					for ( int y = -distance; y <= distance && reads < MaxReads; y++ )
					{
						var cell = new CellIndex( near.X + x, near.Y + y );
						if ( Math.Max( Math.Abs( x ), Math.Abs( y ) ) == distance && !cells.ContainsKey( cell ) && Exists( cell ) )
							Load( cell );
					}
				}
			}

			// What's underfoot can't wait.
			if ( cells.TryGetValue( near, out var underfoot ) && !underfoot.HasLand )
				AddLandNow( underfoot );
		}

		var time = Stopwatch.StartNew();
		foreach ( var cell in cells.Values.Where( x => x.IsRead && !x.IsDone ).OrderBy( x => centers.Min( y => y.DistanceTo( x.Index ) ) ).ToArray() )
		{
			while ( !cell.IsDone && time.Elapsed.TotalMilliseconds < budget )
				AddNext( cell );
		}
	}

	/// <summary>Whether there's anything to a cell.</summary>
	bool Exists( CellIndex cell ) => index.Cells.ContainsKey( cell ) || (world.FromParent & Worldspace.ParentUse.Land) != 0 && host.LoadOrder.FindLand( world, cell ) is not null;

	void Load( CellIndex at )
	{
		using var scope = Scene.Push();
		var root = new GameObject( GameObject, true, $"Cell {at.X}, {at.Y}" ) { Flags = LocalFlags };
		root.WorldTransform = new Transform( host.Units.ToPosition( at.Origin ) );
		var cell = new LoadedCell { Index = at, Root = root };
		cells[at] = cell;
		_ = Read( cell );
	}

	async Task Read( LoadedCell cell )
	{
		reads++;
		try
		{
			var (mount, opened, place, resolver, merges) = (host, index, world, builder, aggregates is not null);
			await GameTask.RunInThreadAsync( () => Read( cell, mount, opened, place, resolver, merges ) );
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or EndOfStreamException or ObjectDisposedException )
		{
			Log.Warning( $"{World} {cell.Index.X}, {cell.Index.Y} couldn't be read: {ex.Message}" );
		}
		finally
		{
			reads--;
		}

		cell.IsRead = true;
		if ( IsValid && !cell.IsRemoved && cell.Root.IsValid() )
			MoveIn( cell );
	}

	static void Read( LoadedCell cell, CreationMount mount, LoadOrder.WorldIndex opened, Worldspace world, CellBuilder builder, bool merges )
	{
		var plugins = mount.LoadOrder;
		cell.Water = plugins.FindWater( world, cell.Index );
		ReadLand( cell, mount, world, opened );
		cell.Land?.PrepareTextures( cell.Prepared );

		cell.References = opened.ReadContents( cell.Index ).References.Select( builder.Resolve ).ToArray();
		foreach ( var path in cell.References.SelectMany( builder.ModelsOf ).Distinct() )
		{
			if ( cell.IsRemoved )
				return;
			mount.Prepare( path, cell.Prepared, merges );
		}

		if ( cell.Land is { } land )
		{
			int hidden = HiddenLand( opened, cell.Index );
			cell.Grass = GrassPlanter.Plant( mount, land.Land, cell.Index, cell.Water?.Height, hidden );
			foreach ( var patch in cell.Grass )
				mount.Prepare( patch.Model, cell.Prepared );
		}
	}

	static int HiddenLand( LoadOrder.WorldIndex opened, CellIndex at ) => opened.Cells.TryGetValue( at, out var found ) ? found.HiddenLand : 0;

	static void ReadLand( LoadedCell cell, CreationMount mount, Worldspace world, LoadOrder.WorldIndex opened )
	{
		if ( cell.Land is null && (world.Flags & Worldspace.WorldFlags.NoLandscape) == 0 && mount.LoadOrder.FindLand( world, cell.Index ) is { } record
			&& Landscape.Read( record.Plugin, record.Record ) is { } land )
			cell.Land = new LandBuilder( mount, land, HiddenLand( opened, cell.Index ) );
	}

	void AddLandNow( LoadedCell cell )
	{
		// Reading it twice does no harm.
		ReadLand( cell, host, world, index );
		AddLand( cell );
	}

	void AddLand( LoadedCell cell )
	{
		cell.HasLand = true;
		if ( cell.Land?.Build( $"{Mount}/{World}/land/{cell.Index.X},{cell.Index.Y}" ) is not { } model )
			return;

		using var scope = Scene.Push();
		var go = new GameObject( cell.Root, true, "Land" ) { Flags = LocalFlags, IsStatic = true };
		if ( model.MeshCount > 0 )
			go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	/// <summary>Add another part of a cell.</summary>
	void AddNext( LoadedCell cell )
	{
		if ( !cell.HasLand )
		{
			AddLand( cell );
			return;
		}

		using var scope = Scene.Push();
		if ( cell.Added < cell.References.Count )
		{
			var reference = cell.References[cell.Added++];
			// Nobody else can be relied on to have the same.
			if ( builder.Add( reference, CellObjects.Fixtures ) is { } fixture )
			{
				fixture.Flags |= LocalFlags;
				fixture.SetParent( cell.Root, true );
				if ( aggregates is not null && fixture.GetComponent<CreationFixture>() is { } part )
					aggregates.Add( part, host.FindModelLoader( part.Path ) );
			}
			return;
		}

		if ( aggregates?.BuildNext() == true )
			return;

		AddShared( cell );
		AddGrass( cell );
		cell.IsDone = true;
		cell.Prepared.Clear();
		isWaterStale = true;
		builder.Bounds.Clear();
	}

	void Unload( LoadedCell cell )
	{
		cell.IsRemoved = true;
		cells.Remove( cell.Index );
		RemoveGrass( cell );
		MoveOut( cell );
		cell.Root?.Destroy();
		isWaterStale = true;
	}
}
