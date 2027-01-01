using System.Diagnostics;
using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>Fills a map with everything the game has in it: the level itself, its props, something to walk on and the places where players start.</summary>
[Hide]
public sealed partial class MapFiller : Component
{
	/// <summary>Only parts of the level that are close to each other share a model, so that the rest can be left out of view.</summary>
	const float CellSize = 1024;
	/// <summary>How far from where the zombies walk things are still solid. What's further out is only there to look at.</summary>
	const float SolidMargin = 1024;
	/// <summary>Things on a wall are drawn this far in front of it.</summary>
	const float DecalLift = 0.15f;
	/// <summary>Props that are smaller can't be bumped into.</summary>
	const float SmallestSolid = 20;
	/// <summary>How long to build before the game may draw again, in milliseconds.</summary>
	const int BuildTime = 12;
	/// <summary>What maps share, such as the colours of the first one.</summary>
	const string SharedZone = "common";
	/// <summary>The sky shader's number for plain colours.</summary>
	const int SkyFormat = 1;
	/// <summary>Tags of walls that can't be seen. Some are only for players or for zombies.</summary>
	const string ClipTag = "playerclip", NotForZombies = "nonav", NotForPlayers = "bolt";

	/// <summary>Which one, see <see cref="MapKind.Id"/>.</summary>
	[Property] public string Map { get; set; }

	/// <summary>The engine finds these again by name, and only while someone still has them.</summary>
	readonly List<Model> _models = [];
	/// <summary>Everything the map is painted with.</summary>
	MaterialCache _paints;
	MapLight _light;
	Texture _sky;
	SkyBox2D _skyBox;
	Material _skyLook;

	/// <summary>Whether everything is there.</summary>
	public bool IsFilled { get; private set; }
	/// <summary>Where everything is that belongs to the rounds, once it's all there.</summary>
	internal MapLayout Layout { get; private set; }
	/// <summary>The ways that zombies go by.</summary>
	internal PathNodes Nodes { get; private set; }

	sealed record Cell( Vector3 At, (ModelPiece Piece, int Sheet)[] Pieces, bool Solid, bool Shade );
	sealed record Prop( string Model, Transform At, bool Solid );
	/// <param name="Movers">What the shapes of things that can move look like, by their numbers.</param>
	/// <param name="Hulls">What's solid about those.</param>
	sealed record Plan( Cell[] Cells, Prop[] Props, Dictionary<string, ModelPiece[]> Shapes, (string Name, ZoneBrush[] Blocks)[] Clips, MapLayout Layout, ZoneNode[] Paths, Dictionary<int, (ModelPiece Piece, int Sheet)[]> Movers, ZoneBrush[][] Hulls, MapLight Light, Pixels[] Sky, CloudLayer[] Clouds, MapVision Vision, byte[] Colors, (Vector3 Way, Color Color)? Sun );

	protected override void OnDestroy()
	{
		_paints?.Empty();
		_paints = null;
		_light?.Clear();
		_light = null;
		_sky?.Dispose();
		_sky = null;
		_models.Clear();
	}

	protected override async Task OnLoad()
	{
		if ( Scene.IsEditor || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } game || MapKind.Find( Map ) is not { } kind || !game.HasZone( kind.Zone ) ) return;
		var clock = Stopwatch.StartNew();
		// The engine would let everyone jump down from anywhere and through walls
		Scene.NavMesh.GenerateLinks = false;
		_paints = new( game, $"maps/{Map}/materials" );
		Plan plan = null;
		await GameTask.RunInThreadAsync( () => plan = Read( game, kind ) );
		await GameTask.MainThread();
		if ( plan is null || !this.IsValid() ) return;
		_light = plan.Light;
		await Build( plan );
		if ( !this.IsValid() ) return;
		Layout = plan.Layout;
		if ( Networking.IsHost ) Nodes = new( Scene, plan.Paths, plan.Layout.Jumps );
		IsFilled = true;
		_ = game.Sounds?.Prepare( plan.Layout.Life.Names );
		game.LogInfo( $"World at War map {Map}: {plan.Cells.Length} cells, {plan.Props.Length} props and {plan.Clips.Sum( x => x.Blocks.Length )} blocks in {clock.Elapsed.TotalSeconds:0.0} s" );
	}

	/// <summary>Lamps come on with the power.</summary>
	protected override void OnUpdate()
	{
		// The host's can arrive later than the map is done
		if ( _skyBox.IsValid() && _skyBox.SkyMaterial != _skyLook ) _skyBox.SkyMaterial = _skyLook;
		if ( IsFilled ) _light?.Switch( ZombiesMode.Current is { IsPowered: true } );
	}

	Plan Read( GameMount game, MapKind kind )
	{
		var zone = game.GetZone( kind.Zone );
		if ( zone.Assets.World is not { } world || _paints is not { } paints ) return null;
		var things = zone.Assets.Entities;
		var walked = things.Where( x => x.GetValueOrDefault( "classname" ) == "node_pathnode" ).Select( x => MapLayout.PlaceOf( x ).Position ).ToArray();
		var layout = MapLayout.Read( things, kind, zone.Assets.ReadFile );
		var played = walked.Length == 0 ? new BBox( new Vector3( -4096 ), new Vector3( 4096 ) ) : BBox.FromPoints( walked );
		var solid = played.Grow( SolidMargin );
		var light = MapLight.Read( zone.Assets, played );

		var surfaces = world.Surfaces.Where( x => x.TriangleCount > 0 && x.Material is not null && !IsHidden( x.Material ) )
			.Select( x => (Surface: x, Material: game.Resolve( x.Material ) ?? x.Material) )
			.Select( x => (x.Surface, x.Material, Piece: ModelPiece.Read( zone, x.Surface, IsDecal( x.Material ) ? DecalLift : 0 )) ).Where( x => x.Piece is not null ).ToArray();
		var cells = surfaces.GroupBy( x => (Place: CellOf( x.Piece.Bounds.Center ), Shade: MaterialCache.IsShade( x.Material )) )
			.Select( cell =>
			{
				var at = (cell.Key.Place + 0.5f) * CellSize;
				var parts = cell.GroupBy( x => (x.Material, Sheet: light.Has( x.Surface.Sheet ) && !IsPlain( x.Material ) ? x.Surface.Sheet : -1) )
					.Select( x => (ModelPiece.Join( x.Key.Material, x.Select( y => y.Piece ), -at ), x.Key.Sheet) ).ToArray();
				return new Cell( at, parts, !cell.Key.Shade && solid.Overlaps( BBox.FromPositionAndSize( at, CellSize ) ), cell.Key.Shade );
			} ).ToArray();

		var props = world.Models.Where( x => x.Name is not null ).Select( x => new Prop( x.Name.TrimStart( ',' ), PlaceOf( x ), solid.Contains( new Vector3( x.Origin[0], x.Origin[1], x.Origin[2] ) ) ) )
			.Concat( things.Where( x => x.GetValueOrDefault( "classname" ) == "script_model" && x.ContainsKey( "model" ) && !layout.IsUsed( x ) ).Select( x => new Prop( x["model"], MapLayout.PlaceOf( x ), true ) ) ).ToArray();
		var shapes = new Dictionary<string, ModelPiece[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in props.Select( x => x.Model ).Concat( layout.AllParts.SelectMany( x => x.Model is null ? [] : new[] { x.Model, $"{x.Model}_on" } ) ).Concat( layout.Life.Barrels.Length == 0 ? [] : [ScenePlan.BrokenBarrel] ).Concat( layout.Teleport is null && layout.Traps.Length == 0 ? [] : [TeleportPlan.LampRed, TeleportPlan.LampGreen] ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( zone.Assets.Models.TryGetValue( name, out var model ) && ModelPiece.Read( zone, model ) is { Length: > 0 } pieces ) shapes[name] = pieces.Select( x => x.Still() ).ToArray();
		// Machines that this map never had are in others
		foreach ( var name in layout.Machines.Where( x => x.Added ).SelectMany( x => new[] { x.Shape.Model, $"{x.Shape.Model}_on", x.Sign?.Model } ).Where( x => x is not null && !shapes.ContainsKey( x ) ) )
			if ( game.FindShape( name ) is { } other ) shapes[name] = ModelPiece.Read( other.Zone, other.Model ).Select( x => x.Still() ).ToArray();

		var movers = layout.AllParts.Where( x => !x.IsWall && x.Shape > 0 && x.Shape < world.Shapes.Length ).Select( x => x.Shape ).Distinct().ToDictionary( x => x, x => world.Shapes[x].Where( y => y.TriangleCount > 0 && y.Material is not null && !IsHidden( y.Material ) )
			.Select( y => (Surface: y, Material: game.Resolve( y.Material ) ?? y.Material) ).Select( y => (y.Surface, y.Material, Piece: ModelPiece.Read( zone, y.Surface, IsDecal( y.Material ) ? DecalLift : 0 )) ).Where( y => y.Piece is not null )
			.GroupBy( y => (y.Material, Sheet: light.Has( y.Surface.Sheet ) && !IsPlain( y.Material ) ? y.Surface.Sheet : -1) ).Select( y => (Piece: ModelPiece.Join( y.Key.Material, y.Select( z => z.Piece ), Vector3.Zero ), y.Key.Sheet) ).ToArray() );

		// Doors and the like are seen from their own middle
		var moved = layout.AllParts.Where( x => !x.IsWall && x.Shape > 0 && x.Shape < world.Shapes.Length ).DistinctBy( x => x.Shape )
			.SelectMany( x => world.Shapes[x.Shape].Where( y => y.TriangleCount > 0 && y.Lamp > 0 && y.Material is not null && !IsHidden( y.Material ) ).Select( y => (Piece: ModelPiece.Read( zone, y, 0 ), x.At, y.Sheet, y.Lamp) ) ).Where( x => x.Piece is not null );
		light.Paint( surfaces.Where( x => x.Surface.Lamp > 0 ).Select( x => (x.Piece, global::Transform.Zero, x.Surface.Sheet, x.Surface.Lamp) ).Concat( moved ).ToArray() );

		// The first are the level's own, and the others belong to doors and the like
		var clips = zone.Assets.Clip is { Models.Length: > 0 } clip
			? clip.Models[0].Where( x => x.Corners.Length > 2 ).GroupBy( x => CellOf( new Vector3( x.Corners[0], x.Corners[1], x.Corners[2] ) ) ).Select( x => ($"{x.Key.x:0}_{x.Key.y:0}_{x.Key.z:0}", x.ToArray()) ).ToArray() : [];

		Sandbox.Utility.Parallel.ForEach( cells.SelectMany( x => x.Pieces ).Concat( movers.Values.SelectMany( x => x ) ).Select( x => x.Piece ).Concat( shapes.Values.SelectMany( x => x ) ).Select( x => x.Material ).Distinct(), paints.Prepare );
		(Vector3, Color)? sun = world.Sun is { } own ? (new Vector3( own.Way[0], own.Way[1], own.Way[2] ), new Color( RealLight.Linear( own.Color[0] ), RealLight.Linear( own.Color[1] ), RealLight.Linear( own.Color[2] ) )) : null;
		var dome = ReadDome( zone, things );
		Pixels? picture( ZoneMaterial of ) => of.Textures.FirstOrDefault( x => x.Semantic == 2 ).Image is { } image ? game.ReadImage( image ) : null;
		var vision = MapVision.Read( zone.Assets.ReadFile( kind.Vision ) ?? game.GetZone( SharedZone )?.Assets.ReadFile( kind.Vision ) );
		return new( cells, props, shapes, clips, layout, zone.Assets.Paths, movers, zone.Assets.Clip?.Models ?? [], light, SkyPainter.Paint( dome, picture ) ?? game.ReadSky( world.SkyImage ), SkyPainter.CloudsOf( dome, picture ), vision, vision?.Table( 1 ), sun );
	}

	/// <summary>The sky as players see it, which the first of a map's things names.</summary>
	static ModelPiece[] ReadDome( Zone zone, Dictionary<string, string>[] things )
	{
		if ( things.FirstOrDefault( x => x.GetValueOrDefault( "classname" ) == "worldspawn" )?.GetValueOrDefault( "skyboxmodel" ) is not { } name || !zone.Assets.Models.TryGetValue( name, out var model ) ) return [];
		return ModelPiece.ReadSky( zone, model );
	}

	async Task Build( Plan plan )
	{
		var clock = Stopwatch.StartNew();
		async Task<bool> Rest()
		{
			if ( clock.ElapsedMilliseconds > BuildTime )
			{
				await GameTask.DelayRealtime( 1 );
				clock.Restart();
			}
			return this.IsValid();
		}

		if ( plan.Sky is not null ) ShowSky( plan.Sky );
		if ( plan.Clouds.Length > 0 ) Child( GameObject, "Clouds", global::Transform.Zero ).AddComponent<MapClouds>().Layers = plan.Clouds;
		var colors = Child( GameObject, "Colors", global::Transform.Zero ).AddComponent<MapColors>();
		(colors.Vision, colors.Table) = (plan.Vision, plan.Colors is null || Application.IsDedicatedServer ? null : MapVision.Upload( plan.Colors, $"waw_colors_{Map}" ));
		if ( plan.Sun is { } own && Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( x => x.GameObject.Root == GameObject.Root ) is { } sun )
		{
			sun.WorldRotation = Rotation.LookAt( -own.Way );
			sun.LightColor = own.Color;
		}
		// The sky would shine on everything too, even indoors
		foreach ( var sky in Scene.GetAllComponents<SkyBox2D>().Where( x => x.GameObject.Root == GameObject.Root ) ) sky.SkyIndirectLighting = false;

		// First somewhere to stand
		var root = Child( GameObject, "Level", global::Transform.Zero );
		_light?.PutUpGrid( ( name, at ) => Child( root, name, at ) );
		foreach ( var start in plan.Layout.Starts ) Child( root, "Start", start.WithPosition( start.Position + Vector3.Up ) ).AddComponent<SpawnPoint>();
		foreach ( var cell in plan.Cells )
		{
			var part = Child( root, "Level", new Transform( cell.At ) );
			Show( part, Create( $"{(cell.Shade ? "shade" : "level")}_{cell.At.x:0}_{cell.At.y:0}_{cell.At.z:0}", cell.Pieces, cell.Solid ), cell.Solid );
			if ( cell.Shade ) part.GetComponent<ModelRenderer>().RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
			if ( !await Rest() ) return;
		}

		var models = new Dictionary<(string, bool), Model>();
		foreach ( var prop in plan.Props )
		{
			if ( !plan.Shapes.TryGetValue( prop.Model, out var pieces ) ) continue;
			var size = pieces.Select( x => x.Bounds ).Aggregate( ( a, b ) => a.AddBBox( b ) ).Size * prop.At.Scale;
			bool bumps = prop.Solid && !IsPlant( prop.Model ) && MathF.Max( size.x, MathF.Max( size.y, size.z ) ) > SmallestSolid;
			if ( !models.TryGetValue( (prop.Model, bumps), out var model ) ) models[(prop.Model, bumps)] = model = Create( $"{prop.Model}{(bumps ? "_solid" : "")}", pieces.Select( x => (x, -1) ).ToArray(), bumps );
			Show( Child( root, prop.Model, prop.At ), model, bumps );
			if ( !await Rest() ) return;
		}

		foreach ( var (name, blocks) in plan.Clips )
		{
			AddClips( root, name, blocks, global::Transform.Zero );
			if ( !await Rest() ) return;
		}
		await BuildThings( root, plan, Rest );
	}

	/// <summary>Walls that can't be seen: for everyone, only for players or only for zombies.</summary>
	/// <param name="seen">Bullets don't go through.</param>
	void AddClips( GameObject root, string name, ZoneBrush[] blocks, Transform at, bool seen = false )
	{
		foreach ( var group in blocks.GroupBy( x => (Players: (x.Stops & (ZoneClip.Solid | ZoneClip.Players)) != 0, Zombies: (x.Stops & (ZoneClip.Solid | ZoneClip.Monsters)) != 0) ).Where( x => x.Key.Players || x.Key.Zombies ) )
		{
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/clip_{name}_{group.Key.Players}_{group.Key.Zombies}.vmdl" );
			foreach ( var block in group ) builder.AddCollisionHull( Enumerable.Range( 0, block.Corners.Length / 3 ).Select( x => new Vector3( block.Corners[x * 3], block.Corners[x * 3 + 1], block.Corners[x * 3 + 2] ) ).ToList() );
			var model = builder.Create();
			_models.Add( model );
			var wall = Child( root, "Clip", at );
			if ( !seen ) wall.Tags.Add( ClipTag );
			if ( !group.Key.Zombies ) wall.Tags.Add( NotForZombies );
			if ( !group.Key.Players ) wall.Tags.Add( NotForPlayers );
			var collider = wall.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
	}

	/// <summary>Put up the map's own sky in place of the one that was there while it loaded.</summary>
	void ShowSky( Pixels[] sides )
	{
		if ( Scene.GetAllComponents<SkyBox2D>().FirstOrDefault( x => x.GameObject.Root == GameObject.Root ) is not { } sky ) return;
		int size = sides[0].Width;
		_sky = Texture.CreateCube( size, size, ImageFormat.RGBA8888 ).WithName( $"{Map}_sky" ).WithData( sides.SelectMany( TextureDecoder.ToRgba ).ToArray() ).Finish();
		// Who joins looks for the host's by its name first, and nothing that has the same name works after that
		var material = Material.Create( $"mount://{GameMount.Id}/maps/{Map}/sky_{Guid.NewGuid():N}.vmat", "shaders/sky.shader", false );
		material.SetFeature( "F_TEXTURE_FORMAT2", SkyFormat );
		material.Set( "g_tSkyTexture", _sky );
		(_skyBox, _skyLook) = (sky, material);
		sky.SkyMaterial = material;
		sky.Tint = Color.White;
	}

	static GameObject Child( GameObject parent, string name, Transform at )
	{
		// Everyone reads the map from their own copy of the game
		var child = new GameObject( parent, true, name ) { NetworkMode = NetworkMode.Never, WorldTransform = at };
		child.Flags |= GameObjectFlags.NotSaved;
		child.Tags.Add( "world" );
		return child;
	}

	static void Show( GameObject on, Model model, bool solid )
	{
		on.AddComponent<ModelRenderer>().Model = model;
		if ( !solid ) return;
		var collider = on.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	Model Create( string name, (ModelPiece Piece, int Sheet)[] pieces, bool solid )
	{
		var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/{name}.vmdl" );
		foreach ( var (piece, sheet) in pieces ) builder.AddMesh( sheet < 0 ? piece.ToMesh( _paints ) : piece.ToMesh( _paints, _light, sheet ) );
		if ( solid )
		{
			var positions = new List<Vector3>();
			var triangles = new List<int>();
			foreach ( var (piece, _) in pieces.Where( x => !IsDecal( x.Piece.Material ) && !MaterialCache.IsLeaves( x.Piece.Material ) ) )
			{
				int first = positions.Count;
				positions.AddRange( piece.Vertices.Select( x => x.Position ) );
				triangles.AddRange( piece.Indices.Select( x => first + x ) );
			}
			if ( triangles.Count > 0 )
			{
				builder.AddCollisionMesh( positions, triangles );
				builder.AddTraceMesh( positions, triangles );
			}
		}
		var model = builder.Create();
		_models.Add( model );
		return model;
	}

	static Transform PlaceOf( ZoneWorldModel model ) => new( new Vector3( model.Origin[0], model.Origin[1], model.Origin[2] ),
		Rotation.LookAt( new Vector3( model.Axes[0], model.Axes[1], model.Axes[2] ), new Vector3( model.Axes[6], model.Axes[7], model.Axes[8] ) ), model.Scale );

	/// <summary>Everyone walks through these. Trees are something else.</summary>
	static bool IsPlant( string model ) => model.StartsWith( "foliage_" ) && Plants.Any( model.Contains );
	static string[] Plants => ["grass", "fern", "shrub", "ground_cover", "rice", "vine", "hedgerow", "sapling", "weed", "bush"];

	/// <summary>Whether it is drawn over what's behind it, instead of hiding that.</summary>
	static bool IsDecal( ZoneMaterial material ) => (material.StateBits >> 4 & 15) is 6 or 2 || MaterialCache.Darkens( material );

	/// <summary>Whether the light of the map doesn't change how it looks.</summary>
	static bool IsPlain( ZoneMaterial material ) => material.TechniqueSet.Contains( "unlit" );

	/// <summary>Whether it's only there for the game's tools, or is the sky, which is drawn another way.</summary>
	static bool IsHidden( ZoneMaterial material ) => material.TechniqueSet.TrimStart( ',' ) is "wc_tools" or "wc_sky" || material.Name.Contains( "$default3d" );

	static Vector3 CellOf( Vector3 at ) => new( MathF.Floor( at.x / CellSize ), MathF.Floor( at.y / CellSize ), MathF.Floor( at.z / CellSize ) );
}
