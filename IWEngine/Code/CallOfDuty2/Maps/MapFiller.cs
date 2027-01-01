using System.Diagnostics;
using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>Fills a map with everything the game has in it: the level itself, its props, something to walk on and the places where players start.</summary>
[Hide]
public sealed partial class MapFiller : Component
{
	/// <summary>Only parts of the level that are close to each other share a model, so that the rest can be left out of view.</summary>
	const float CellSize = 1024;
	/// <summary>Things on a wall are drawn this far in front of it.</summary>
	const float DecalLift = 0.3f;
	/// <summary>One kind of ground that fades into another would flicker without this.</summary>
	const float FadeLift = 0.15f;
	/// <summary>How long to build before the game may draw again, in milliseconds.</summary>
	const int BuildTime = 12;
	/// <summary>How far around where people start the light in the air is known.</summary>
	const float LightMargin = 1200, LightAbove = 700, LightBelow = 300;
	/// <summary>The sky shader's number for plain colours.</summary>
	const int SkyFormat = 1;
	/// <summary>The number of a picture of light for what the light in the air shines on.</summary>
	const int NoSheet = -2;
	const string LanternEffect = "fx/props/glow_latern.efx";
	const float LanternOften = 0.3f, BodyRadius = 16;
	/// <summary>Walls that only stop people.</summary>
	internal const string ClipTag = "playerclip";
	/// <summary>How tags begin that say what something is made of.</summary>
	const string GroundTag = "ground_";
	/// <summary>On the ground, floors and walls of the map itself, and not on what stands around in it.</summary>
	internal const string LevelTag = Footing.LevelTag;

	/// <summary>Which one, see <see cref="MapKind.Id"/>.</summary>
	[Property] public string Map { get; set; }

	/// <summary>The engine finds these again by name, and only while someone still has them.</summary>
	readonly List<Model> _models = [];
	MaterialCache _paints;
	Texture _sky;
	readonly List<SoundHandle> _sounds = [];

	/// <summary>Whether everything is there.</summary>
	public bool IsFilled { get; private set; }
	internal MapLight Light { get; private set; }
	internal MapFacts Facts { get; private set; }
	/// <summary>Where players start, by the game's name for that.</summary>
	internal Dictionary<string, Transform[]> Starts { get; private set; } = [];
	/// <summary>Guns that lie around in the map.</summary>
	internal (string Gun, Transform At)[] Guns { get; private set; } = [];

	internal static MapFiller Of( Scene scene ) => scene?.GetAllComponents<MapFiller>().FirstOrDefault( x => x.IsFilled );

	sealed record Part( ModelPiece Piece, int Sheet, int Band );
	sealed record Cell( Vector3 At, Part[] Parts );
	/// <param name="Ground">What it's made of.</param>
	sealed record Solid( string Ground, List<Vector3> Points, List<int> Triangles );
	sealed record Prop( string Model, Transform At );
	sealed record PropShape( ModelPiece[] Pieces, ModelWall[] Walls );
	sealed record Plan( Cell[] Cells, Solid[] Solids, (Vec3[] Corners, bool Clip, bool Ladder)[] Blocks, Prop[] Props, Dictionary<string, PropShape> Shapes, Pixels[] Sky, MapSun Sun, (AreaBlock[] Blocks, bool Mines)[] Hurts, MapLight Light, MapFacts Facts, Dictionary<string, Transform[]> Starts, (string, Transform)[] Guns, ClimbMarks.Block[] Climbs );

	protected override void OnDestroy()
	{
		foreach ( var sound in _sounds ) sound?.Stop();
		_paints?.Empty();
		Light?.Clear();
		_sky?.Dispose();
		_models.Clear();
	}

	protected override async Task OnLoad()
	{
		if ( Scene.IsEditor || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } game || MapKind.Find( Map ) is not { } kind || !game.HasFile( kind.File ) ) return;
		var clock = Stopwatch.StartNew();
		_paints = new( game, $"maps/{Map}/materials" );
		Plan plan = null;
		await GameTask.RunInThreadAsync( () => plan = Read( game, kind ) );
		await GameTask.MainThread();
		if ( plan is null || !this.IsValid() ) return;
		(Light, Facts, Starts, Guns) = (plan.Light, plan.Facts, plan.Starts, plan.Guns);
		await Build( game, plan );
		if ( !this.IsValid() ) return;
		IsFilled = true;
		game.LogInfo( $"Call of Duty 2 map {Map}: {plan.Cells.Length} cells, {plan.Props.Length} props and {plan.Blocks.Length} blocks in {clock.Elapsed.TotalSeconds:0.0} s" );
	}

	Plan Read( GameMount game, MapKind kind )
	{
		var world = GameWorld.Read( game.ReadFile( kind.File ) );
		var things = world.Things;
		var facts = MapFacts.Read( game, kind, GameWorld.Number( things.FirstOrDefault( x => x.GetValueOrDefault( "classname" ) == "worldspawn" )?.GetValueOrDefault( "northyaw" ), 0 ) );
		game.ReadImpacts( kind.Id );
		game.Sounds.Map = kind.Id;
		string of( Dictionary<string, string> thing, string name ) => thing.GetValueOrDefault( name );

		var starts = things.Where( x => of( x, "classname" )?.StartsWith( "mp_" ) == true ).GroupBy( x => of( x, "classname" ) ).ToDictionary( x => x.Key, x => x.Select( PlaceOf ).ToArray() );
		var played = starts.Where( x => x.Key.EndsWith( "_spawn" ) || x.Key.Contains( "_spawn_" ) ).SelectMany( x => x.Value ).Select( x => x.Position ).ToArray();
		var area = played.Length == 0 ? new BBox( new Vector3( -2048 ), new Vector3( 2048 ) ) : BBox.FromPoints( played );
		area = new BBox( area.Mins - new Vector3( LightMargin, LightMargin, LightBelow ), area.Maxs + new Vector3( LightMargin, LightMargin, LightAbove ) );
		var sun = MapSun.Of( things );
		var sheets = MapLight.Read( world, area, UsualLight( things ), sun );

		// Parts of the level: the first is everything that stays where it is
		var parts = things.Where( x => of( x, "classname" ) == "script_brushmodel" && IsThere( x ) && of( x, "model" ) is ['*', ..] ).Select( x => (Part: (int)GameWorld.Number( of( x, "model" )[1..] ), At: PlaceOf( x )) )
			.Where( x => x.Part > 0 && x.Part < world.Parts.Length ).Prepend( (Part: 0, At: global::Transform.Zero) ).ToArray();
		var (cells, solids, blocks) = (new List<Cell>(), new List<Solid>(), new List<(Vec3[], bool, bool)>());
		var climbs = new List<ClimbMarks.Block>();
		foreach ( var (index, at) in parts )
		{
			var part = world.Parts[index];
			var surfaces = world.Surfaces.AsSpan( part.FirstSurface, part.Surfaces ).ToArray();
			cells.AddRange( ReadCells( game, world, surfaces, at.Position ) );
			solids.AddRange( ReadSolids( game, world, surfaces, at.Position ) );
			foreach ( var brush in world.Brushes.AsSpan( part.FirstBrush, part.Brushes ) )
			{
				var paint = world.Materials[brush.Material];
				if ( brush.Sides.Any( x => ClimbMarks.IsMarked( world.Materials[x.Material].Flags ) ) )
					climbs.Add( new( brush.Sides.Select( x => (x.Normal.ToVector(), x.Distance + Vector3.Dot( x.Normal.ToVector(), at.Position ), world.Materials[x.Material].Flags) ).ToArray(), new BBox( brush.Mins.ToVector(), brush.Maxs.ToVector() ).Translate( at.Position ) ) );
				bool clip = (paint.Contents & WorldMaterial.PlayerClip) != 0, ladder = brush.Sides.Any( x => world.Materials[x.Material].IsLadder );
				// What can be seen is solid by itself
				bool unseen = (paint.Contents & WorldMaterial.Solid) != 0 && brush.Sides.All( x => world.Materials[x.Material] is { IsHidden: true, IsSky: false } );
				if ( (clip || ladder || unseen) && CornersOf( brush ) is { Length: > 3 } corners ) blocks.Add( (corners.Select( x => x + new Vec3( at.Position.x, at.Position.y, at.Position.z ) ).ToArray(), clip || !unseen, ladder) );
			}
		}

		var props = things.Where( x => of( x, "classname" ) is "misc_model" or "script_model" or "misc_mg42" or "misc_turret" && IsThere( x ) && of( x, "model" )?.StartsWith( "xmodel/" ) == true )
			.Select( x => new Prop( of( x, "model" )["xmodel/".Length..], PlaceOf( x ) ) ).ToArray();
		var shapes = new Dictionary<string, PropShape>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in props.Select( x => x.Model ).Distinct( StringComparer.OrdinalIgnoreCase ) )
			if ( game.ReadShape( name ) is { } shape && game.ReadPieces( shape, BoneSpot.Of( shape.Bones ), null ) is { Length: > 0 } pieces )
				shapes[name] = new( pieces.Select( x => x.Still() ).ToArray(), shape.Model.Walls );
		// Thousands of tufts of grass would take too long one by one
		foreach ( var group in props.Where( x => shapes.GetValueOrDefault( x.Model ) is { Walls.Length: 0 } ).GroupBy( x => CellOf( x.At.Position ) ) )
		{
			var middle = (group.Key + 0.5f) * CellSize;
			var joined = group.SelectMany( x => shapes[x.Model].Pieces.Select( y => (Piece: y, x.At) ) ).GroupBy( x => (x.Piece.Look, x.Piece.OneSided) ).Select( x => new Part( ModelPiece.Join( x, middle ), NoSheet, -1 ) ).ToArray();
			cells.Add( new( middle, joined ) );
		}
		props = props.Where( x => shapes.GetValueOrDefault( x.Model ) is { Walls.Length: > 0 } ).ToArray();

		Sandbox.Utility.Parallel.ForEach( cells.SelectMany( x => x.Parts ).Select( x => x.Piece ).Concat( shapes.Values.SelectMany( x => x.Pieces ) ).Select( x => x.Look ).Distinct().ToArray(), _paints.Prepare );
		var sky = world.Materials.Select( x => game.LookOf( x.Name ) ).FirstOrDefault( x => x.Sky )?.Picture;
		var hurts = things.Where( x => of( x, "classname" ) == "trigger_hurt" || of( x, "targetname" ) == "minefield" ).Where( x => of( x, "model" ) is ['*', ..] )
			.Select( x => (BlocksOf( world, (int)GameWorld.Number( of( x, "model" )[1..] ) ), of( x, "targetname" ) == "minefield") )
			.Concat( facts.Script.Deadly.Select( x => (new[] { AreaBlock.Round( x.At.ToVector(), x.Radius + BodyRadius, x.Height ) }, false) ) ).ToArray();
		facts.Script.Effects.AddRange( things.Where( x => of( x, "targetname" ) == "lantern_glowFX_origin" ).Select( x => new PlacedEffect( LanternEffect, GameWorld.Three( of( x, "origin" ) ), new Vec3( 0, 0, 1 ), LanternOften ) ) );
		var guns = things.Where( x => of( x, "classname" )?.StartsWith( "mpweapon_" ) == true ).Select( x => ($"{of( x, "classname" )["mpweapon_".Length..]}_mp", PlaceOf( x )) ).ToArray();
		return new( cells.ToArray(), solids.ToArray(), blocks.ToArray(), props, shapes, ReadSky( game, sky ), sun, hurts, sheets, facts, starts, guns, climbs.ToArray() );
	}

	/// <summary>The blocks that a part of the level is made of. The box around them all can hold much more than they do.</summary>
	static AreaBlock[] BlocksOf( GameWorld world, int part ) => part <= 0 || part >= world.Parts.Length ? [] :
		world.Brushes.AsSpan( world.Parts[part].FirstBrush, world.Parts[part].Brushes ).ToArray()
			.Select( x => new AreaBlock( new BBox( x.Mins.ToVector(), x.Maxs.ToVector() ), x.Sides.Skip( 6 ).Select( y => new Plane( y.Normal.ToVector(), y.Distance ) ).ToArray() ) ).ToArray();

	/// <summary>Whether something belongs to every kind of match, and isn't what's left after an explosion.</summary>
	static bool IsThere( Dictionary<string, string> thing ) => thing.GetValueOrDefault( "targetname" ) != "hqradio" && !thing.ContainsKey( "script_gameobjectname" ) && !thing.ContainsKey( "script_exploder" );

	/// <summary>The six sides of a sky, in the engine's order. It's the same as the game's.</summary>
	static Pixels[] ReadSky( GameMount game, string name ) => name is null ? null : game.ReadSky( name )?.Select( x => new Pixels( PixelFormat.Rgba8, x.Width, x.Height, TextureDecoder.ToRgba( x ) ) ).ToArray();

	static Vector3 UsualLight( Dictionary<string, string>[] things )
	{
		var about = things.FirstOrDefault( x => x.GetValueOrDefault( "classname" ) == "worldspawn" );
		var color = about?.GetValueOrDefault( "_color" ) is { } own ? GameWorld.Three( own ).ToVector() : Vector3.One;
		return color * MathF.Max( 0.15f, GameWorld.Number( about?.GetValueOrDefault( "ambient" ), 0.2f ) ) / MapLight.Power;
	}

	static Transform PlaceOf( Dictionary<string, string> thing )
	{
		var turn = thing.GetValueOrDefault( "angles" ) is { } angles ? GameWorld.Three( angles ).ToTurn() : Rotation.FromYaw( GameWorld.Number( thing.GetValueOrDefault( "angle" ) ) );
		return new( GameWorld.Three( thing.GetValueOrDefault( "origin" ) ).ToVector(), turn, GameWorld.Number( thing.GetValueOrDefault( "modelscale" ), 1 ) );
	}

	static Vector3 CellOf( Vector3 at ) => new( MathF.Floor( at.x / CellSize ), MathF.Floor( at.y / CellSize ), MathF.Floor( at.z / CellSize ) );

	static IEnumerable<Cell> ReadCells( GameMount game, GameWorld world, WorldSurface[] surfaces, Vector3 move )
	{
		var seen = surfaces.Where( x => x.Indices.Length > 0 && world.Materials[x.Material] is { IsHidden: false } ).Select( x => (Surface: x, Look: game.LookOf( world.Materials[x.Material].Name )) ).Where( x => x.Look.Picture is not null && !x.Look.Sky ).ToArray();
		foreach ( var cell in seen.GroupBy( x => CellOf( world.Vertices[x.Surface.Indices[0]].Position.ToVector() ) ) )
		{
			var middle = (cell.Key + 0.5f) * CellSize;
			var parts = new List<Part>();
			foreach ( var group in cell.GroupBy( x => (x.Look, Sheet: x.Surface.Sheet >= 0 && x.Surface.Sheet < world.Sheets.Length ? x.Surface.Sheet : MapLight.Palette) ) )
			{
				var (look, sheet) = group.Key;
				var (vertices, corners) = (world.Vertices, group.SelectMany( x => x.Surface.Indices ).ToArray());
				if ( sheet == MapLight.Palette ) (vertices, corners) = Tint( vertices, corners );
				float lift = look.Lifted ? DecalLift : look.Fades ? FadeLift : 0;
				if ( !look.Fades )
				{
					if ( ModelPiece.Of( look.Name, vertices, corners, -middle, lift ) is { } piece ) parts.Add( new( piece, sheet, -1 ) );
					continue;
				}
				var bands = Bands.Cut( vertices, corners );
				for ( int band = 0; band < bands.Length; band++ )
					if ( bands[band] is { } own && ModelPiece.Of( look.Name, own.ToArray(), Enumerable.Range( 0, own.Count ).ToArray(), -middle, lift ) is { } strip ) parts.Add( new( strip, sheet, band ) );
			}
			if ( parts.Count > 0 ) yield return new( middle + move, parts.ToArray() );
		}
	}

	/// <summary>What isn't on a sheet has its light in its corners. Every triangle gets the light of its middle.</summary>
	static (WorldVertex[], int[]) Tint( WorldVertex[] all, int[] corners )
	{
		var own = new WorldVertex[corners.Length];
		for ( int i = 0; i + 2 < corners.Length; i += 3 )
		{
			var (a, b, c) = (all[corners[i]], all[corners[i + 1]], all[corners[i + 2]]);
			// Here they already are as bright as they get
			var (u, v) = MapLight.PlaceOf( (a.R + b.R + c.R) / 3f, (a.G + b.G + c.G) / 3f, (a.B + b.B + c.B) / 3f );
			(own[i], own[i + 1], own[i + 2]) = (a with { LightU = u, LightV = v }, b with { LightU = u, LightV = v }, c with { LightU = u, LightV = v });
		}
		return (own, Enumerable.Range( 0, own.Length ).ToArray());
	}

	static IEnumerable<Solid> ReadSolids( GameMount game, GameWorld world, WorldSurface[] surfaces, Vector3 move )
	{
		var hard = surfaces.Where( x => x.Indices.Length > 0 && world.Materials[x.Material] is { IsSky: false } paint && (paint.Contents & WorldMaterial.Solid) != 0 && (paint.Flags & NotSolid) == 0 );
		foreach ( var group in hard.GroupBy( x => (Place: CellOf( world.Vertices[x.Indices[0]].Position.ToVector() ), world.Materials[x.Material].Ground) ) )
		{
			var (points, triangles, places) = (new List<Vector3>(), new List<int>(), new Dictionary<int, int>());
			foreach ( int corner in group.SelectMany( x => x.Indices ) )
			{
				if ( !places.TryGetValue( corner, out int place ) )
				{
					places[corner] = place = points.Count;
					points.Add( world.Vertices[corner].Position.ToVector() + move );
				}
				triangles.Add( place );
			}
			yield return new( WorldMaterial.Grounds.ElementAtOrDefault( group.Key.Ground ) ?? "default", points, triangles );
		}
	}

	const uint NotSolid = 0x4000;

	/// <summary>Where the sides of a block meet.</summary>
	static Vec3[] CornersOf( WorldBrush brush )
	{
		var corners = new List<Vector3>();
		var sides = brush.Sides.Select( x => (Normal: x.Normal.ToVector(), x.Distance) ).ToArray();
		for ( int i = 0; i < sides.Length; i++ )
			for ( int j = i + 1; j < sides.Length; j++ )
				for ( int k = j + 1; k < sides.Length; k++ )
				{
					var (a, b, c) = (sides[i], sides[j], sides[k]);
					float whole = Vector3.Dot( a.Normal, Vector3.Cross( b.Normal, c.Normal ) );
					if ( MathF.Abs( whole ) < 0.001f ) continue;
					var at = (Vector3.Cross( b.Normal, c.Normal ) * a.Distance + Vector3.Cross( c.Normal, a.Normal ) * b.Distance + Vector3.Cross( a.Normal, b.Normal ) * c.Distance) / whole;
					if ( sides.All( x => Vector3.Dot( x.Normal, at ) <= x.Distance + 0.1f ) && corners.All( x => x.Distance( at ) > 0.1f ) ) corners.Add( at );
				}
		return corners.Select( x => new Vec3( x.x, x.y, x.z ) ).ToArray();
	}

	/// <summary>What something in a map is made of, by the game's name for it.</summary>
	internal static string GroundOf( GameObject thing, Surface surface )
	{
		if ( thing.IsValid() && thing.Tags.FirstOrDefault( x => x.StartsWith( GroundTag ) ) is { } own ) return own[GroundTag.Length..];
		var name = surface?.ResourceName ?? "";
		return WorldMaterial.Grounds.Skip( 1 ).FirstOrDefault( x => name.Contains( x, StringComparison.OrdinalIgnoreCase ) ) ?? "default";
	}
}
