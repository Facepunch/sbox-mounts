using System.Diagnostics;
using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>Fills a map with everything the game has in it: the level itself, its props, something to walk on and the places where players start.</summary>
[Hide]
public sealed class MapFiller : Component
{
	/// <summary>Only parts of the level that are close to each other share a model, so that the rest can be left out of view.</summary>
	const float CellSize = 1024;
	/// <summary>How far from where players start things are still solid, and the light in the air is known. What's further out is only there to look at.</summary>
	const float SolidMargin = 3000, LightMargin = 1100;
	/// <summary>Things on a wall are drawn this far in front of it.</summary>
	const float DecalLift = 0.15f;
	/// <summary>Props that are smaller can't be bumped into.</summary>
	const float SmallestSolid = 20;
	/// <summary>How long to build before the game may draw again, in milliseconds.</summary>
	const int BuildTime = 12;
	/// <summary>The sky shader's number for plain colours.</summary>
	const int SkyFormat = 1;
	/// <summary>The tag of walls that can't be seen and only stop players.</summary>
	const string ClipTag = "playerclip";
	/// <summary>The tag of everything that belongs to the map.</summary>
	internal const string LevelTag = Footing.LevelTag;

	internal static MapFiller Of( Scene scene ) => scene?.GetAllComponents<MapFiller>().FirstOrDefault( x => x.IsFilled );
	/// <summary>Where everyone starts, by what the game calls such a place.</summary>
	internal Dictionary<string, Transform[]> Starts { get; private set; } = [];
	/// <summary>Which way is north, and the corner of the picture from above that is in the northwest, with the one across.</summary>
	internal float North { get; private set; }
	internal (Vector3 NorthWest, Vector3 SouthEast)? Corners { get; private set; }
	internal MapSides Sides { get; private set; }
	/// <summary>Where helicopters fly.</summary>
	internal HeliPaths Helicopters { get; private set; }
	/// <summary>What sides can fight for.</summary>
	internal GoalMark[] Goals { get; private set; } = [];
	/// <summary>Where other planes and missiles come from.</summary>
	internal SkyMarks Sky { get; private set; }

	/// <summary>Which one, see <see cref="MapKind.Id"/>.</summary>
	[Property] public string Map { get; set; }

	/// <summary>The engine finds these again by name, and only while someone still has them.</summary>
	readonly List<Model> _models = [];
	/// <summary>Everything the map is painted with.</summary>
	MaterialCache _paints;
	MapLight _light;
	Texture _sky;

	/// <summary>Whether everything is there.</summary>
	public bool IsFilled { get; private set; }

	sealed record Cell( Vector3 At, (ModelPiece Piece, int Sheet)[] Pieces, bool Solid, bool Shade );
	sealed record Prop( string Model, Transform At, bool Solid );
	/// <summary>A part of the level that's a thing of its own, such as a window, with what's solid about it.</summary>
	sealed record Part( int Shape, Transform At, (ModelPiece Piece, int Sheet)[] Pieces, ZoneBrush[] Blocks );
	sealed record Plan( Cell[] Cells, Prop[] Props, Dictionary<string, ModelPiece[]> Shapes, Part[] Parts, (string Name, ZoneBrush[] Blocks)[] Clips, Dictionary<string, Transform[]> Places, float North, (Vector3, Vector3)? Corners, (AreaBlock[] Blocks, float Damage)[] Areas, MapLight Light, Pixels[] SkyFaces, MapScript Script, MapVision Vision, byte[] Colors, (Vector3 Way, Color Color)? Sun, HeliPaths Helicopters, GoalMark[] Goals, SkyMarks Sky, ClimbMarks.Block[] Climbs );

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
		_paints = new( game, $"maps/{Map}/materials" );
		Plan plan = null;
		await GameTask.RunInThreadAsync( () => plan = Read( game, kind ) );
		await GameTask.MainThread();
		if ( plan is null || !this.IsValid() ) return;
		_light = plan.Light;
		Sky = plan.Sky;
		Goals = plan.Goals;
		(Starts, North, Corners, Sides, Helicopters) = (plan.Places, plan.North, plan.Corners, MapSides.Of( game, kind ), plan.Helicopters);
		await Build( plan );
		if ( !this.IsValid() ) return;
		IsFilled = true;
		game.LogInfo( $"Modern Warfare 2 map {Map}: {plan.Cells.Length} cells, {plan.Props.Length} props, {plan.Clips.Sum( x => x.Blocks.Length )} blocks, {plan.Script.Effects.Length} effects and {plan.Script.Sounds.Length} sounds in {clock.Elapsed.TotalSeconds:0.0} s" );
	}

	static Transform PlaceOf( Dictionary<string, string> thing )
	{
		var turn = thing.GetValueOrDefault( "angles" ) is { } angles ? Vector3.Parse( angles ) : new Vector3( 0, thing.GetValueOrDefault( "angle" ).ToFloat(), 0 );
		return new( Vector3.Parse( thing.GetValueOrDefault( "origin" ) ?? "0 0 0" ), new Angles( turn.x, turn.y, turn.z ).ToRotation() );
	}

	/// <summary>Whether something is always there. The rest belongs to a way to play, or shows up once a bomb went off.</summary>
	static bool IsAlwaysThere( Dictionary<string, string> thing ) => !thing.ContainsKey( "script_gameobjectname" ) && thing.GetValueOrDefault( "targetname" ) is not ("exploder" or "exploderchunk" or "oldschool_pickup" or "hq_hardpoint" or "flag_descriptor" or "flag_primary" or "flag_secondary");

	/// <summary>The number of the part of the level that something looks like, or 0.</summary>
	static int ShapeOf( Dictionary<string, string> thing ) => thing.GetValueOrDefault( "model" ) is ['*', ..] name ? name[1..].ToInt() : 0;

	Plan Read( GameMount game, MapKind kind )
	{
		var zone = game.GetZone( kind.Zone );
		if ( zone.Assets.World is not { } world || _paints is not { } paints ) return null;
		var things = zone.Assets.Entities;
		Transform[] startsOf( string name ) => things.Where( x => x.GetValueOrDefault( "classname" ) == name ).Select( PlaceOf ).ToArray();
		var (alone, teams) = (startsOf( "mp_dm_spawn" ), startsOf( "mp_tdm_spawn" ));
		var starts = alone.Length > 0 ? alone : teams;
		var played = starts.Length == 0 ? new BBox( new Vector3( -4096 ), new Vector3( 4096 ) ) : BBox.FromPoints( alone.Concat( teams ).Select( x => x.Position ) );
		var solid = played.Grow( SolidMargin );
		var light = MapLight.Read( zone.Assets, new BBox( played.Mins - new Vector3( LightMargin, LightMargin, 0 ), played.Maxs + new Vector3( LightMargin, LightMargin, 0 ) ) );

		(ZoneWorldSurface Surface, ZoneMaterial Material, ModelPiece Piece)[] seen( ZoneWorldSurface[] all ) => all.Where( x => x.TriangleCount > 0 && x.Material is not null )
			.Select( x => (Surface: x, Material: game.Resolve( x.Material ) ?? x.Material) ).Where( x => !IsHidden( x.Material ) )
			.Select( x => (x.Surface, x.Material, Piece: ModelPiece.Read( zone, x.Surface, IsDecal( x.Material ) ? DecalLift : 0 )) ).Where( x => x.Piece is not null )
			.SelectMany( x => IsDecal( x.Material ) ? x.Piece.Faded().Select( y => (x.Surface, x.Material, y) ) : [x] ).ToArray();
		(ModelPiece, int)[] join( IEnumerable<(ZoneWorldSurface Surface, ZoneMaterial Material, ModelPiece Piece)> all, Vector3 move ) => all.GroupBy( x => (x.Material, x.Piece.Strip, Sheet: light.Has( x.Surface.Sheet ) && !IsPlain( x.Material ) ? x.Surface.Sheet : -1) )
			.Select( x => (ModelPiece.Join( x.Key.Material, x.Key.Strip, x.Select( y => y.Piece ), move ), x.Key.Sheet) ).ToArray();

		var surfaces = seen( world.Surfaces );
		var cells = surfaces.GroupBy( x => (Place: CellOf( x.Piece.Bounds.Center ), Shade: MaterialCache.IsShade( x.Material )) )
			.Select( cell =>
			{
				var at = (cell.Key.Place + 0.5f) * CellSize;
				return new Cell( at, join( cell, -at ), !cell.Key.Shade && solid.Overlaps( BBox.FromPositionAndSize( at, CellSize ) ), cell.Key.Shade );
			} ).ToArray();

		var blocks = zone.Assets.Clip?.Models ?? [];
		var separate = things.Where( x => x.GetValueOrDefault( "classname" ) == "script_brushmodel" && IsAlwaysThere( x ) ).Select( x => (Shape: ShapeOf( x ), At: PlaceOf( x )) ).Where( x => x.Shape > 0 && x.Shape < world.Shapes.Length )
			.Select( x => (x.Shape, x.At, Seen: seen( world.Shapes[x.Shape] )) ).ToArray();
		var parts = separate.Select( x => new Part( x.Shape, x.At, join( x.Seen, Vector3.Zero ), x.Shape < blocks.Length ? blocks[x.Shape] : [] ) ).ToArray();
		light.Paint( surfaces.Where( x => x.Surface.Lamp > 0 ).Select( x => (x.Piece, global::Transform.Zero, x.Surface.Sheet, x.Surface.Lamp) )
			.Concat( separate.SelectMany( x => x.Seen.Where( y => y.Surface.Lamp > 0 ).Select( y => (y.Piece, x.At, y.Surface.Sheet, y.Surface.Lamp) ) ) ).ToArray() );

		var props = world.Models.Where( x => x.Name is not null ).Select( x => new Prop( x.Name.TrimStart( ',' ), PlaceOf( x ), solid.Contains( new Vector3( x.Origin[0], x.Origin[1], x.Origin[2] ) ) ) )
			.Concat( things.Where( x => x.GetValueOrDefault( "classname" ) == "script_model" && x.ContainsKey( "model" ) && IsAlwaysThere( x ) ).Select( x => new Prop( x["model"], PlaceOf( x ), true ) ) ).ToArray();
		var shapes = new Dictionary<string, ModelPiece[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in props.Select( x => x.Model ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( game.ReadShape( zone, name ) is { Length: > 0 } pieces ) shapes[name] = pieces.Where( x => !IsHidden( game.Resolve( x.Material ) ) ).Select( x => x.Still() ).ToArray();

		// The first are the level's own, and the others belong to windows and the like
		var clips = blocks.Length == 0 ? [] : blocks[0].Where( x => x.Corners.Length > 11 && (x.Stops & (ZoneClip.Solid | ZoneClip.Players)) != 0 ).GroupBy( x => CellOf( new Vector3( x.Corners[0], x.Corners[1], x.Corners[2] ) ) )
			.Select( x => ($"{x.Key.x:0}_{x.Key.y:0}_{x.Key.z:0}", x.ToArray()) ).ToArray();
		var areas = things.Where( x => x.GetValueOrDefault( "classname" ) == "trigger_hurt" && IsAlwaysThere( x ) && ShapeOf( x ) is var i && i > 0 && i < blocks.Length )
			.Select( x => (blocks[ShapeOf( x )].Select( y => AreaOf( y, PlaceOf( x ).Position ) ).Where( y => y is not null ).ToArray(), MathF.Max( 1, x.GetValueOrDefault( "dmg" ).ToFloat( 10 ) )) ).ToArray();

		Sandbox.Utility.Parallel.ForEach( cells.SelectMany( x => x.Pieces ).Concat( parts.SelectMany( x => x.Pieces ) ).Select( x => x.Piece ).Concat( shapes.Values.SelectMany( x => x ) ).Select( x => x.Material ).Distinct(), paints.Prepare );
		(Vector3, Color)? sun = zone.Assets.Lamps.FirstOrDefault( x => x.Shape == ZoneLamp.Kind.Sun ) is { } own ? (new Vector3( own.Way[0], own.Way[1], own.Way[2] ), new Color( RealLight.Linear( own.Color[0] ), RealLight.Linear( own.Color[1] ), RealLight.Linear( own.Color[2] ) )) : null;
		var script = MapScript.Read( zone.Assets, kind.Zone );
		var vision = MapVision.Read( game.VisionOf( script.Vision ) );
		var places = things.Where( x => x.GetValueOrDefault( "classname" )?.StartsWith( "mp_" ) == true ).GroupBy( x => x["classname"] ).ToDictionary( x => x.Key, x => x.Select( PlaceOf ).ToArray() );
		float north = (things.FirstOrDefault( x => x.GetValueOrDefault( "classname" ) == "worldspawn" )?.GetValueOrDefault( "northyaw" )).ToFloat();
		return new( cells, props, shapes, parts, clips, places, north, CornersOf( things.Where( x => x.GetValueOrDefault( "targetname" ) == "minimap_corner" ).Select( x => PlaceOf( x ).Position ).ToArray(), north ), areas, light, game.ReadSky( world.SkyImage ), script, vision, vision?.Table( MapColors.Limited( MapColors.Bright ) ), sun, HeliPaths.Read( things ), GoalMark.Read( things.ToArray(), PlaceOf ), SkyMarks.Read( things ),
			blocks.Length == 0 ? [] : blocks[0].Where( x => x.Climbs is not null && x.Corners.Length > 0 ).Select( x => new ClimbMarks.Block( x.Climbs.Select( y => (new Vector3( y.X, y.Y, y.Z ), y.Far, y.Flags) ).ToArray(), BBox.FromPoints( x.Corners.Chunk( 3 ).Select( y => new Vector3( y[0], y[1], y[2] ) ) ) ) ).ToArray() );
	}

	/// <summary>The game marks two corners of its picture, but not which ones. The picture is a square, so there's more on it than between the marks when those are further apart one way.</summary>
	static (Vector3, Vector3)? CornersOf( Vector3[] marks, float north )
	{
		if ( marks.Length != 2 ) return null;
		var turn = Rotation.FromYaw( north );
		var (a, b) = (turn.Inverse * marks[0].WithZ( 0 ), turn.Inverse * marks[1].WithZ( 0 ));
		var (middle, half) = ((a + b) / 2, MathF.Max( MathF.Abs( a.x - b.x ), MathF.Abs( a.y - b.y ) ) / 2);
		var corner = new Vector3( half, half, 0 );
		return (turn * (middle + corner), turn * (middle - corner));
	}

	static AreaBlock AreaOf( ZoneBrush block, Vector3 move )
	{
		if ( block.Corners.Length < 12 ) return null;
		var corners = Enumerable.Range( 0, block.Corners.Length / 3 ).Select( x => new Vector3( block.Corners[x * 3], block.Corners[x * 3 + 1], block.Corners[x * 3 + 2] ) + move );
		return new( BBox.FromPoints( corners ), block.Sides.Select( x => new Plane( new Vector3( x.X, x.Y, x.Z ), x.Far + Vector3.Dot( move, new Vector3( x.X, x.Y, x.Z ) ) ) ).ToArray() );
	}

	/// <summary>How far around the places to start at bots find their way.</summary>
	const float WalkMargin = 1500, WalkHeight = 700;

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

		if ( plan.SkyFaces is not null ) ShowSky( plan.SkyFaces );
		if ( plan.Script.Fog is { } haze ) MapFog.PutUp( Child( GameObject, "Fog", global::Transform.Zero ), haze );
		var colors = Child( GameObject, "Colors", global::Transform.Zero ).AddComponent<MapColors>();
		(colors.Vision, colors.Table) = (plan.Vision, plan.Colors is null || Application.IsDedicatedServer ? null : MapVision.Upload( plan.Colors, $"mw2_colors_{Map}" ));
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
		root.AddComponent<ClimbMarks>().Blocks = plan.Climbs;
		// Some have scenery for miles, and finding ways through all of that would take minutes
		if ( plan.Places.Values.SelectMany( x => x ).Select( x => x.Position ).ToArray() is { Length: > 0 } walked )
		{
			var margin = new Vector3( WalkMargin, WalkMargin, WalkHeight );
			var area = BBox.FromPoints( walked );
			(Scene.NavMesh.CustomBounds, Scene.NavMesh.Bounds) = (true, new BBox( area.Mins - margin, area.Maxs + margin ));
			BotSoldier.Connect( Scene.NavMesh );
		}
		foreach ( var start in plan.Places.GetValueOrDefault( "mp_dm_spawn" ) ?? plan.Places.GetValueOrDefault( "mp_tdm_spawn" ) ?? [] ) Child( root, "Start", start.WithPosition( start.Position + Vector3.Up ) ).AddComponent<SpawnPoint>();
		foreach ( var cell in plan.Cells )
		{
			var part = Child( root, "Level", new Transform( cell.At ) );
			Show( part, Create( $"{(cell.Shade ? "shade" : "level")}_{cell.At.x:0}_{cell.At.y:0}_{cell.At.z:0}", cell.Pieces, cell.Solid ), cell.Solid );
			if ( cell.Shade ) part.GetComponent<ModelRenderer>().RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
			if ( !await Rest() ) return;
		}
		foreach ( var part in plan.Parts )
		{
			var thing = Child( root, "Part", part.At );
			if ( part.Pieces.Length > 0 ) Show( thing, Create( $"part_{part.Shape}", part.Pieces, true ), true );
			AddClips( thing, $"part_{part.Shape}", part.Blocks );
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
			AddClips( root, name, blocks );
			if ( !await Rest() ) return;
		}
		if ( plan.Areas.Length > 0 ) Child( root, "Deadly", global::Transform.Zero ).AddComponent<DeadlyArea>().Areas = plan.Areas;
		var sounds = Child( root, "Sounds", global::Transform.Zero ).AddComponent<MapSounds>();
		(sounds.Ambience, sounds.Places) = (plan.Script.Ambience, plan.Script.Sounds);
		foreach ( var effect in plan.Script.Effects ) Effects.PlayScenery( Scene, effect.Name, effect.At, effect.Repeat );
	}

	/// <summary>Walls that can't be seen. They only stop players, as what everyone can see has its own shape.</summary>
	void AddClips( GameObject on, string name, ZoneBrush[] blocks )
	{
		var solid = blocks.Where( x => x.Corners.Length > 11 && (x.Stops & (ZoneClip.Solid | ZoneClip.Players)) != 0 ).ToArray();
		if ( solid.Length == 0 ) return;
		var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/clip_{name}.vmdl" );
		foreach ( var block in solid ) builder.AddCollisionHull( Enumerable.Range( 0, block.Corners.Length / 3 ).Select( x => new Vector3( block.Corners[x * 3], block.Corners[x * 3 + 1], block.Corners[x * 3 + 2] ) ).ToList() );
		var model = builder.Create();
		_models.Add( model );
		var wall = Child( on, "Clip", on.WorldTransform );
		wall.Tags.Add( ClipTag );
		var collider = wall.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}

	SkyBox2D _skyBox;
	Material _skyLook;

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

	protected override void OnUpdate()
	{
		// The host's can arrive later than the map is done
		if ( _skyBox.IsValid() && _skyBox.SkyMaterial != _skyLook ) _skyBox.SkyMaterial = _skyLook;
	}

	static GameObject Child( GameObject parent, string name, Transform at )
	{
		// Everyone reads the map from their own copy of the game
		var child = new GameObject( parent, true, name ) { NetworkMode = NetworkMode.Never, WorldTransform = at };
		child.Flags |= GameObjectFlags.NotSaved;
		child.Tags.Add( "world", LevelTag );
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
			// What each triangle is made of, by the order in which the model knows them
			var grounds = new List<int>();
			var made = new List<byte>();
			foreach ( var (piece, _) in pieces.Where( x => !IsDecal( x.Piece.Material ) && !MaterialCache.IsLeaves( x.Piece.Material ) ) )
			{
				int first = positions.Count, ground = piece.Material?.Ground ?? 0;
				if ( !grounds.Contains( ground ) )
				{
					grounds.Add( ground );
					builder.AddSurface( Ground.Get( ground ) );
				}
				positions.AddRange( piece.Vertices.Select( x => x.Position ) );
				triangles.AddRange( piece.Indices.Select( x => first + x ) );
				made.AddRange( Enumerable.Repeat( (byte)grounds.IndexOf( ground ), piece.Indices.Length / 3 ) );
			}
			if ( triangles.Count > 0 )
			{
				builder.AddCollisionMesh( positions, triangles, made );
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
	static string[] Plants => ["grass", "fern", "shrub", "ground_cover", "vine", "hedgerow", "sapling", "weed", "bush", "cattail", "clump", "ivy", "flower"];

	/// <summary>Whether it is drawn over what's behind it, instead of hiding that.</summary>
	static bool IsDecal( ZoneMaterial material ) => material is not null && ((material.StateBits >> 4 & 15) is 6 or 2 || MaterialCache.Darkens( material ));

	/// <summary>Whether the light of the map doesn't change how it looks.</summary>
	static bool IsPlain( ZoneMaterial material ) => material.TechniqueSet.Contains( "unlit" );

	/// <summary>Whether it's only there for the game's tools or its glare, is the sky, which is drawn another way, or is a beam of light, which
	/// the game fades by the side that it's seen from.</summary>
	static bool IsHidden( ZoneMaterial material ) => material is not null && (material.TechniqueSet.TrimStart( ',' ) is "wc_tools" or "wc_sky" || material.TechniqueSet.Contains( "distfalloff" ) || material.TechniqueSet.Contains( "falloff_add" ) || material.Name.Contains( "hdrportal" ) || material.Name.Contains( "$default3d" ));

	static Vector3 CellOf( Vector3 at ) => new( MathF.Floor( at.x / CellSize ), MathF.Floor( at.y / CellSize ), MathF.Floor( at.z / CellSize ) );
}
