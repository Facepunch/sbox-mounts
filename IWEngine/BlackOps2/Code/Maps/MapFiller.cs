using System.Diagnostics;
using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>Fills a map with everything the game has in it: the level itself, its props, something to walk on and the places where players start.</summary>
[Hide]
public sealed partial class MapFiller : Component
{
	/// <summary>Only parts of the level that are close to each other share a model, so that the rest can be left out of view.</summary>
	const float CellSize = 1536;
	/// <summary>How far from where the zombies walk things are still solid. The mountains around are only there to look at.</summary>
	const float SolidMargin = 1024;
	/// <summary>How far around where the zombies walk things get their light from the map.</summary>
	const float LightMargin = 300;
	/// <summary>How far outside of the part that's played on things are still shown.</summary>
	const float ViewMargin = 3000;
	/// <summary>Things on a wall are drawn this far in front of it.</summary>
	const float DecalLift = 0.15f;
	/// <summary>Props that are smaller can't be bumped into.</summary>
	const float SmallestSolid = 20;
	/// <summary>How far from the start and end of a jump there has to be something to walk on.</summary>
	const float JumpReach = 40;
	/// <summary>How long to build before the game may draw again, in milliseconds.</summary>
	const int BuildTime = 12;
	/// <summary>The sky shader's number for plain colours.</summary>
	const int SkyFormat = 1;
	/// <summary>How close a machine has to be to be in the place of rubble, and how often to look.</summary>
	const float RubbleReach = 100, RubbleStep = 0.25f;
	/// <summary>Tags of walls that can't be seen. Bullets and the like go through them, and some are only for players or for zombies.</summary>
	internal const string ClipTag = "playerclip";
	// The engine lets players through what has the second, and zombies stand on it
	const string NotForZombies = "nonav", NotForPlayers = "bolt";
	/// <summary>The tag of what everyone slides down.</summary>
	internal const string SlipTag = "slippery";

	/// <summary>Which one, see <see cref="MapKind.Id"/>.</summary>
	[Property] public string Map { get; set; }

	/// <summary>The engine finds these again by name, and only while someone still has them.</summary>
	readonly List<Model> _models = [];
	Texture _sky;
	SkyBox2D _skyBox;
	Material _skyLook;
	/// <summary>Everything the map is painted with.</summary>
	MaterialCache _paints;
	MapLight _light;
	/// <summary>Whether everything is there.</summary>
	public bool IsFilled { get; private set; }
	/// <summary>There's nothing left to wait for, whether it worked or not.</summary>
	internal bool IsReady { get; private set; }
	internal MapLayout Layout { get; private set; }
	readonly List<GameObject> _rubble = [];
	TimeUntil _nextLook;

	sealed record Plan( List<(Vector3 At, (ModelPiece Piece, int Sheet)[] Pieces, bool Solid, bool Shade, int Room)> Cells, Dictionary<string, ModelPiece[]> Shapes, List<(string Model, Transform At, bool Solid, float Far, int[] Rooms)> Props, List<(string Name, Transform At, ZoneBrush[] Blocks)> Clips, MapLayout Layout, MapLight Light, byte[] Sky, int SkySize, BoardMoves[] Boards, PropPlan[] Movers, MapScript Script, Dictionary<string, RideModel> Rides )
	{
		/// <summary>Finished things in pieces, one for each part and what's left at the end.</summary>
		public Dictionary<string, ModelPiece[][]> Splits { get; init; } = [];
		public ZoneNode[] Paths { get; init; } = [];
		public ZoneCells Rooms { get; init; }
		public Dictionary<Device, (RideModel Model, ModelPiece[] Top, Vector3 Pivot)> Gears { get; init; } = [];
	}

	/// <summary>The ways that zombies go by.</summary>
	internal PathNodes Nodes { get; private set; }
	/// <summary>Which parts of the map are next to each other.</summary>
	internal (string From, string To)[] Neighbors { get; private set; } = [];
	readonly List<(Vector3 From, Vector3 To)> _waysIn = [];

	/// <summary>What can be put down on this map, and how it looks.</summary>
	internal Dictionary<Device, GearLook> Looks { get; } = [];

	protected override void OnDestroy()
	{
		_paints?.Empty();
		_paints = null;
		_light?.Clear();
		_sky?.Dispose();
		_sky = null;
		_models.Clear();
		_boards.Clear();
		_light = null;
	}

	protected override async Task OnLoad()
	{
		try
		{
			await Fill();
		}
		finally
		{
			IsReady = true;
		}
	}

	async Task Fill()
	{
		if ( Scene.IsEditor || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } game || MapKind.Find( Map ) is not { } kind || !kind.IsIn( game ) ) return;
		var clock = Stopwatch.StartNew();
		// The engine would let everyone jump down from anywhere and through walls
		Scene.NavMesh.GenerateLinks = false;
		_paints = new( game, $"maps/{Map}/materials" );
		Plan plan = null;
		await GameTask.RunInThreadAsync( () => plan = Read( game, kind ) );
		await GameTask.MainThread();
		if ( plan is null ) return;
		if ( !this.IsValid() )
		{
			plan.Light?.Clear();
			return;
		}
		await Build( game, plan );
		if ( !this.IsValid() ) return;
		if ( plan.Paths.Length > 0 ) Nodes = new( Scene, plan.Paths, plan.Layout.Jumps, _waysIn.ToArray() );
		Neighbors = plan.Script.Neighbors;
		IsFilled = true;
		Layout = plan.Layout;
		game.LogInfo( $"Black Ops II map {Map}: {plan.Cells.Count} cells and {plan.Props.Count} props in {clock.Elapsed.TotalSeconds:0.0} s" );
	}

	Plan Read( GameMount game, MapKind kind )
	{
		var zone = game.GetZone( kind.Zone );
		if ( zone.Assets.World is not { } world || _paints is not { } paints ) return null;
		var entities = MapLayout.EntitiesOf( kind, zone.Assets );
		var layout = MapLayout.Read( kind, zone.Assets );
		var script = MapScript.Read( game, kind );
		// What's far outside of the part that's played on is left out
		var shown = kind.Area?.Grow( ViewMargin ) ?? new BBox( new Vector3( -200000 ), new Vector3( 200000 ) );
		var walked = entities.Where( x => x.GetValueOrDefault( "classname" ) == "node_pathnode" ).Select( x => MapLayout.Place( x ).Position ).ToArray();
		var lit = walked.Where( x => x.z > kind.Lowest ).ToArray();
		var solid = walked.Length == 0 ? new BBox( new Vector3( -4096 ), new Vector3( 4096 ) ) : BBox.FromPoints( walked ).Grow( SolidMargin );

		var light = MapLight.Read( zone.Assets, MapLight.AreaOf( lit.Length == 0 ? solid : BBox.FromPoints( lit ).Grow( LightMargin ) ), lit );
		var roomOf = new int[world.Surfaces.Length];
		Array.Fill( roomOf, -1 );
		var roomsOf = new Dictionary<int, List<int>>();
		for ( int i = 0; i < world.Cells.All.Length; i++ )
		{
			foreach ( int surface in world.Cells.All[i].Surfaces ) if ( surface < roomOf.Length ) roomOf[surface] = i;
			foreach ( int prop in world.Cells.All[i].Models )
			{
				if ( !roomsOf.TryGetValue( prop, out var rooms ) ) roomsOf[prop] = rooms = [];
				rooms.Add( i );
			}
		}
		var cells = new List<(Vector3, (ModelPiece Piece, int Sheet)[], bool, bool, int)>();
		foreach ( var cell in world.Surfaces.Select( ( x, i ) => (Surface: x, Room: roomOf[i]) ).Where( x => x.Surface.TriangleCount > 0 && x.Surface.Material is not null && !IsHidden( x.Surface.Material ) ).Select( x => (x.Surface, x.Room, Piece: ModelPiece.Read( zone, x.Surface, IsDecal( x.Surface.Material ) ? DecalLift : 0 )) ).Where( x => x.Piece is not null && shown.Overlaps( x.Piece.Bounds ) )
			.GroupBy( x => (Place: CellOf( x.Piece.Bounds.Center ), Shade: MaterialCache.IsShade( x.Surface.Material ), Room: MaterialCache.IsShade( x.Surface.Material ) ? -1 : x.Room) ) )
		{
			var at = (cell.Key.Place + 0.5f) * CellSize;
			var pieces = cell.GroupBy( x => (Material: paints.BaseOf( x.Surface.Material ), Sheet: light?.Has( x.Surface ) == true ? x.Surface.Sheet : -1) )
				.Select( x => (ModelPiece.Join( x.Key.Material, x.Select( y => y.Piece ), -at ), x.Key.Sheet) ).ToArray();
			cells.Add( (at, pieces, !cell.Key.Shade && solid.Overlaps( BBox.FromPositionAndSize( at, CellSize ) ), cell.Key.Shade, cell.Key.Room) );
		}

		light?.Paint( game, cells.SelectMany( x => x.Item2 ).Where( x => x.Sheet >= 0 ) );

		var props = new List<(string, Transform, bool, float, int[])>();
		foreach ( var model in world.Models.Where( x => x.Name is not null ).Select( x => x with { Name = x.Name.TrimStart( ',' ) } ) )
		{
			var turn = Rotation.LookAt( new Vector3( model.Axes[0], model.Axes[1], model.Axes[2] ), new Vector3( model.Axes[6], model.Axes[7], model.Axes[8] ) );
			var at = new Transform( new Vector3( model.Origin[0], model.Origin[1], model.Origin[2] ), turn, model.Scale );
			if ( shown.Contains( at.Position ) ) props.Add( (model.Name, at, solid.Contains( at.Position ), model.Far, roomsOf.GetValueOrDefault( model.Index )?.ToArray() ?? []) );
		}
		foreach ( var entity in entities.Where( x => x.GetValueOrDefault( "classname" ) == "script_model" && x.ContainsKey( "model" ) ) )
			if ( !layout.Has( entity ) && !IsMover( entity ) ) props.Add( (entity["model"], MapLayout.Place( entity ), true, 0, []) );
		foreach ( var entity in entities.Where( x => kind.IsRoadblock( x ) && x.ContainsKey( "model" ) ) ) props.Add( (entity["model"], MapLayout.Place( entity ), true, 0, []) );

		var movers = entities.Where( x => IsMover( x ) && !layout.Has( x ) ).Select( ReadMover ).Where( x => x is not null ).ToArray();
		bool IsMover( Dictionary<string, string> thing ) => thing.ContainsKey( "model" ) && thing.TryGetValue( "fxanim_scene_1", out var scene ) && script.Clips.TryGetValue( scene, out var clip ) && zone.Assets.Animations.ContainsKey( clip ) && zone.Assets.Models.ContainsKey( thing["model"] );
		PropPlan ReadMover( Dictionary<string, string> thing )
		{
			var (model, clip) = (zone.Assets.Models[thing["model"]], zone.Assets.Animations[script.Clips[thing["fxanim_scene_1"]]]);
			if ( ModelPiece.Read( zone, model ) is not { Length: > 0 } pieces || model.Bones.Length < 2 ) return null;
			return new( $"{model.Name}_{clip.Name}", MapLayout.Place( thing ), model.Bones, pieces, AnimationRig.FramesOf( zone, clip, model.Bones ), clip.FrameRate, thing.GetValueOrDefault( "fxanim_waittill_1" ), thing.GetValueOrDefault( "fxanim_wait" ).ToFloat() );
		}

		var clips = new List<(string, Transform, ZoneBrush[])>();
		if ( zone.Assets.Clip is { Models.Length: > 0 } clip )
		{
			clips.AddRange( clip.Models[0].Where( x => x.Corners.Length > 2 && shown.Contains( new Vector3( x.Corners[0], x.Corners[1], x.Corners[2] ) ) ).GroupBy( x => CellOf( new Vector3( x.Corners[0], x.Corners[1], x.Corners[2] ) ) ).Select( x => ($"{x.Key.x:0}_{x.Key.y:0}_{x.Key.z:0}", global::Transform.Zero, x.ToArray()) ) );
			foreach ( var entity in entities.Where( x => x.GetValueOrDefault( "classname" ) == "script_brushmodel" && !layout.Has( x ) ) )
				if ( MapLayout.BlocksOf( clip, entity ) is { Length: > 0 } blocks ) clips.Add( (entity["model"][1..], MapLayout.Place( entity ), blocks) );
		}

		var shapes = new Dictionary<string, ModelPiece[]>( StringComparer.OrdinalIgnoreCase );
		var missing = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in props.Select( x => x.Item1 ).Concat( layout.Barriers.SelectMany( x => x.Parts ).Select( x => x.Model ).Where( x => x is not null ) ).Concat( layout.Rubble.Select( x => x.Model ) ).Concat( layout.Hands.Select( x => x.Model ) ).Concat( layout.Windows.SelectMany( x => x.Boards ) ).Concat( layout.Switches.SelectMany( x => x.Parts ).Select( x => x.Model ) ).Concat( layout.Rides.SelectMany( x => x.Doors ).Select( x => x.Model ) ).Concat( layout.Veils.Select( x => x.Model ).Where( x => x is not null ) ).Concat( layout.Shocks.Length > 0 ? [MapLayout.ShockShape] : [] ).Concat( layout.Chairs.Length > 0 ? [MapLayout.ChairShape] : [] ).Concat( layout.Builds.SelectMany( x => x.Parts ).Select( x => x.Model ) ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( !Take( zone, name ) ) missing.Add( name );
		// Some maps keep models in files of their own, one for each part of the map
		var border = kind.Border?.Model;
		foreach ( var file in missing.Append( border ).Where( x => x is not null ).GroupBy( game.ZoneOf ).Where( x => x.Key is not null ).ToArray() )
		{
			var helper = game.GetZone( file.Key );
			foreach ( var name in file )
				if ( Take( helper, name ) ) missing.Remove( name );
			if ( file.Contains( border ) && helper.Assets.Models.GetValueOrDefault( border )?.Blocks is { Length: > 0 } walls ) clips.Add( ("border", new Transform( kind.Border.Value.At ), walls) );
		}
		if ( missing.Count > 0 ) game.LogInfo( $"Black Ops II map {Map} is without {string.Join( ", ", missing.Order() )}" );

		bool Take( Zone from, string name )
		{
			if ( !from.Assets.Models.TryGetValue( name, out var model ) || ModelPiece.Read( from, model ) is not { Length: > 0 } pieces || pieces.All( x => IsHidden( x.Material ) ) ) return false;
			shapes[name] = pieces.Where( x => !IsHidden( x.Material ) ).Select( x => x.Still() ).ToArray();
			return true;
		}

		var rides = new Dictionary<string, RideModel>();
		foreach ( var name in layout.Rides.Select( x => x.Model ).Distinct() )
			if ( zone.Assets.Models.TryGetValue( name, out var model ) && ModelPiece.Read( zone, model ) is { Length: > 0 } pieces )
				rides[name] = new( model.Bones, WithoutScraps( model.Bones, pieces ), zone.Assets.Animations.Values.Where( x => model.Bones.Length > 1 && layout.Rides.Any( y => y.Model == name && ClipsOf( y.Kind ) is { } start && x.Name.StartsWith( start ) ) ).ToDictionary( x => x.Name, x => (AnimationRig.FramesOf( zone, x, model.Bones ), x.FrameRate) ) );

		var (splits, gears) = ReadBuilds( zone, layout );
		Sandbox.Utility.Parallel.ForEach( cells.SelectMany( x => x.Item2 ).Select( x => x.Piece ).Concat( shapes.Values.SelectMany( x => x ) ).Concat( movers.SelectMany( x => x.Pieces ) ).Concat( rides.Values.SelectMany( x => x.Pieces ) ).Concat( splits.Values.SelectMany( x => x ).SelectMany( x => x ) ).Concat( gears.Values.SelectMany( x => x.Item1.Pieces.Concat( x.Item2 ?? [] ) ) ).Select( x => x.Material ).Distinct(), paints.Prepare );
		var sides = game.ReadSky( zone.Assets.Models.Values.FirstOrDefault( x => x.Name.StartsWith( "skybox_" ) )?.Surfaces.FirstOrDefault()?.Material?.Textures.FirstOrDefault().Image );
		return new( cells, shapes, props, clips, layout, light, sides?.SelectMany( TextureDecoder.ToRgba ).ToArray(), sides?[0].Width ?? 0, layout.Windows.Length > 0 ? ReadBoards( zone ) : null, movers, script, rides ) { Splits = splits, Gears = gears, Paths = zone.Assets.Paths, Rooms = world.Cells };
	}

	static string ClipsOf( RideKind kind ) => kind switch { RideKind.Lift => "v_zombie_elevator_doors_", RideKind.Pod => "fxanim_zm_highrise_elevator_", RideKind.Bus => "v_zombie_bus_all_doors_", _ => null };

	/// <summary>How far above where the game has their feet people sit on the plane, or they'd look into its planks.</summary>
	const float SeatUp = 40;
	const string BoardClip = "o_zombie_board_", BoardBone = "tag_animate";

	/// <summary>How boards come off and go back on, or null if the map doesn't say.</summary>
	static BoardMoves[] ReadBoards( Zone zone )
	{
		var moves = new List<BoardMoves>();
		for ( int i = 1; i <= ZombiesMode.BoardCount; i++ )
		{
			if ( zone.Assets.Animations.GetValueOrDefault( $"{BoardClip}{i}_pull" ) is not { Way.Length: > 0 } off || zone.Assets.Animations.GetValueOrDefault( $"{BoardClip}{i}_repair" ) is not { Way.Length: > 0 } on ) return null;
			moves.Add( new( FramesOf( off ), FramesOf( on ), off.FrameRate ) );
		}
		return moves.ToArray();

		Transform[] FramesOf( ZoneAnimation animation )
		{
			var track = AnimReader.Read( zone, animation ).FirstOrDefault( x => x.Bone == BoardBone );
			return Enumerable.Range( 0, animation.LastFrame + 1 ).Select( frame =>
			{
				var at = ZombiePrefab.WayAt( animation, frame );
				if ( track is null ) return new Transform( at );
				var (offset, turn) = (track.OffsetAt( frame ), track.RotationAt( frame ));
				return new Transform( at + new Vector3( offset.X, offset.Y, offset.Z ), new Rotation( turn.X, turn.Y, turn.Z, turn.W ) );
			} ).ToArray();
		}
	}

	async Task Build( GameMount game, Plan plan )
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

		if ( plan.Sky is not null ) ShowSky( plan );
		var root = Child( GameObject, "Level", global::Transform.Zero );
		_light = plan.Light;
		_light?.PutUp( Scene, GameObject, ( name, at ) => Child( root, name, at ) );
		var sight = AddComponent<MapSight>();
		sight.Rooms = plan.Rooms;
		foreach ( var (at, pieces, solid, shade, room) in plan.Cells )
		{
			var cell = Child( root, "Level", new Transform( at ) );
			Show( cell, Create( game, $"{(shade ? "shade" : "level")}_{at.x:0}_{at.y:0}_{at.z:0}_{room}", pieces.Select( x => x.Piece ).ToArray(), solid, pieces.Select( x => x.Sheet ).ToArray() ), solid );
			if ( shade ) cell.GetComponent<ModelRenderer>().RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
			else if ( room >= 0 ) sight.Add( cell.GetComponent<ModelRenderer>(), [room] );
			if ( !await Rest() ) return;
		}

		var models = new Dictionary<(string, bool), Model>();
		foreach ( var (name, at, solid, far, rooms) in plan.Props )
		{
			if ( !plan.Shapes.TryGetValue( name, out var pieces ) ) continue;
			var size = pieces.Select( x => x.Bounds ).Aggregate( ( a, b ) => a.AddBBox( b ) ).Size * at.Scale;
			bool bumps = solid && MathF.Max( size.x, MathF.Max( size.y, size.z ) ) > SmallestSolid;
			if ( !models.TryGetValue( (name, bumps), out var model ) ) models[(name, bumps)] = model = Create( game, $"{name}{(bumps ? "_solid" : "")}", pieces, bumps );
			var prop = Child( root, name, at );
			Show( prop, model, bumps );
			sight.Add( prop.GetComponent<ModelRenderer>(), rooms, far );
			if ( !await Rest() ) return;
		}

		foreach ( var (name, at, blocks) in plan.Clips )
		{
			AddClips( Child( root, "Clip", at ), name, blocks );
			if ( !await Rest() ) return;
		}
		foreach ( var barrier in plan.Layout.Barriers ) PutUp( game, plan, root, barrier );
		foreach ( var floor in plan.Layout.Floors ) PutUp( root, floor );
		foreach ( var mover in plan.Movers )
		{
			PutUp( game, root, mover );
			if ( !await Rest() ) return;
		}
		var ambience = Child( root, "Ambience", global::Transform.Zero ).AddComponent<MapAmbience>();
		(ambience.Script, ambience.Rooms) = (plan.Script, plan.Layout.Rooms);
		foreach ( var window in plan.Layout.Windows )
		{
			PutUp( game, plan, root, window );
			if ( !await Rest() ) return;
		}
		foreach ( var power in plan.Layout.Switches ) PutUp( game, plan, root, power );
		foreach ( var ride in plan.Layout.Rides ) PutUp( game, plan, root, ride );
		foreach ( var (gear, look) in plan.Gears ) Looks[gear] = Create( game, gear, look );
		PutUpBuilds( game, plan, root );
		PutUpPrison( game, plan, root );
		PutUpSecrets( game, plan, root );
		foreach ( var (name, at) in plan.Layout.Rubble )
		{
			if ( !plan.Shapes.TryGetValue( name, out var pieces ) ) continue;
			var pile = Child( root, name, at );
			Show( pile, models.TryGetValue( (name, true), out var known ) ? known : models[(name, true)] = Create( game, $"{name}_solid", pieces, true ), true );
			_rubble.Add( pile );
		}
		foreach ( var start in plan.Layout.Starts ) Child( root, TestMap.SpawnName, start.WithPosition( start.Position + Vector3.Up ) ).AddComponent<SpawnPoint>();
	}

	/// <summary>Walls that can't be seen: for everyone, only for players or only for zombies.</summary>
	void AddClips( GameObject on, string name, ZoneBrush[] blocks )
	{
		foreach ( var group in blocks.GroupBy( x => (Players: (x.Stops & (ZoneClip.Solid | ZoneClip.Players)) != 0, Zombies: (x.Stops & (ZoneClip.Solid | ZoneClip.Monsters)) != 0, x.IsSlippery) ).Where( x => x.Key.Players || x.Key.Zombies ) )
		{
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/clip_{name}_{group.Key.Players}_{group.Key.Zombies}_{group.Key.IsSlippery}.vmdl" );
			foreach ( var block in group )
			{
				var corners = new List<Vector3>();
				for ( int i = 0; i + 2 < block.Corners.Length; i += 3 ) corners.Add( new( block.Corners[i], block.Corners[i + 1], block.Corners[i + 2] ) );
				builder.AddCollisionHull( corners );
			}
			var model = builder.Create();
			_models.Add( model );
			var wall = Child( on, "Wall", on.WorldTransform );
			wall.Tags.Add( ClipTag );
			if ( !group.Key.Zombies ) wall.Tags.Add( NotForZombies, Zombie.ThroughTag );
			if ( group.Key.IsSlippery ) wall.Tags.Add( SlipTag );
			if ( !group.Key.Players ) wall.Tags.Add( NotForPlayers );
			var collider = wall.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
	}

	readonly Dictionary<string, Model> _boards = [];

	/// <summary>A model that only is there to look at.</summary>
	GameObject PutUp( GameMount game, Plan plan, GameObject on, string name, Transform at )
	{
		var thing = Child( on, name, at );
		if ( !plan.Shapes.TryGetValue( name, out var pieces ) ) return thing;
		if ( !_boards.TryGetValue( name, out var model ) ) _boards[name] = model = Create( game, name, pieces, false );
		Show( thing, model, false );
		return thing;
	}

	void PutUp( GameMount game, Plan plan, GameObject root, WindowPlan window )
	{
		var whole = Child( root, window.Id, new Transform( window.Counter ) );
		var bars = whole.AddComponent<BarredWindow>();
		if ( plan.Boards is { } moves )
		{
			bars.Moves = moves;
			bars.Parts = window.Boards.Select( ( x, i ) => PutUp( game, plan, whole, x, window.Frame.ToWorld( moves[i].Off[0] ) ) ).ToArray();
		}
		bars.Plan = window;
		var start = window.Frame.PointToWorld( new Vector3( 0, 0, -BarredWindow.FrameHeight ) );
		// Most of them have a way in already
		if ( plan.Layout.Jumps.Any( x => x.From.Distance( start ) < JumpReach ) ) return;
		_waysIn.Add( (start, window.Frame.PointToWorld( new Vector3( 83, 0, -BarredWindow.FrameHeight ) )) );
	}

	void PutUp( GameObject root, FloorPlan floor )
	{
		var whole = Child( root, floor.Id, new Transform( floor.Over.Bounds.Center ) );
		var weak = whole.AddComponent<WeakFloor>();
		weak.Parts = floor.Parts.Select( ( x, i ) =>
		{
			var part = Child( whole, "Clip", x.At );
			AddClips( part, $"{floor.Id}_{i}", x.Blocks );
			return part;
		} ).ToArray();
		weak.Plan = floor;
	}

	void PutUp( GameMount game, GameObject root, PropPlan prop )
	{
		if ( !_boards.TryGetValue( prop.Name, out var model ) )
		{
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/{prop.Name}.vmdl" );
			ModelLoader.AddBones( builder, prop.Bones );
			var clip = builder.AddAnimation( MovingProp.Clip, prop.Rate );
			foreach ( var frame in prop.Frames ) clip.AddFrame( frame );
			foreach ( var piece in prop.Pieces ) builder.AddMesh( piece.ToMesh( _paints ) );
			_models.Add( _boards[prop.Name] = model = builder.Create() );
		}
		var thing = Child( root, prop.Name, prop.At );
		var renderer = thing.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		var mover = thing.AddComponent<MovingProp>();
		(mover.Renderer, mover.Plan) = (renderer, prop);
	}

	void PutUp( GameMount game, Plan plan, GameObject root, RidePlan ride )
	{
		if ( !plan.Rides.TryGetValue( ride.Model, out var source ) ) return;
		var whole = Child( root, ride.Id, ride.Legs[ride.Firsts[0]].Frames[0] );
		whole.Tags.Add( Ride.Tag );
		var it = whole.AddComponent<Ride>( false );
		if ( !_boards.TryGetValue( $"ride_{ride.Model}", out var model ) )
		{
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/ride_{ride.Model}.vmdl" );
			if ( source.Bones.Length > 1 ) ModelLoader.AddBones( builder, source.Bones );
			foreach ( var (name, (frames, rate)) in source.Clips )
			{
				var clip = builder.AddAnimation( name, rate );
				foreach ( var frame in frames ) clip.AddFrame( frame );
			}
			foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( _paints ) );
			_models.Add( _boards[$"ride_{ride.Model}"] = model = builder.Create() );
		}
		// Doors can be open, so they aren't solid themselves
		var doors = Enumerable.Range( 0, source.Bones.Length ).Where( x => source.Bones[x].Name.Contains( "door" ) ).ToArray();
		var shell = source.Pieces.Select( x => doors.Length > 0 ? x.Without( doors ) : x ).Where( x => x is not null ).Select( x => x.Still() ).ToArray();
		if ( !_boards.TryGetValue( $"shell_{ride.Model}", out var solid ) ) _boards[$"shell_{ride.Model}"] = solid = Create( game, $"shell_{ride.Model}", shell, true );
		it.Renderer = whole.AddComponent<SkinnedModelRenderer>();
		it.Renderer.Model = model;
		it.Body = whole.AddComponent<ModelCollider>();
		it.Body.Model = solid;
		// It takes everyone along by itself, which the engine would do as well if this could move
		it.Body.Static = true;
		it.Body.Enabled = ride.Kind != RideKind.Plane;
		it.Seats = ride.Kind == RideKind.Plane ? Enumerable.Range( 1, 5 ).Select( x => Array.FindIndex( source.Bones, y => y.Name == $"tag_player_crouched_{x}" ) ).Where( x => x >= 0 ).Select( x => PlaceOf( source.Bones, x ).Position + Vector3.Up * SeatUp ).ToArray() : [];
		it.Shape = shell.Select( x => x.Bounds ).Aggregate( ( a, b ) => a.AddBBox( b ) );
		it.Clips = source.Clips.ToDictionary( x => x.Key, x => (x.Value.Frames.Length - 1) / x.Value.Rate );
		it.Doors = ride.Doors.Select( x =>
		{
			var door = PutUp( game, plan, root, x.Model, x.Stays ? x.At : ride.Home.ToWorld( x.At ) );
			door.Tags.Add( Ride.Tag );
			return door;
		} ).ToArray();
		it.Blockers = ride.Blockers.Select( ( x, i ) =>
		{
			var blocker = Child( whole, "Clip", whole.WorldTransform.ToWorld( x.At ) );
			AddClips( blocker, $"{ride.Id}_{i}", x.Blocks );
			return blocker;
		} ).ToArray();
		it.Plan = ride;
		it.Enabled = true;
	}

	void PutUp( GameMount game, Plan plan, GameObject root, PowerPlan power )
	{
		var whole = Child( root, power.Id, new Transform( power.Middle ) );
		var lever = whole.AddComponent<PowerSwitch>();
		lever.Parts = power.Parts.Select( x => PutUp( game, plan, whole, x.Model, x.At ) ).ToArray();
		lever.Plan = power;
	}

	void PutUp( GameMount game, Plan plan, GameObject root, BarrierPlan barrier )
	{
		var whole = Child( root, barrier.Id, new Transform( barrier.Counters[0] ) );
		var parts = new List<GameObject>();
		for ( int i = 0; i < barrier.Parts.Length; i++ )
		{
			var part = barrier.Parts[i];
			var thing = Child( whole, part.Model ?? "Clip", part.At );
			if ( part.Blocks is { } blocks ) AddClips( thing, $"{barrier.Id}_{i}", blocks );
			else if ( plan.Shapes.TryGetValue( part.Model, out var pieces ) ) Show( thing, Create( game, $"{barrier.Id}_{i}", pieces, true ), true );
			parts.Add( thing );
		}
		var way = whole.AddComponent<Barrier>();
		way.Plan = barrier;
		way.Parts = parts.ToArray();
	}

	/// <summary>Rubble lies where the box isn't and where no machine has come down yet.</summary>
	protected override void OnUpdate()
	{
		// The host's can arrive later than the map is done
		if ( _skyBox.IsValid() && _skyBox.SkyMaterial != _skyLook ) _skyBox.SkyMaterial = _skyLook;
		if ( !_nextLook || _rubble.Count == 0 ) return;
		_nextLook = RubbleStep;
		var machines = Scene.GetAllComponents<Machine>().Where( x => x.IsThere ).Select( x => x.WorldPosition ).ToArray();
		foreach ( var pile in _rubble.Where( x => x.IsValid() ) ) pile.Enabled = !machines.Any( x => x.Distance( pile.WorldPosition ) < RubbleReach );
	}

	/// <summary>Put up the map's own sky in place of the one that was there while it loaded.</summary>
	void ShowSky( Plan plan )
	{
		if ( Scene.GetAllComponents<SkyBox2D>().FirstOrDefault( x => x.GameObject.Root == GameObject.Root ) is not { } sky ) return;
		_sky = Texture.CreateCube( plan.SkySize, plan.SkySize, ImageFormat.RGBA8888 ).WithName( $"{Map}_sky" ).WithData( plan.Sky ).Finish();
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

	Model Create( GameMount game, string name, ModelPiece[] pieces, bool solid, int[] sheets = null )
	{
		var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/{name}.vmdl" );
		for ( int i = 0; i < pieces.Length; i++ ) builder.AddMesh( sheets is null || _light is null ? pieces[i].ToMesh( _paints ) : pieces[i].ToMesh( _paints, _light, sheets[i] ) );
		if ( solid )
		{
			var positions = new List<Vector3>();
			var triangles = new List<int>();
			foreach ( var piece in pieces.Where( x => !IsDecal( x.Material ) && !IsLeaves( x.Material ) ) )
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

	/// <summary>Whether it is drawn over what's behind it, instead of hiding that.</summary>
	static bool IsDecal( ZoneMaterial material ) => (material.StateBits >> 4 & 15) is 6 or 2 || MaterialCache.Darkens( material );

	/// <summary>Whether it's not meant to be seen, or can't be drawn right: far glows fade out at their edges, which would be hard here.</summary>
	static bool IsHidden( ZoneMaterial material ) => material.Name == "wpc/$default3d" || material.Name.Contains( "atmos_glow" ) || material.Name.Contains( "smoke_pillar" );

	/// <summary>Whether everyone can walk through it.</summary>
	static bool IsLeaves( ZoneMaterial material ) => material.TechniqueSet.Contains( "treecanopy" );

	static Vector3 CellOf( Vector3 at ) => new( MathF.Floor( at.x / CellSize ), MathF.Floor( at.y / CellSize ), MathF.Floor( at.z / CellSize ) );
}
