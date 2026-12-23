using System.Collections.Concurrent;
using System.Threading;
using Marathon.Formats;
using Marathon.Tiger;

namespace Marathon.Game;

/// <summary>
/// One of Marathon's maps, read from the player's own packages while the scene runs: every client builds its own.
/// What can be walked on is made before the scene starts; what can be seen follows, nearest first.
/// </summary>
[Title( "Marathon Map" ), Category( "Marathon" ), Icon( "map" )]
public sealed class MarathonMap : Component
{
	const float Metre = MapModels.Metre;
	/// <summary>Fewer, as the player is already walking around.</summary>
	const int Refiners = 4;
	/// <summary>How many make what comes into sight later.</summary>
	const int Followers = 3;
	/// <summary>Finished pieces that may wait for the main thread before the workers do too.</summary>
	const int Ahead = 400;

	/// <summary>Which map, as named in the map picker.</summary>
	[Property] public string Map { get; set; }

	/// <summary>One mesh with all its places. Its model is only there while the camera is near enough to see one of them.</summary>
	sealed class Piece
	{
		public uint Tag;
		public Transform[] Transforms;
		/// <summary>For each place: 0 if too far to be seen, 1 if drawn with <see cref="Object"/>, 2 if with <see cref="Fine"/>.</summary>
		public byte[] Seen;
		/// <summary>How far from its places it can be seen; 0 for everywhere.</summary>
		public float Reach;
		/// <summary>How far from its places its finest level of detail is seen; 0 if it has none besides what is in <see cref="Object"/>.</summary>
		public float Detail;
		/// <summary>How near the camera has to be for it to cast shadows; 0 for never.</summary>
		public float Shadow;
		/// <summary>A ball around all its places.</summary>
		public Vector3 Middle;
		public float Wide;
		public SceneObject Object;
		/// <summary>The same with its finest level, drawn instead where the camera is near.</summary>
		public SceneObject Fine;
		public volatile bool Wanted, WantedFine, Making, Empty;
	}
	Piece[] _pieces = [];
	/// <summary>A tile of ground: a coarse one that is always there, and a fine one while the camera is near.</summary>
	sealed class Tile
	{
		public uint Tag;
		public BBox Box;
		public SceneObject Object, Fine;
		public bool WantedFine, Making;
	}
	readonly List<Tile> _ground = new();
	readonly ConcurrentQueue<Tile> _wishedTiles = new();
	/// <summary>The level of detail of ground that isn't near.</summary>
	const int FarGround = 2;
	MapModels.BlendMaps _blends;
	MapSolids _solids;
	readonly ConcurrentQueue<Action> _ready = new();
	/// <summary>Better materials. Any change to one makes the engine set up everything it draws anew, so they are changed many at once.</summary>
	readonly ConcurrentQueue<Action> _refined = new();
	RealTimeUntil _nextRefined;
	/// <summary>Finished models that aren't in the world yet. Whenever one is put there the engine goes over everything it draws,
	/// 50 to 80 ms on a large map, so they go in together, when <see cref="Show"/> switches things anyway.</summary>
	readonly List<Action> _arrivals = new();
	CancellationTokenSource _stop;

	int _tiles = 1;
	/// <summary>Pieces in sight that are still to be made, for tests.</summary>
	internal int Waiting => _tiles + _pieces.Count( p => p.Wanted && p.Object is null && !p.Empty );
	internal int Pieces => _ground.Count + _pieces.Count( p => p.Object is not null );
	internal int Shown => _pieces.Count( p => p.Object is { RenderingEnabled: true } || p.Fine is { RenderingEnabled: true } );
	/// <summary>Pieces that have their finest level now, for tests.</summary>
	internal int Detailed => _pieces.Count( p => p.Fine is not null );
	internal string Report = "";
	MapQuality _quality = MapQuality.Current;

	protected override async Task OnLoad()
	{
		if ( MapKind.Of( Map ) is not { } kind || MarathonMount.Current is not { } mount ) return;
		LampStrength = kind.Look.Lamps;
		_quality = MapQuality.Current;
		_stop = new();
		MapModels.Hurry = true;
		mount.KeepBlocks( BlockCache.Busy );
		(MapModels.Coarse, MapModels.Far, MapModels.MostLevels) = (_quality.Coarse, _quality.Far, _quality.Levels);
		var token = _stop.Token;
		LoadingScreen.Title = $"Loading {kind.Title}";

		var clock = System.Diagnostics.Stopwatch.StartNew();
		var layout = await GameTask.RunInThreadAsync( () => MapLayout.Read( mount, kind.Tag ) );
		if ( token.IsCancellationRequested || !this.IsValid() ) return;
		Report = $"read in {clock.ElapsedMilliseconds} ms; ";
		if ( layout.Sun is { } sun )
			foreach ( var light in Scene.GetAllComponents<DirectionalLight>() ) light.WorldRotation = Rotation.LookAt( -sun );

		LoadingScreen.Title = $"Loading {kind.Title}: ground";
		_solids = await GameTask.RunInThreadAsync( () => MapSolids.Read( mount, layout, kind.Solid * _quality.Solid ) );
		if ( token.IsCancellationRequested || !this.IsValid() ) return;
		await _solids.Around( this, Scene.GetAllComponents<SpawnPoint>().Select( x => x.WorldPosition ).ToArray(), token, 18 );
		Report += $"ground by {clock.ElapsedMilliseconds} ms; ";
		_ = Walk( _solids, token );
		_lamps = layout.Lamps.Where( l => l.Reach > 0.3f ).Select( l => new Light { Lamp = l } ).ToArray();
		LoadingScreen.Title = $"Loading {kind.Title}: scenery";
		_ = Draw( mount, layout, kind.Sight * _quality.Sight, _quality.Sizes, token );
		// The engine cleans up its memory when the loading screen goes, and making all this leaves a lot to clean up.
		while ( !_loaded && !token.IsCancellationRequested && this.IsValid() && clock.Elapsed.TotalSeconds < LongestLoad )
		{
			Take( 12 );
			await GameTask.DelayRealtime( 1 );
		}
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || MarathonMount.Current is not { } mount || MapKind.Of( Map )?.Look.Sky?.Make( mount ) is not { } sky ) return;
		foreach ( var box in Scene.GetAllComponents<SkyBox2D>() ) box.SkyMaterial = sky;
	}

	/// <summary>Seconds after which the player is let in, whatever is still missing.</summary>
	const float LongestLoad = 40;

	/// <summary>Creates what the workers have finished, for so many milliseconds.</summary>
	void Take( double most )
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while ( clock.Elapsed.TotalMilliseconds < most && _ready.TryDequeue( out var add ) ) add();
	}

	/// <summary>Makes the models in sight on worker threads, and then those that come into sight. The main thread puts them in the world, a few each frame.</summary>
	async Task Draw( MarathonMount mount, MapLayout layout, float share, float sizes, CancellationToken token )
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		var spawn = Scene.GetAllComponents<SpawnPoint>().FirstOrDefault()?.WorldPosition ?? Vector3.Zero;
		var blends = await GameTask.RunInThreadAsync( () => MapModels.BlendMaps.Read( mount, layout.Ground ) );
		await GameTask.MainThread();
		if ( token.IsCancellationRequested ) return;
		blends.Create();
		var pieces = await GameTask.RunInThreadAsync( () => Survey( mount, layout, share, sizes ) );
		await GameTask.MainThread();
		if ( token.IsCancellationRequested ) return;
		_pieces = pieces;
		_blends = blends;
		_tiles = layout.Ground.Count;
		Wish( spawn, 1 );
		var tiles = new ConcurrentQueue<uint>( layout.Ground );
		async Task Tiles()
		{
			await GameTask.WorkerThread();
			while ( !token.IsCancellationRequested && tiles.TryDequeue( out uint tile ) )
			{
				try { await Ground( mount, tile, blends ); }
				catch ( Exception e ) { Log.Warning( $"Marathon: ground {tile:x8}: {e}" ); }
				Interlocked.Decrement( ref _tiles );
			}
			await Work( mount, token, false );
		}
		await GameTask.WhenAll( Enumerable.Range( 0, _quality.Workers ).Select( _ => Tiles() ) );
		Report += $"all {_pieces.Count( p => p.Wanted )} pieces in sight of {_pieces.Length} after {clock.ElapsedMilliseconds} ms; ";
		_loaded = _arriving = true;
		MapModels.Hurry = false;
		mount.KeepBlocks( BlockCache.Idle );
		mount.Images.Trim();
		for ( int i = 0; i < Followers; i++ ) _ = Work( mount, token, true );
		int rough = mount.RoughMaterials.Count;
		async Task Refine() { while ( !token.IsCancellationRequested && await MapModels.Refine( mount, _refined.Enqueue ) ) { } }
		await GameTask.WhenAll( Enumerable.Range( 0, Refiners ).Select( _ => Refine() ) );
		Report += $"{rough} materials refined by {clock.ElapsedMilliseconds} ms; ";
		while ( !token.IsCancellationRequested )
		{
			await Refine();
			mount.Images.Trim();
			await GameTask.DelayRealtime( 500 );
		}
	}

	/// <summary>Pieces of a larger radius than this, in metres, are seen from as far as in the game on every map: walls would leave holes.</summary>
	const float Large = 5;

	/// <summary>Every mesh of the map and from where it can be seen, without its geometry.</summary>
	/// <param name="share">See <see cref="MapKind.Sight"/>.</param>
	/// <param name="sizes">See <see cref="MapQuality.Sizes"/>.</param>
	static Piece[] Survey( MarathonMount mount, MapLayout layout, float share, float sizes )
	{
		var scenery = layout.Scenery.ToArray();
		var pieces = new Piece[scenery.Length];
		mount.InParallel( (scenery.Length + 63) / 64, run =>
		{
			for ( int i = run * 64; i < Math.Min( scenery.Length, run * 64 + 64 ); i++ )
			{
				try
				{
					if ( MapModels.Sight( mount, scenery[i].Key ) is not { } sight ) continue;
					var places = scenery[i].Value.Select( p => new Transform( p.Position * Metre, p.Rotation.Normal, p.Scale ) ).ToArray();
					float radius = sight.Radius * places.Max( p => p.Scale.x );
					var box = BBox.FromPoints( places.Select( p => p.Position ) );
					pieces[i] = new()
					{
						Tag = scenery[i].Key,
						Transforms = places,
						Seen = new byte[places.Length],
						Middle = box.Center,
						Wide = box.Size.Length / 2,
						Reach = (MathF.Min( sight.Reach == 0 ? float.MaxValue : sight.Reach * (radius > Large ? 1 : share), radius * sizes ) + radius) * Metre,
					};
				}
				catch ( Exception e ) { Log.Warning( $"Marathon: map piece {scenery[i].Key:x8}: {e.Message}" ); }
			}
		} );
		return pieces.Where( p => p is not null ).ToArray();
	}

	async Task Ground( MarathonMount mount, uint tag, MapModels.BlendMaps blends )
	{
		if ( await MapModels.Ground( mount, tag, blends, FarGround ) is not { } builder ) return;
		_ready.Enqueue( () =>
		{
			var model = MarathonMount.Holding( builder.Create() );
			_ground.Add( new() { Tag = tag, Box = model.Bounds, Object = Prepare( new SceneObject( Scene.SceneWorld, model, global::Transform.Zero ), true ) } );
			_made++;
		} );
	}

	/// <summary>Makes a tile's fine version.</summary>
	async Task Ground( MarathonMount mount, Tile tile )
	{
		ModelBuilder builder = null;
		try { builder = await MapModels.Ground( mount, tile.Tag, _blends, 0 ); }
		catch ( Exception e ) { Log.Warning( $"Marathon: ground {tile.Tag:x8}: {e}" ); }
		_ready.Enqueue( () =>
		{
			var model = builder is null ? null : MarathonMount.Holding( builder.Create() );
			_made++;
			_arrivals.Add( () =>
			{
				tile.Making = false;
				if ( tile.WantedFine && model is not null ) tile.Fine = Prepare( new SceneObject( Scene.SceneWorld, model, global::Transform.Zero ), true );
			} );
		} );
	}

	/// <summary>Switches tiles of ground between coarse and fine, and asks for what is missing.</summary>
	void WishGround( Vector3 eye )
	{
		foreach ( var tile in _ground )
		{
			float away = tile.Box.ClosestPoint( eye ).Distance( eye ), near = _quality.Ground * Metre;
			tile.WantedFine = away < (tile.Fine is null ? near : near + Step);
			if ( tile.WantedFine && tile.Fine is null && !tile.Making && !_rushing )
			{
				tile.Making = true;
				_wishedTiles.Enqueue( tile );
			}
			if ( !tile.WantedFine && tile.Fine is not null )
			{
				Retire( tile.Fine );
				tile.Fine = null;
			}
			bool coarse = tile.Fine is null;
			if ( tile.Object.RenderingEnabled != coarse ) tile.Object.RenderingEnabled = coarse;
			if ( tile.Fine is { RenderingEnabled: false } ) tile.Fine.RenderingEnabled = true;
		}
	}

	/// <summary>What the camera needs and isn't there yet, nearest first. Replaced whenever the camera has moved.</summary>
	ConcurrentQueue<(Piece Piece, bool Fine)> _wished = new();
	/// <summary>Models put in the world so far, and how many that were when they were last switched.</summary>
	int _made, _shown;

	bool Idle => _wished.IsEmpty && _wishedTiles.IsEmpty;

	/// <summary>Makes what is wished for.</summary>
	/// <param name="stays">Waits for more when there is nothing left to do.</param>
	async Task Work( MarathonMount mount, CancellationToken token, bool stays )
	{
		await GameTask.WorkerThread();
		while ( !token.IsCancellationRequested )
		{
			if ( _ready.Count > Ahead )
			{
				await Task.Delay( 20 );
				continue;
			}
			if ( _wishedTiles.TryDequeue( out var tile ) )
			{
				await Ground( mount, tile );
				continue;
			}
			if ( !_wished.TryDequeue( out var wish ) )
			{
				if ( !stays ) return;
				await Task.Delay( 100 );
				continue;
			}
			var (piece, fine) = wish;
			lock ( piece )
			{
				if ( piece.Making || piece.Empty || !(fine ? piece.WantedFine : piece.Wanted) || (fine ? piece.Fine : piece.Object) is not null ) continue;
				piece.Making = true;
			}
			(ModelBuilder Builder, float Detail)? made = null;
			try { made = await MapModels.Scenery( mount, piece.Tag, fine ); }
			catch ( Exception e ) { Log.Warning( $"Marathon: map piece {piece.Tag:x8}: {e}" ); }
			_ready.Enqueue( () =>
			{
				if ( made is not { } some )
				{
					piece.Making = false;
					if ( fine ) piece.Detail = 0;
					else piece.Empty = true;
					return;
				}
				if ( !(fine ? piece.WantedFine : piece.Wanted) )
				{
					piece.Making = false;
					return;
				}
				var model = MarathonMount.Holding( some.Builder.Create() );
				_made++;
				_arrivals.Add( () =>
				{
					piece.Making = false;
					if ( !(fine ? piece.WantedFine : piece.Wanted) ) return;
					float radius = model.Bounds.Size.Length / 2 * piece.Transforms.Max( t => t.Scale.x );
					var instances = Prepare( new SceneModelInstances( Scene.SceneWorld, model ), fine && radius > Shadowed );
					if ( fine ) piece.Fine = instances;
					else
					{
						piece.Shadow = radius > Shadowed ? (ShadowReach + radius * ShadowSizes) * _quality.Shadows : 0;
						piece.Object = instances;
						piece.Detail = some.Detail == 0 ? 0 : some.Detail * Metre + radius;
					}
				} );
			} );
		}
	}

	/// <summary>Pieces with a smaller radius than this cast no shadow. The mount's own limit, for speed.</summary>
	const float Shadowed = 0.8f * Metre;
	/// <summary>Shadows are cast up to this far and this many times the piece's radius. The mount's own limit: the renderer keeps buffers for every copy that casts one, which took 1.6 GB of video memory on Cryo Archive.</summary>
	const float ShadowReach = 40 * Metre, ShadowSizes = 15;

	static SceneObject Prepare( SceneObject made, bool shadow )
	{
		made.Tags.Add( "world" );
		made.Flags.CastShadows = shadow;
		made.RenderingEnabled = false;
		return made;
	}

	/// <summary>
	/// How far the camera goes before pieces are switched again, how much farther than they can be seen they are on, how much
	/// farther than their finest level is seen they have it, and how much farther still they are kept (<see cref="MapQuality.Kept"/>).
	/// </summary>
	internal const float Step = 25 * Metre;
	/// <summary>Seconds between switching, while the map loads and after. A runner goes some 50 m in that time; what is late by that is small and far away.</summary>
	const float SoonLoading = 1.5f, Soon = 6;
	/// <summary>The camera has been put somewhere else: that can't wait.</summary>
	const float Jump = 60 * Metre;
	bool _loaded;
	/// <summary>What the camera has jumped to is still being made; it is switched on as soon as all of it is there,
	/// and again with the finest levels: some pieces lack parts without theirs.</summary>
	bool _arriving;
	Vector3 _eye;
	RealTimeUntil _next;
	RealTimeSince _switched;
	/// <summary>Faster than this, in units a second, no finest levels are made: they would be behind the camera before they are there. A runner goes some 8 m/s.</summary>
	const float Rushing = 12 * Metre;
	bool _rushing;
	/// <summary>Where the camera was a frame ago, and whether it has been put somewhere else since things were switched.</summary>
	Vector3 _last;
	bool _jumped;

	/// <summary>
	/// Switches on the copies within reach of the camera and the rest off, which saves their video memory. The graphics card
	/// hides each copy at its own distance. Whenever anything is switched the engine goes over everything that is on,
	/// which takes a good part of a frame or more, so it is done seldom and all at once. It also takes new, larger buffers
	/// each time and keeps the old ones for a while: done every second, that took 5 GB of video memory within 15 s of running.
	/// </summary>
	void Show( CameraComponent camera )
	{
		var eye = camera.WorldPosition;
		float gone = eye.Distance( _eye );
		bool more = _made != _shown && (_made > _shown * 1.25f || Idle && _ready.IsEmpty);
		bool arrived = _arriving && more && Idle && _ready.IsEmpty;
		// Once it has slowed down, what was left out on the way is due.
		_jumped |= eye.Distance( _last ) > Step;
		_last = eye;
		bool rushing = !_jumped && gone / MathF.Max( _switched, 0.5f ) > Rushing;
		bool settled = _rushing && !rushing;
		if ( gone < Step && !more && !settled || gone < Jump && !_next && !arrived ) return;
		_rushing = rushing;
		_switched = 0;
		_eye = eye;
		foreach ( var arrival in _arrivals ) arrival();
		_arrivals.Clear();
		// The engine sets everything up anew after this anyway.
		if ( _loaded ) Better();
		_shown = _made;
		_next = _loaded ? Soon : SoonLoading;
		WishGround( eye );
		// Levels of detail go by size on screen.
		Wish( eye, Math.Clamp( Screen.Width / 1920 / MathF.Tan( MathX.DegreeToRadian( Math.Clamp( camera.FieldOfView, 60, 120 ) / 2 ) ), 1, _quality.Wide ) );
		_arriving = _jumped || _arriving && (!arrived || !Idle);
		_jumped = false;
	}

	/// <summary>Works out what is to be seen from here: switches what is there, lets go of what is far away, and asks for the rest.</summary>
	void Wish( Vector3 eye, float wide )
	{
		var wished = new List<(float Away, Piece Piece, bool Fine)>();
		foreach ( var piece in _pieces )
		{
			float reach = piece.Reach == 0 ? float.MaxValue : piece.Reach * wide + _quality.Margin * Metre;
			if ( piece.Object is null && piece.Middle.Distance( eye ) - piece.Wide > reach )
			{
				piece.Wanted = false;
				continue;
			}
			float detail = piece.Detail == 0 ? 0 : piece.Detail * wide * _quality.Detail + _quality.Margin * Metre;
			float nearest = float.MaxValue;
			bool changed = false;
			int coarse = 0, fine = 0;
			for ( int i = 0; i < piece.Transforms.Length; i++ )
			{
				float away = piece.Transforms[i].Position.Distance( eye );
				nearest = MathF.Min( nearest, away );
				byte seen = piece.Object is null || away >= reach ? (byte)0 : away < detail && piece.Fine is not null ? (byte)2 : (byte)1;
				if ( seen == 1 ) coarse++;
				if ( seen == 2 ) fine++;
				changed |= seen != piece.Seen[i];
				piece.Seen[i] = seen;
			}
			piece.Wanted = nearest < (piece.Object is null || piece.Reach == 0 ? reach : reach + _quality.Kept * Metre);
			piece.WantedFine = piece.Wanted && detail > 0 && nearest < (piece.Fine is null ? detail : detail + Step);
			if ( piece.Wanted && piece.Object is null && !piece.Empty ) wished.Add( (nearest, piece, false) );
			else if ( piece.WantedFine && piece.Fine is null && !_rushing ) wished.Add( (nearest, piece, true) );
			if ( !piece.WantedFine && piece.Fine is not null )
			{
				Retire( piece.Fine );
				piece.Fine = null;
			}
			if ( piece.Object is null ) continue;
			if ( !piece.Wanted )
			{
				Retire( piece.Object );
				piece.Object = null;
				continue;
			}
			if ( changed )
			{
				Place( piece.Object, piece, 1, coarse );
				Place( piece.Fine, piece, 2, fine );
			}
			if ( piece.Object.Flags.CastShadows != nearest < piece.Shadow ) piece.Object.Flags.CastShadows = nearest < piece.Shadow;
			if ( piece.Object.RenderingEnabled != coarse > 0 ) piece.Object.RenderingEnabled = coarse > 0;
			if ( piece.Fine is not null && piece.Fine.RenderingEnabled != fine > 0 ) piece.Fine.RenderingEnabled = fine > 0;
		}
		_wished = new( wished.OrderBy( x => x.Away ).Select( x => (x.Piece, x.Fine) ) );
	}

	/// <summary>Models and materials of what was taken out of the world, and when they can go.</summary>
	static readonly Queue<(RealTimeUntil Due, object Held)> _retired = new();

	/// <summary>
	/// Takes an object out of the world. Its model stays for some seconds: the graphics card may still be drawing the
	/// last frames, and lost its way when a whole map was let go of at once.
	/// </summary>
	static void Retire( SceneObject made )
	{
		if ( made is null ) return;
		_retired.Enqueue( (5, made.Model) );
		made.Delete();
	}

	/// <summary>Gives an object only the copies seen with it. The renderer keeps room for every copy of what is on, seen or not.</summary>
	static void Place( SceneObject made, Piece piece, byte seen, int count )
	{
		if ( count == 0 || made is not SceneModelInstances instances ) return;
		var some = new Transform[count];
		for ( int i = 0, n = 0; i < piece.Seen.Length; i++ ) if ( piece.Seen[i] == seen ) some[n++] = piece.Transforms[i];
		instances.SetInstances( some );
	}

	/// <summary>Keeps what is around every player and enemy solid.</summary>
	async Task Follow( CancellationToken token )
	{
		while ( !token.IsCancellationRequested && this.IsValid() )
		{
			var near = Scene.GetAllComponents<PlayerController>().Select( x => x.WorldPosition ).Concat( Scene.GetAllComponents<NavMeshAgent>().Select( x => x.WorldPosition ) ).ToList();
			if ( Scene.Camera is { } camera ) near.Add( camera.WorldPosition );
			if ( _solids is not { } solids ) return;
			await solids.Around( this, near, token );
			await GameTask.DelayRealtime( 100 );
		}
	}

	/// <summary>The engine's size of a tile of the navigation mesh.</summary>
	const float NavTile = 1024;

	/// <summary>
	/// Keeps a navigation mesh around the enemies, and none without any. The engine would build the whole map's on every core at
	/// once and keep what each worked in, some 50 MB; that took nearly a gigabyte. So it gets its bounds while nothing counts as
	/// solid, and then one tile at a time.
	/// </summary>
	async Task Walk( MapSolids solids, CancellationToken token )
	{
		_ = Follow( token );
		if ( Scene.NavMesh is not { IsEnabled: true } nav || solids.Bounds is not { } bounds ) return;
		bool Over() => token.IsCancellationRequested || !this.IsValid();
		while ( nav.IsGenerating && !Over() ) await GameTask.DelayRealtime( 100 );
		if ( Over() ) return;
		nav.CustomBounds = true;
		nav.Bounds = bounds;
		bool bodies = nav.IncludeStaticBodies;
		nav.IncludeStaticBodies = false;
		try { await nav.Generate( Scene.PhysicsWorld ); }
		finally { nav.IncludeStaticBodies = bodies; }

		float walked = _quality.Walked * Metre;
		var built = new HashSet<(int X, int Y)>();
		static int Of( float x ) => (int)MathF.Floor( x / NavTile );
		static Vector3 Middle( (int X, int Y) t ) => new Vector3( t.X + 0.5f, t.Y + 0.5f ) * NavTile;
		while ( !Over() )
		{
			var near = Scene.GetAllComponents<NavMeshAgent>().Select( x => x.WorldPosition.WithZ( 0 ) ).ToArray();
			if ( near.Length == 0 )
			{
				await GameTask.DelayRealtime( 250 );
				continue;
			}
			// A tile made before all that stands in it was solid is made again.
			foreach ( var square in solids.TakeNew( near, walked + NavTile, 64 ) )
				for ( int x = Of( square.Mins.x ); x <= Of( square.Maxs.x ); x++ )
					for ( int y = Of( square.Mins.y ); y <= Of( square.Maxs.y ); y++ )
						built.Remove( (x, y) );
			float Away( (int X, int Y) t ) => near.Min( p => p.Distance( Middle( t ) ) );
			foreach ( var tile in built.Where( t => Away( t ) > walked * 1.6f + NavTile ).Take( 2 ).ToArray() )
			{
				nav.UnloadTile( Middle( tile ) );
				built.Remove( tile );
			}
			int reach = (int)MathF.Ceiling( walked / NavTile );
			var next = MapSolids.Around( near.Select( p => (Of( p.x ), Of( p.y )) ), reach )
				.Where( t => !built.Contains( t ) )
				.Select( t => (Tile: t, Away: Away( t )) ).Where( t => t.Away < walked ).OrderBy( t => t.Away )
				.Select( t => ((int X, int Y)?)t.Tile ).FirstOrDefault();
			if ( next is not { } some )
			{
				await GameTask.DelayRealtime( 250 );
				continue;
			}
			built.Add( some );
			await nav.GenerateTile( Scene.PhysicsWorld, Middle( some ) );
			await GameTask.Yield();
		}
	}

	/// <summary>A lamp, and its light while it is lit.</summary>
	sealed class Light
	{
		public MapLamps.Lamp Lamp;
		public SceneLight Object;
		public float Away, Share;
	}

	Light[] _lamps = [];
	const float LampRange = 45;
	RealTimeUntil _lampsNext;
	/// <summary>
	/// Lights that were put out, to be used again elsewhere. Taking one out of the world moves another object to its number, and
	/// then the engine goes over everything it draws; moving and colouring them costs nothing.
	/// </summary>
	readonly Stack<SceneLight> _outPoints = new(), _outSpots = new();
	static readonly Vector3 Away = Vector3.Down * 5000 * Metre;

	/// <summary>Lights the lamps nearest the camera. They come up and go out gradually at the edge of its range.</summary>
	void LightLamps( Vector3 eye )
	{
		if ( !_lampsNext ) return;
		_lampsNext = 0.1f;
		eye /= Metre;
		foreach ( var light in _lamps ) light.Away = light.Lamp.Position.Distance( eye ) - light.Lamp.Reach;
		var near = _lamps.Where( x => x.Away < LampRange ).OrderBy( x => x.Away ).Take( _quality.Lamps ).ToHashSet();
		float edge = near.Count == _quality.Lamps ? near.Max( x => x.Away ) : LampRange;
		foreach ( var light in _lamps )
		{
			if ( !near.Contains( light ) )
			{
				if ( light.Object is null ) continue;
				light.Object.LightColor = Color.Black;
				light.Object.Position = Away;
				(light.Lamp.Cone < 0 ? _outPoints : _outSpots).Push( light.Object );
				light.Object = null;
				continue;
			}
			var lamp = light.Lamp;
			if ( light.Object is null )
			{
				var at = lamp.Position * Metre;
				if ( (lamp.Cone < 0 ? _outPoints : _outSpots).TryPop( out var again ) )
				{
					light.Object = again;
					again.Position = at;
					again.Radius = lamp.Reach * Metre;
				}
				else light.Object = lamp.Cone < 0 ? new ScenePointLight( Scene.SceneWorld, at, lamp.Reach * Metre, Color.Black ) : new SceneSpotLight( Scene.SceneWorld, at, Color.Black ) { Radius = lamp.Reach * Metre };
				if ( light.Object is SceneSpotLight spot )
				{
					spot.ConeInner = 5;
					spot.ConeOuter = Math.Clamp( MathF.Acos( lamp.Cone ).RadianToDegree(), 10, 85 );
					spot.Rotation = Rotation.LookAt( lamp.Rotation * Vector3.Left );
				}
				light.Object.ShadowsEnabled = false;
				light.Object.QuadraticAttenuation = 1;
				light.Share = 0;
			}
			// Any change to a light costs the engine time, so it goes in steps.
			float share = MathF.Ceiling( Math.Clamp( (edge - light.Away) / 6, 0, 1 ) * 4 ) / 4;
			if ( share == light.Share ) continue;
			light.Share = share;
			// The game's lamps span five hundredfold in strength, under an exposure that adapts.
			var c = lamp.Color;
			float strength = MathF.Max( c.x, MathF.Max( c.y, c.z ) );
			c *= LampStrength * MathF.Pow( strength, 0.6f ) / strength * share;
			light.Object.LightColor = new Color( c.x, c.y, c.z );
		}
	}

	/// <summary>See <see cref="MapLook.Lamps"/>.</summary>
	internal float LampStrength = 0.5f;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) { _ready.Clear(); return; }
		while ( _retired.TryPeek( out var oldest ) && oldest.Due ) _retired.Dequeue();
		var clock = System.Diagnostics.Stopwatch.StartNew();
		Cost = default;
		Take( 6 );
		if ( _loaded && _nextRefined && !_refined.IsEmpty ) Better();

		Cost.Made = clock.Elapsed.TotalMilliseconds;
		if ( Scene.Camera is not { } camera ) return;
		LightLamps( camera.WorldPosition );
		Cost.Lit = clock.Elapsed.TotalMilliseconds;
		Show( camera );
		Cost.Shown = clock.Elapsed.TotalMilliseconds;
	}

	/// <summary>Puts better materials to use, as many as a frame can take.</summary>
	void Better()
	{
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while ( clock.Elapsed.TotalMilliseconds < 6 && _refined.TryDequeue( out var refine ) ) refine();
		_nextRefined = Soon * 1.5f;
	}

	/// <summary>Milliseconds since the start of the last update by when pieces were made, lamps lit and pieces switched, for tests.</summary>
	internal (double Made, double Lit, double Shown) Cost;

	protected override void OnDestroy()
	{
		_stop?.Cancel();
		if ( MarathonMount.Current is { } mount )
		{
			mount.KeepBlocks( BlockCache.Idle );
			mount.Images.Trim();
			// Not at once, for the same reason as the models: a material nobody holds is emptied, even one being drawn.
			lock ( mount.MapMaterials )
			{
				_retired.Enqueue( (5, mount.MapMaterials.ToArray()) );
				mount.MapMaterials.Clear();
			}
			_retired.Enqueue( (5, mount.RoughMaterials.ToArray()) );
			mount.RoughMaterials.Clear();
		}
		_ready.Clear();
		_arrivals.Clear();
		_refined.Clear();
		foreach ( var piece in _pieces )
		{
			Retire( piece.Object );
			Retire( piece.Fine );
		}
		_pieces = [];
		foreach ( var tile in _ground )
		{
			Retire( tile.Object );
			Retire( tile.Fine );
		}
		_ground.Clear();
		foreach ( var light in _lamps ) light.Object?.Delete();
		foreach ( var light in _outPoints.Concat( _outSpots ) ) light.Delete();
		_outPoints.Clear();
		_outSpots.Clear();
		_lamps = [];
		_solids = null;
	}
}

/// <summary>What a map holds, gathered from its tables.</summary>
internal sealed class MapLayout
{
	/// <summary>Every mesh of scenery, with all its places.</summary>
	public readonly Dictionary<uint, List<StaticScenery.Place>> Scenery = new();
	public readonly HashSet<uint> Ground = new();
	/// <summary>Tags that say what is solid (class 8080A66C).</summary>
	public readonly HashSet<uint> Solids = new();
	public readonly List<MapLamps.Lamp> Lamps = new();
	public readonly List<MapTable.Row> Things = new();
	/// <summary>The way to the sun, at the time of day the map is played at.</summary>
	public Vector3? Sun;

	const uint SceneryHolder = 0x808082D5, GroundClass = 0x80808567, SolidClass = 0x8080A66C, LampClass = 0x8080854B, DayClass = 0x80808346, PathsClass = 0x80808349, PathClass = 0x8080ACD3;

	/// <summary>
	/// A map's day: the time it is played at (0x18, a share of the day) and a tag that names four paths (0x10). The first is the
	/// sun's: ways to it, evenly spread over the day, from 0x70 on. That it is the sun's is read off the pictures: it fits the light in them.
	/// </summary>
	static Vector3? SunOf( MarathonMount mount, MapTable.Row row )
	{
		if ( row.At + 0x20 > row.Table.Length ) return null;
		uint paths = TigerArray.U32( row.Table, row.At + 0x10 );
		if ( mount.TagClass( paths ) != PathsClass || mount.ReadTag( paths ) is not { Length: >= 0x14 } all ) return null;
		uint first = TigerArray.U32( all, 0x10 );
		if ( mount.TagClass( first ) != PathClass || mount.ReadTag( first ) is not { Length: >= 0x80 } path ) return null;
		int count = (path.Length - 0x70) / 16, at = 0x70 + Math.Clamp( (int)(BitConverter.ToSingle( row.Table, row.At + 0x18 ) * count), 0, count - 1 ) * 16;
		var way = new Vector3( BitConverter.ToSingle( path, at ), BitConverter.ToSingle( path, at + 4 ), BitConverter.ToSingle( path, at + 8 ) );
		return MathF.Abs( way.Length - 1 ) < 0.05f ? way : null;
	}

	public static MapLayout Read( MarathonMount mount, uint map )
	{
		var layout = new MapLayout();
		var areas = new HashSet<uint>();
		// Data blocks name their contents a few words in.
		uint Find( MapTable.Row row, uint wanted )
		{
			for ( int at = row.At; at + 4 <= Math.Min( row.Table.Length, row.At + 0x40 ); at += 4 )
				if ( mount.TagClass( TigerArray.U32( row.Table, at ) ) == wanted ) return TigerArray.U32( row.Table, at );
			return 0;
		}

		foreach ( uint container in MapTable.Containers( mount.ReadTag( map ), mount.Hash64 ) )
		{
			if ( mount.ReadTag( container ) is not { } tables ) continue;
			foreach ( uint table in MapTable.Tables( tables ) )
			{
				if ( mount.ReadTag( table ) is not { } rows ) continue;
				foreach ( var row in MapTable.Rows( rows ) )
				{
					switch ( row.Data )
					{
						case MapTable.Scenery:
							if ( Find( row, SceneryHolder ) is > 0 and var holder && areas.Add( holder ) && mount.ReadTag( TigerArray.U32( mount.ReadTag( holder ), 8 ) ) is { } area )
								foreach ( var (mesh, places) in StaticScenery.Read( area ).Meshes )
								{
									if ( !layout.Scenery.TryGetValue( mesh, out var all ) ) layout.Scenery[mesh] = all = new();
									all.AddRange( places );
								}
							break;
						case MapTable.Terrain:
							if ( Find( row, GroundClass ) is > 0 and var tile ) layout.Ground.Add( tile );
							break;
						case MapTable.Collision:
							if ( Find( row, SolidClass ) is > 0 and var solid ) layout.Solids.Add( solid );
							break;
						case MapTable.Lights:
							if ( Find( row, LampClass ) is > 0 and var lamps ) layout.Lamps.AddRange( MapLamps.Read( mount.ReadTag( lamps ), mount.ReadTag, mount.ReadTagData ) );
							break;
						case DayClass:
							layout.Sun = SunOf( mount, row );
							layout.Things.Add( row );
							break;
						default:
							layout.Things.Add( row );
							break;
					}
				}
			}
		}
		return layout;
	}
}

/// <summary>
/// A map's collision. The ground is there all the time. Everything else, some 37 million triangles on a large map,
/// is made in squares around whoever needs it, and let go once they have left.
/// </summary>
internal sealed class MapSolids
{
	const float Metre = MapModels.Metre, Cell = 12;
	/// <summary>See <see cref="MapKind.Solid"/>. Squares go when half as far again.</summary>
	readonly float _near;
	float Far => _near * 1.45f;
	MapSolids( float near ) => _near = near;
	const int Workers = 8;

	/// <summary>A shape where it stands; its axes include its scale. A wide one is in every square it covers, each with its part of it.</summary>
	readonly record struct Place( uint Shape, Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin, bool Wide = false )
	{
		public Vector3 At( Vector3 p ) => Origin + X * p.x + Y * p.y + Z * p.z;
	}

	MarathonMount _mount;
	readonly List<Place> _ground = new();
	readonly Dictionary<(int X, int Y), List<Place>> _squares = new();
	readonly Dictionary<(int X, int Y), GameObject> _made = new();
	/// <summary>Shapes read lately. All of them together would be some 37 million triangles, so they go when there are too many.</summary>
	readonly ConcurrentDictionary<uint, HavokShape.Mesh> _shapes = new();
	int _shapeIndices;
	const int MostShapeIndices = 2_000_000;
	readonly HashSet<(int X, int Y)> _making = new();
	/// <summary>Whether the ground has been asked for, and whether the squares around the first places are made.</summary>
	bool _started, _ready;
	/// <summary>Squares where players start, which have to be there before they are.</summary>
	readonly HashSet<(int X, int Y)> _kept = new();
	const int Most = 4000;
	const double Budget = 1.5;
	float _lastFrame;
	double _spent;

	/// <summary>Squares the navigation mesh doesn't know yet, and ones it has had. What it knows stays when a square goes.</summary>
	readonly HashSet<(int X, int Y)> _new = new(), _known = new();

	internal int Made => _made.Count;
	internal int Unwalked => _new.Count;

	/// <summary>Everything solid, with room above and below.</summary>
	public BBox? Bounds
	{
		get
		{
			var all = _squares.Values.SelectMany( x => x ).Select( x => x.Origin * Metre ).ToArray();
			return all.Length == 0 ? null : BBox.FromPoints( all ).Grow( 30 * Metre );
		}
	}

	/// <summary>Squares of a grid and those up to this many away from them, each once.</summary>
	public static IEnumerable<(int X, int Y)> Around( IEnumerable<(int X, int Y)> squares, int reach )
	{
		var steps = Enumerable.Range( -reach, reach * 2 + 1 );
		return squares.Distinct().SelectMany( k => steps.SelectMany( x => steps.Select( y => (k.X + x, k.Y + y) ) ) ).Distinct();
	}

	/// <summary>Squares that have become solid within reach of any of these places, nearest first, each of them once.</summary>
	public List<BBox> TakeNew( IReadOnlyList<Vector3> places, float reach, int most )
	{
		static BBox Box( (int X, int Y) k ) => new( new Vector3( k.X, k.Y ) * Cell * Metre, new Vector3( k.X + 1, k.Y + 1 ) * Cell * Metre );
		var some = _new.Select( k => (Key: k, Away: places.Count == 0 ? float.MaxValue : places.Min( p => p.WithZ( 0 ).Distance( Box( k ).Center ) )) )
			.Where( k => k.Away < reach ).OrderBy( k => k.Away ).Take( most ).ToArray();
		foreach ( var (key, _) in some )
		{
			_new.Remove( key );
			_known.Add( key );
		}
		return some.Select( k => Box( k.Key ) ).ToList();
	}

	public static MapSolids Read( MarathonMount mount, MapLayout layout, float near )
	{
		var solids = new MapSolids( near ) { _mount = mount };
		var placed = new List<Place>();
		foreach ( uint tag in layout.Solids )
		{
			var d = mount.ReadTag( tag );
			var (count, list) = TigerArray.Of( d, 0x48 );
			foreach ( var p in HavokShape.Places( mount.ReadTag( TigerArray.U32( d, 0x58 ) ) ) )
			{
				if ( p.Shape >= count || TigerArray.U32( d, list + p.Shape * 4 ) is 0 or 0xFFFFFFFF ) continue;
				placed.Add( new( TigerArray.U32( d, list + p.Shape * 4 ), p.X * p.Scale.x, p.Y * p.Scale.y, p.Z * p.Scale.z, p.Origin ) );
			}
			var (grounds, stands) = TigerArray.Of( d, 0x18 );
			for ( int i = 0; i < grounds; i++ )
				if ( mount.ReadTag( TigerArray.U32( d, stands + i * 4 ) ) is { } holder )
					solids._ground.Add( new( TigerArray.U32( holder, 0x10 ), new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), Vector3.Zero ) );
		}

		var shapes = placed.Where( p => !p.Origin.IsNearZeroLength ).Select( p => p.Shape ).Distinct().ToArray();
		var boxes = new BBox?[shapes.Length];
		mount.InParallel( shapes.Length, i => boxes[i] = HavokShape.Box( mount.ReadTag( shapes[i] ) ) );
		var sizes = shapes.Zip( boxes ).ToDictionary( x => x.First, x => x.Second );
		foreach ( var place in placed )
		{
			// Ground is made in map coordinates, so it has no place of its own.
			if ( place.Origin.IsNearZeroLength ) { solids._ground.Add( place ); continue; }
			if ( sizes[place.Shape] is not { } size ) continue;
			// Some floors reach hundreds of metres from their origin: going by that alone, they would be gone under a player's feet.
			var covers = BBox.FromPoints( size.Corners.Select( place.At ) );
			var (from, to, home) = (Square( covers.Mins ), Square( covers.Maxs ), Square( place.Origin ));
			bool wide = from.X < home.X - 1 || from.Y < home.Y - 1 || to.X > home.X + 1 || to.Y > home.Y + 1;
			if ( !wide ) (from, to) = (home, home);
			for ( int x = from.X; x <= to.X; x++ )
				for ( int y = from.Y; y <= to.Y; y++ )
				{
					if ( !solids._squares.TryGetValue( (x, y), out var square ) ) solids._squares[(x, y)] = square = new();
					square.Add( place with { Wide = wide } );
				}
		}
		return solids;
	}

	static (int X, int Y) Square( Vector3 metres ) => ((int)MathF.Floor( metres.x / Cell ), (int)MathF.Floor( metres.y / Cell ));

	/// <summary>Makes the squares near any of these places, nearest first, and removes those far from all of them.</summary>
	public async Task Around( Component map, IReadOnlyList<Vector3> places, CancellationToken token, float near = 0 )
	{
		if ( near == 0 ) near = _near;
		if ( !_started )
		{
			_started = true;
			int each = Math.Max( 1, (_ground.Count + Workers - 1) / Workers );
			await GameTask.WhenAll( _ground.Chunk( each ).Select( ( x, i ) => Make( map, $"ground {i}", x, token, null ) ) );
		}
		float Away( (int X, int Y) key )
		{
			var middle = new Vector2( key.X + 0.5f, key.Y + 0.5f ) * Cell;
			return places.Count == 0 ? float.MaxValue : places.Min( p => Vector2.Distance( new Vector2( p.x, p.y ) / Metre, middle ) );
		}
		foreach ( var (key, made) in _made.Where( x => !_kept.Contains( x.Key ) && Away( x.Key ) > Far ).Take( 4 ).ToArray() )
		{
			made?.Destroy();
			_made.Remove( key );
			_new.Remove( key );
		}

		int reach = (int)MathF.Ceiling( near / Cell );
		var wanted = Around( places.Select( p => Square( p / Metre ) ), reach )
			.Where( k => _squares.ContainsKey( k ) && !_made.ContainsKey( k ) && !_making.Contains( k ) )
			.Select( k => (Key: k, Away: Away( k )) ).Where( k => k.Away < near ).OrderBy( k => k.Away )
			.Select( k => k.Key ).ToArray();
		if ( !_ready ) _kept.UnionWith( wanted );
		// A few at a time, so that a moving player's new surroundings are asked for again before all the old ones are done.
		foreach ( var group in wanted.Take( !_ready ? int.MaxValue : Workers * 6 ).Chunk( Workers ) )
		{
			if ( token.IsCancellationRequested || !map.IsValid() ) return;
			foreach ( var k in group ) _making.Add( k );
			try { await GameTask.WhenAll( group.Select( k => Make( map, $"solid {k.X} {k.Y}", _squares[k], token, k ) ) ); }
			finally { foreach ( var k in group ) _making.Remove( k ); }
		}
		_ready = true;
	}

	/// <summary>A shape's triangles, or null if it can't be read.</summary>
	HavokShape.Mesh Shape( uint tag )
	{
		if ( _shapes.TryGetValue( tag, out var mesh ) ) return mesh;
		try { mesh = HavokShape.Read( _mount.ReadTag( tag ) ); }
		catch ( Exception e ) { Log.Warning( $"Marathon: collision {tag:x8}: {e.Message}" ); }
		if ( Interlocked.Add( ref _shapeIndices, mesh?.Indices.Count ?? 0 ) > MostShapeIndices )
		{
			_shapes.Clear();
			Interlocked.Exchange( ref _shapeIndices, 0 );
		}
		return _shapes[tag] = mesh;
	}

	/// <summary>All triangles of these shapes in map coordinates; of the wide ones only those that touch the square.</summary>
	(List<Vector3> Points, List<int> Indices) Gather( IReadOnlyList<Place> places, (int X, int Y)? key )
	{
		var points = new List<Vector3>();
		var indices = new List<int>();
		foreach ( var place in places )
		{
			if ( Shape( place.Shape ) is not { Indices.Count: > 0 } mesh ) continue;
			if ( !place.Wide || key is not { } square )
			{
				int first = points.Count;
				foreach ( var p in mesh.Points ) points.Add( place.At( p ) * Metre );
				foreach ( int k in mesh.Indices ) indices.Add( first + k );
				continue;
			}
			var (low, high) = (new Vector2( square.X, square.Y ) * Cell, new Vector2( square.X + 1, square.Y + 1 ) * Cell);
			var numbers = new Dictionary<int, int>();
			for ( int i = 0; i + 2 < mesh.Indices.Count; i += 3 )
			{
				Vector3 a = place.At( mesh.Points[mesh.Indices[i]] ), b = place.At( mesh.Points[mesh.Indices[i + 1]] ), c = place.At( mesh.Points[mesh.Indices[i + 2]] );
				var (least, most) = (Vector3.Min( a, Vector3.Min( b, c ) ), Vector3.Max( a, Vector3.Max( b, c ) ));
				if ( least.x > high.x || least.y > high.y || most.x < low.x || most.y < low.y ) continue;
				for ( int k = i; k < i + 3; k++ )
				{
					if ( !numbers.TryGetValue( mesh.Indices[k], out int number ) )
					{
						numbers[mesh.Indices[k]] = number = points.Count;
						points.Add( place.At( mesh.Points[mesh.Indices[k]] ) * Metre );
					}
					indices.Add( number );
				}
			}
		}
		return (points, indices);
	}

	async Task Make( Component map, string name, IReadOnlyList<Place> places, CancellationToken token, (int, int)? key )
	{
		var builders = await GameTask.RunInThreadAsync( () =>
		{
			var (points, indices) = Gather( places, key );
			var chunks = new List<ModelBuilder>();
			for ( int start = 0; start < indices.Count; start += Most * 3 )
			{
				var some = indices.GetRange( start, Math.Min( Most * 3, indices.Count - start ) );
				var numbers = new Dictionary<int, int>();
				var used = new List<Vector3>();
				for ( int i = 0; i < some.Count; i++ )
				{
					if ( !numbers.TryGetValue( some[i], out int number ) )
					{
						numbers[some[i]] = number = used.Count;
						used.Add( points[some[i]] );
					}
					some[i] = number;
				}
				chunks.Add( Model.Builder.WithName( $"marathon {name}" ).AddCollisionMesh( used, some ) );
			}
			return chunks;
		} );
		await GameTask.MainThread();
		if ( token.IsCancellationRequested || !map.IsValid() ) return;
		GameObject cell = null;
		foreach ( var builder in builders )
		{
			// The physics engine takes a few milliseconds over each, so only so many go in one frame.
			while ( key is not null && _ready && _lastFrame == Time.Now && _spent > Budget && !token.IsCancellationRequested ) await GameTask.Yield();
			if ( token.IsCancellationRequested || !map.IsValid() )
			{
				cell?.Destroy();
				return;
			}
			if ( _lastFrame != Time.Now ) (_lastFrame, _spent) = (Time.Now, 0);
			var clock = System.Diagnostics.Stopwatch.StartNew();
			if ( cell is null )
			{
				cell = new GameObject( map.GameObject, true, name ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
				cell.Tags.Add( "world", "solid" );
			}
			var collider = cell.AddComponent<ModelCollider>( false );
			collider.Static = true;
			collider.Model = builder.Create();
			collider.Enabled = true;
			_spent += clock.Elapsed.TotalMilliseconds;
		}
		if ( key is not { } k ) return;
		if ( _made.TryGetValue( k, out var old ) ) old?.Destroy();
		_made[k] = cell;
		if ( cell is not null && !_known.Contains( k ) ) _new.Add( k );
	}
}
