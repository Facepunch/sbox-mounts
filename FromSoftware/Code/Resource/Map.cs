using System;
using Sandbox.Volumes;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>Assembles a map from its placed pieces, objects, collision and light.</summary>
class MapLoader( string map ) : SceneLoader<GameMount>
{
	/// <summary>The maps there are, by the names of their files.</summary>
	public static readonly Dictionary<string, string> Maps = new()
	{
		["m10_00_00_00"] = "The Depths",
		["m10_01_00_00"] = "Undead Burg",
		["m10_02_00_00"] = "Firelink Shrine",
		["m11_00_00_00"] = "Painted World of Ariamis",
		["m12_00_00_01"] = "Darkroot Garden",
		["m12_01_00_00"] = "Royal Wood and Oolacile",
		["m13_00_00_00"] = "The Catacombs",
		["m13_01_00_00"] = "Tomb of the Giants",
		["m13_02_00_00"] = "Great Hollow and Ash Lake",
		["m14_00_00_00"] = "Blighttown",
		["m14_01_00_00"] = "Demon Ruins and Lost Izalith",
		["m15_00_00_00"] = "Sen's Fortress",
		["m15_01_00_00"] = "Anor Londo",
		["m16_00_00_00"] = "New Londo Ruins",
		["m17_00_00_00"] = "The Duke's Archives",
		["m18_00_00_00"] = "Kiln of the First Flame",
		["m18_01_00_00"] = "Undead Asylum"
	};

	const int CandleEffect = 511, TorchEffect = 530;

	/// <summary>
	/// The ground whose smooth collision lacks much of the real floor. Found by comparing both versions with each other.
	/// </summary>
	static readonly Dictionary<string, string[]> DetailedGround = new()
	{
		["m10_01_00_00"] = ["1001B1", "1014B1", "1098B1", "1112B1", "1115B1", "1124B1", "1125B1"],
		["m10_02_00_00"] = ["0017B2", "0018B2"],
		["m11_00_00_00"] = ["2037B0"],
		["m12_00_00_01"] = ["0000B0", "0009B0", "0018B0", "0034B0", "0060B0", "0069B0", "0118B0", "0119B0"],
		["m12_01_00_00"] = ["0099B1", "1112B1", "2101B1", "2108B1", "3095B1"],
		["m13_01_00_00"] = ["0029B1"],
		["m14_00_00_00"] = ["0032B0", "0801B0", "0802B0"],
		["m14_01_00_00"] = ["0007B1"],
		["m15_01_00_00"] = ["0001B1", "0025B1", "0027B1", "0041B1", "0042B1", "0116B1"],
		["m16_00_00_00"] = ["0024B0", "0041B0", "0100B0"],
		["m17_00_00_00"] = ["0005B0", "0015B0", "0022B0", "0023B0", "0024B0", "0032B0", "0041B0", "0044B0", "0045B0", "0049B0", "0090B0", "0093B0", "0101B0", "0124B0"],
		["m18_00_00_00"] = ["0011B0", "0014B0"]
	};

	/// <summary>
	/// The part of the above that needs the smooth collision as well. The two versions divide the floor differently, so where a piece
	/// changes to the detailed one, a doorway to the next can be left without any floor.
	/// </summary>
	static readonly Dictionary<string, string[]> MendedGround = new()
	{
		["m10_01_00_00"] = ["1115B1", "1125B1"],
		["m12_00_00_01"] = ["0009B0", "0018B0", "0034B0"],
		["m12_01_00_00"] = ["2101B1", "3095B1"],
		["m15_01_00_00"] = ["0025B1", "0027B1"],
		["m17_00_00_00"] = ["0022B0", "0023B0", "0032B0", "0101B0", "0124B0"],
		["m18_00_00_00"] = ["0014B0"]
	};

	/// <summary>
	/// Where to start instead of the usual place, by the number that scripts know it by. Blighttown and the Tomb of the Giants begin in
	/// the door to the map before, with nothing behind it, so there one starts at a bonfire.
	/// </summary>
	static readonly Dictionary<string, int> Starts = new() { ["m13_01_00_00"] = 1310970, ["m14_00_00_00"] = 1400980 };

	/// <summary>In the Undead Asylum: the floor, wall and boulder that break, while they do and afterwards.</summary>
	static readonly HashSet<int> LaterObjects = [1811201, 1811202, 1811211, 1811212, 1811216, 1811217];

	/// <summary>
	/// Bodies that hold items (o0500 to o0504), and people who were cursed (o0100 and o0101), kept in the air until they are needed.
	/// Without the pose that scripts give them they stand upright.
	/// </summary>
	static readonly string[] Unposed = ["o050", "o010"];

	/// <summary>How the names of map pieces start that are the sky, and what hangs in it.</summary>
	const string Sky = "m9";

	/// <summary>Far enough to see the sky, which is a model around the whole area.</summary>
	const float SkyDistance = 300000;

	/// <summary>What the cube maps come to on average, for the engine's ambient light.</summary>
	const float EnvironmentBrightness = 0.3f;

	DrawParam settings;
	int block;
	ILookup<string, int> uses;
	ILookup<string, Msb.Link> links;
	Dictionary<int, int> scriptedDoors;

	public override string Title => Maps[map];

	/// <summary>The name of a map from its two numbers. Darkroot Garden has a second version, which is the one in use.</summary>
	static string NameOf( int area, int number ) => $"m{area:00}_{number:00}_00_{((area, number) == (12, 0) ? 1 : 0):00}";

	public static string FileOf( string map ) => $"map/MapStudio/{map}.msb";

	protected override void BuildScene()
	{
		using var data = Host.OpenArchive( FileOf( map ) );
		var contents = Msb.Read( data );
		var root = new GameObject( true, map );
		var world = new GameObject( true, "world" ) { Parent = root };
		world.Tags.Add( "world" );
		block = FindBlock( contents.Parts ) ?? int.Parse( map.AsSpan( 4, 2 ) );
		settings = ReadSettings();
		uses = contents.Uses.ToLookup( x => x.Part, x => x.Action );
		links = contents.Links.ToLookup( x => x.Part );
		scriptedDoors = ReadScriptedDoors();

		var placed = new Dictionary<(string, Numerics.Vector3), MapPiece>();
		foreach ( var part in contents.Parts )
		{
			try
			{
				AddPart( root, world, part, placed );
			}
			catch ( Exception e )
			{
				// The rest of the map is still worth a visit
				Log.Warning( $"No {part.Name} in {map}: {e.Message}" );
			}
		}

		AddMissingSky( world );
		AddWater( root, world );
		var starts = contents.Parts.Where( x => x.Type == Msb.PartType.Player ).ToArray();
		var chosen = Starts.TryGetValue( map, out var entity ) ? Array.FindIndex( starts, x => x.Entity == entity ) : 0;
		var start = starts.ElementAtOrDefault( Math.Max( 0, chosen ) ).Transform.WithScale( 1 );
		new GameObject( true, "spawn" ) { Parent = root, WorldTransform = start }.AddComponent<SpawnPoint>();
		AddLight( root, contents.Captures, start.Position );
		foreach ( var lamp in contents.Lamps ) AddLamp( root, lamp );
		foreach ( var effect in contents.Effects.Where( x => x.Number is TorchEffect or CandleEffect ) )
			new GameObject( true, "flame" ) { Parent = root, WorldPosition = Space.Position( effect.Position ) }.AddComponent<MapFlame>().IsCandle = effect.Number == CandleEffect;
	}

	/// <summary>Doors with a key or a side they open from are left to scripts. Variations of a map share those of the first.</summary>
	Dictionary<int, int> ReadScriptedDoors()
	{
		try
		{
			using var data = Host.OpenArchive( $"event/{map[..^2]}00.emevd.dcx" );
			return Emevd.ReadDoors( data );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Some doors of {map} will not open: {e.Message}" );
			return [];
		}
	}

	void AddPart( GameObject root, GameObject world, Msb.Part part, Dictionary<(string, Numerics.Vector3), MapPiece> placed )
	{
		// Pieces can be shared by variations of an area, and are named after the area
		var (folder, suffix) = ($"map/{map}", $"A{int.Parse( map.AsSpan( 1, 2 ) )}");
		switch ( part.Type )
		{
			case Msb.PartType.MapPiece:
				AddModel( world, part, $"{folder}/{part.Model}{suffix}" );
				break;
			case Msb.PartType.Object when !Unposed.Any( x => part.Model.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) && !LaterObjects.Contains( part.Entity ):
				// Several states of the same thing stand in one place, and scripts pick one
				if ( placed.TryGetValue( (part.Model, part.Position), out var same ) )
				{
					if ( same is not null ) same.Groups = (DrawGroups.Parse( same.Groups ) | part.Drawn).ToString();
					break;
				}

				// What moves is no part of the world
				var source = $"obj/{part.Model}";
				var opening = uses[part.Name].Select( x => Host.FindDoor( part.Model, x ) ).FirstOrDefault( x => x is not null );
				if ( opening is null && scriptedDoors.TryGetValue( part.Entity, out var clip ) ) opening = MovingObjectLoader.ClipName( clip );
				var piece = AddModel( Host.IsBreaking( source ) || opening is not null ? root : world, part, source, opening );
				placed[(part.Model, part.Position)] = piece;
				if ( Host.FindLadder( source ) is { } ladder && AddLadder( root, part, ladder.Foot, ladder.Top ) && piece?.GetComponent<ModelCollider>() is { } rails )
				{
					// They stand in the way of whoever steps onto it from above
					rails.Destroy();
				}

				if ( piece is not null && source.Equals( Bonfire.Source, StringComparison.OrdinalIgnoreCase ) ) piece.GameObject.AddComponent<Bonfire>();
				break;
			case Msb.PartType.Collision when part.Kind == Msb.CollisionKind.Ground:
				AddGround( world, part, $"{folder}/l{part.Model[1..]}{suffix}", $"{folder}/{part.Model}{suffix}" );
				break;
			case Msb.PartType.Collision when part.Kind is Msb.CollisionKind.Kill or Msb.CollisionKind.KillAlone:
				AddKillZone( root, part, $"{folder}/{part.Model}{suffix}" );
				break;
		}
	}

	GameObject Place( GameObject parent, Msb.Part part ) => new( true, part.Name ) { Parent = parent, WorldTransform = part.Transform };

	/// <summary>Adds what is seen and solid of a part. A door has the name of the animation that opens it.</summary>
	MapPiece AddModel( GameObject parent, Msb.Part part, string source, string opening = null )
	{
		// Some only mark a place. The engine would draw a large sign that the model is missing
		if ( Host.LoadModel( source ) is not { IsError: false, MeshCount: > 0 } model ) return null;
		var go = Place( parent, part );
		var isDoor = opening is not null && AddDoor( go, part, model, source, opening );
		if ( isDoor ) go.NetworkMode = NetworkMode.Object;
		else if ( Host.IsBreaking( source ) )
		{
			// It hangs on its wall until something touches it
			var prop = go.AddComponent<Prop>();
			(prop.StartAsleep, prop.Model) = (true, model);
			go.NetworkMode = NetworkMode.Object;
			go.Tags.Add( "removable" );
		}
		else
		{
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = part.CastsShadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		}

		// The solid shapes of the model itself are for things to throw around, and would close arches and gates
		if ( !isDoor && !Host.IsBreaking( source ) && Host.LoadModel( source + ObjectCollisionLoader.Suffix ) is { Physics.Parts.Count: > 0 } collision ) AddCollider( go, collision );

		if ( settings is not null )
		{
			var lighting = go.AddComponent<PartLighting>( false );
			lighting.IsObject = part.Type == Msb.PartType.Object;
			var light = settings.Surface( IsUnset( part.Light ) ? PartLight.Usual( block ) : part.Light, block );
			lighting.Light = lighting.IsObject ? light.WithLeast() : light;
			lighting.Enabled = true;
		}

		var piece = go.AddComponent<MapPiece>();
		(piece.Map, piece.Groups, piece.Place) = (map, part.Drawn.ToString(), go.WorldPosition);
		return piece;
	}

	/// <summary>How close to the ground water has to be for anyone to get to it, or to shoot at it. The rest is scenery.</summary>
	const float WaterReach = 1000;

	/// <summary>Lets things splash and swim in the water of the map.</summary>
	static void AddWater( GameObject root, GameObject world )
	{
		var grounds = world.Children.Where( x => x.GetComponent<MapGround>() is not null ).Select( x => x.GetComponent<ModelCollider>().Model.PhysicsBounds.Transform( x.WorldTransform ).Grow( WaterReach ) ).ToArray();
		foreach ( var piece in world.Children.Where( x => x.GetComponent<MapPiece>() is not null ).ToArray() )
			foreach ( var area in WaterAreas.Of( piece.GetComponent<ModelRenderer>().Model ) )
			{
				var place = area.Transform( piece.WorldTransform );
				if ( !grounds.Any( x => x.Overlaps( place ) ) ) continue;
				new GameObject( true, "water" ) { Parent = root, WorldPosition = place.Center, WorldRotation = piece.WorldRotation }.AddComponent<MapWater>().Size = area.Size * piece.WorldScale;
			}
	}

	/// <summary>Makes a part a door that people can open. False if it has no such animation.</summary>
	bool AddDoor( GameObject go, Msb.Part part, Model solid, string source, string opening )
	{
		if ( Host.LoadModel( source + MovingObjectLoader.Suffix ) is not { IsError: false } model || !model.AnimationNames.Contains( opening ) ) return false;
		var body = go.AddComponent<SkinnedModelRenderer>();
		(body.Model, body.UseAnimGraph) = (model, false);
		body.RenderType = part.CastsShadow ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		AddCollider( go, solid );
		var door = go.AddComponent<MapDoor>();
		(door.Body, door.Clip) = (body, opening);
		return true;
	}

	/// <summary>How wide the space is that someone climbs in, how deep, and how far its middle is in front of where they start.</summary>
	const float LadderWidth = 40, LadderDepth = 30, LadderReach = 12;

	/// <summary>Some benches and stairs have the markers of a ladder at one height.</summary>
	const float LowestLadder = 60;

	/// <summary>Adds what the engine's players climb in, who face along its thin side. False if there is nothing to climb.</summary>
	static bool AddLadder( GameObject parent, Msb.Part part, Vector3 foot, Vector3 top )
	{
		(foot, top) = (part.Transform.PointToWorld( foot ), part.Transform.PointToWorld( top ));
		var facing = (top - foot).WithZ( 0 ).Normal;
		if ( top.z - foot.z < LowestLadder || facing.IsNearlyZero() ) return false;
		var go = new GameObject( true, "ladder" ) { Parent = parent, WorldPosition = (foot + facing * LadderReach).WithZ( (foot.z + top.z) / 2 ), WorldRotation = Rotation.LookAt( facing ) };
		go.Tags.Add( "ladder" );
		var space = go.AddComponent<BoxCollider>();
		(space.Scale, space.IsTrigger, space.Static) = (new Vector3( LadderDepth, LadderWidth, top.z - foot.z ), true, true);
		var ladder = go.AddComponent<MapLadder>();
		(ladder.Top, ladder.Edge) = (top, foot.WithZ( top.z ));
		return true;
	}

	/// <summary>
	/// Adds what people walk on. The simple version is made for that, while the detailed one has every loose stone to trip on.
	/// </summary>
	void AddGround( GameObject parent, Msb.Part part, string smooth, string detailed )
	{
		var needsDetail = IsListed( DetailedGround, part.Model );
		if ( ((needsDetail ? Host.LoadModel( detailed ) : null) ?? Host.LoadModel( smooth ) ?? Host.LoadModel( detailed )) is not { IsError: false } model ) return;
		var go = Place( parent, part );
		AddCollider( go, model );
		if ( IsListed( MendedGround, part.Model ) && Host.LoadModel( smooth ) is { IsError: false } rest ) AddCollider( go, rest );

		var ground = go.AddComponent<MapGround>();
		(ground.Map, ground.Shown, ground.Capture) = (map, part.Shown.ToString(), part.Capture);
		ground.Neighbours = [.. links[part.Name].Select( x => $"{NameOf( x.Area, x.Block )} {x.Shown}" )];
		if ( settings is null ) return;
		var isUnset = IsUnset( part.Light );
		if ( !isUnset ) ground.Area = settings.Area( part.Light, block );
		(ground.Light, ground.IsLit) = (settings.OnCharacters( isUnset ? PartLight.Usual( block ) : part.Light, block ), true);
	}

	/// <summary>
	/// Some ground lists no sky, as at the borders of a map, where the game draws that of the next one. While that one is not
	/// here, the usual sky is seen from there as well. Not what only stands behind some windows, as in the Depths: it would cut through rooms.
	/// </summary>
	static void AddMissingSky( GameObject world )
	{
		var skies = world.Children.Where( x => x.Name.StartsWith( Sky, StringComparison.OrdinalIgnoreCase ) ).Select( x => x.GetComponent<MapPiece>() ).Where( x => x is not null ).ToArray();
		var seen = world.Children.Select( x => x.GetComponent<MapGround>() ).Where( x => x is not null ).Select( x => DrawGroups.Parse( x.Shown ) ).Where( x => !x.IsEmpty )
			.ToLookup( x => string.Join( ' ', skies.Index().Where( y => DrawGroups.Parse( y.Item.Groups ).Shares( x ) ).Select( y => y.Index ) ) );
		if ( seen.Where( x => x.Key.Length > 0 ).MaxBy( x => x.Count() ) is not { } usual ) return;

		var missing = seen[""].Aggregate( default( DrawGroups ), ( all, x ) => all | x );
		foreach ( var index in usual.Key.Split( ' ' ) )
		{
			var sky = skies[int.Parse( index )];
			if ( !SurroundsGround( sky, world ) ) continue;
			sky.Alone = missing.ToString();
		}
	}

	static bool SurroundsGround( MapPiece sky, GameObject world )
	{
		var around = sky.GetComponent<ModelRenderer>().Model.Bounds.Transform( sky.WorldTransform );
		return world.Children.Where( x => x.GetComponent<MapGround>() is not null ).Select( x => x.GetComponent<ModelCollider>().Model.PhysicsBounds.Transform( x.WorldTransform ) )
			.All( x => around.Mins.x < x.Mins.x && around.Mins.y < x.Mins.y && around.Maxs.x > x.Maxs.x && around.Maxs.y > x.Maxs.y );
	}

	bool IsListed( Dictionary<string, string[]> list, string model ) => list.TryGetValue( map, out var ground ) && ground.Contains( model[1..], StringComparer.OrdinalIgnoreCase );

	static ModelCollider AddCollider( GameObject go, Model model )
	{
		var collider = go.AddComponent<ModelCollider>();
		(collider.Model, collider.Static) = (model, true);
		return collider;
	}

	/// <summary>Ground can be exactly where people die, as in the Tomb of the Giants. They would stand on it unharmed.</summary>
	const float KillHeight = 10;

	/// <summary>Where someone who falls too far dies.</summary>
	void AddKillZone( GameObject parent, Msb.Part part, string source )
	{
		if ( Host.LoadModel( source ) is not { IsError: false } model ) return;
		var go = Place( parent, part );
		go.WorldPosition += Vector3.Up * KillHeight;
		AddCollider( go, model ).IsTrigger = true;
		var hurt = go.AddComponent<TriggerHurt>();
		(hurt.Damage, hurt.Rate) = (10000, 0.1f);
		hurt.DamageTags.Add( "fall" );
	}

	/// <summary>The area's own light and fog, or null for areas without any.</summary>
	DrawParam ReadSettings()
	{
		try
		{
			using var data = Host.OpenArchive( $"param/DrawParam/a{map[1..3]}_DrawParam.parambnd.dcx" );
			var read = DrawParam.Read( data );

			// Everything without a setting of its own falls back to these, so they have to be there
			read.Area( PartLight.Usual( block ), block );
			read.Surface( PartLight.Usual( block ), block );
			return read;
		}
		catch ( Exception e )
		{
			Log.Warning( $"No light settings for {map}: {e.Message}" );
			return null;
		}
	}

	/// <summary>The tables of an area have ten rows for each of its maps, which are not always in the order of their names.</summary>
	static int? FindBlock( List<Msb.Part> parts ) => parts
		.Where( x => x.Type == Msb.PartType.MapPiece && x.Light.Light is > 0 and < 255 )
		.GroupBy( x => x.Light.Light / 10 ).MaxBy( x => x.Count() )?.Key;

	/// <summary>Row 0 is only a setting of its own in the first map of an area.</summary>
	bool IsUnset( PartLight rows ) => block > 0 && rows is { Light: 0, Fog: 0, Scattering: 0 };

	void AddLight( GameObject root, List<Msb.Capture> captures, Vector3 center )
	{
		var area = settings?.Area( PartLight.Usual( block ), block );
		var surface = settings?.Surface( PartLight.Usual( block ), block );

		// The surfaces of the map only take the shadow of the sun. Its light and the ambient light are for what comes from
		// elsewhere, as bright as something white would be in the map.
		Vector3 shade = new( 0.5f ), light = new( 0.5f );
		if ( surface is { } s )
		{
			shade = area.Value.ToneMap( (s.SkyAmbient + s.GroundAmbient) * 0.5f );
			light = area.Value.ToneMap( (s.SkyAmbient + s.GroundAmbient) * 0.5f + s.EnvironmentDiffuse * EnvironmentBrightness ) - shade;
		}

		var sun = new GameObject( true, "sun" ) { Parent = root, WorldRotation = Rotation.LookAt( area?.ShadowDirection ?? new Vector3( 1, 1, -1 ) ) };
		var directional = sun.AddComponent<DirectionalLight>();
		(directional.LightColor, directional.Shadows) = (new Color( light.x, light.y, light.z ), true);
		new GameObject( true, "ambient" ) { Parent = root }.AddComponent<AmbientLight>().Color = new Color( shade.x, shade.y, shade.z );

		// Metal is black without anything to reflect
		var probe = new GameObject( true, "reflections" ) { Parent = root, WorldPosition = center + Vector3.Up * 100 }.AddComponent<EnvmapProbe>( false );
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.Bounds = BBox.FromPositionAndSize( Vector3.Zero, 60000 );
		probe.ZFar = SkyDistance;
		probe.Enabled = true;
		probe.AddComponent<LateReflections>();

		if ( settings is null ) return;

		// The surfaces have the game's own tone mapping already. That of the camera on top of it would leave dark rooms black
		var view = new GameObject( true, "view" ) { Parent = root };
		view.AddComponent<PostProcessVolume>().SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
		var tones = view.AddComponent<Tonemapping>();
		(tones.Mode, tones.AutoExposureEnabled) = (Tonemapping.TonemappingMode.Linear, false);

		var lighting = new GameObject( true, "lighting" ) { Parent = root, WorldPosition = center }.AddComponent<MapLighting>();
		(lighting.Map, lighting.Area, lighting.Surface) = (map, area.Value, surface.Value);
		foreach ( var (index, capture) in captures.Index() )
		{
			string textures = $"map/{map[..3]}", place = $"{map[..6]}_{capture.Number:0000}";
			if ( MapLighting.CubeMaps.All( x => Host.HasTexture( $"{textures}/{MapLighting.CubeName( place, x )}" ) ) )
				lighting.Captures.Add( new() { Index = index, Position = Space.Position( capture.Position ), Folder = $"mount://{Host.Ident}/{textures}", Place = place } );
		}
	}

	void AddLamp( GameObject root, Msb.Lamp lamp )
	{
		if ( settings?.Lamp( lamp.Row ) is not { } light ) return;
		var go = new GameObject( true, "lamp" ) { Parent = root, WorldPosition = Space.Position( lamp.Position ) };
		var point = go.AddComponent<PointLight>();
		(point.Shadows, point.Radius, point.Attenuation) = (false, light.End, light.Attenuation);
		go.AddComponent<MapLamp>().Color = light.Color;
	}
}
