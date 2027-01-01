using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// An area of the station in a scene. It draws the area and makes it solid, both without a GameObject for each of its
/// thousands of parts, and has the lamps, reflections and decals there that are near whoever's looking.
/// </summary>
[Title( "Talos I Area" ), Category( "Prey" ), Icon( "rocket_launch" ), Hide]
public sealed class StationWorld : Component
{
	/// <param name="Whole">Whether it's one of all the areas, which then take turns to be there.</param>
	/// <param name="Begins">Whether it's the one that players start in.</param>
	/// <param name="Placed">Whether the station has been put on a map that's of something else, which there's still to be seen of outside.</param>
	internal sealed record Data( StationLevel Level, List<Vector3> Spots, PreyGameMount Host, bool Whole, bool Begins, bool Placed = false )
	{
		/// <summary>Where that has been put.</summary>
		public Transform At { get; init; } = global::Transform.Zero;
	}

	Transform At => data?.At ?? global::Transform.Zero;

	/// <summary>What the maps that are loaded have in them. Their scenes only have the names.</summary>
	internal static readonly Dictionary<string, Data> Registry = new();

	/// <summary>The scene that a map is being put together in, which is only saved and never played.</summary>
	internal static readonly WeakReference<Scene> Building = new( null );

	static readonly List<StationWorld> all = new();

	[Property] public string Key { get; set; }

	/// <summary>How big the boxes are that it's made solid in, how near those have to be, and how long a frame may go on with it.</summary>
	const float BoxSize = 1024, SolidWithin = 5000, SolidInSpace = 2600, SolidAtStart = 2500, SolidInLock = 1500;
	const double FrameTime = 3;
	const int MostPerBox = 20;

	/// <summary>How many lamps are on at most, and how many of those cast shadows.</summary>
	const int MostLamps = 160, MostShadows = 8;
	const float ShadowsStay = 2;
	const int MostProbes = 48;
	internal const int ProbeSize = 128;

	/// <summary>How near something painted on a wall has to be, for each inch of its size.</summary>
	const float DecalReach = 45, DecalFarthest = 4500;
	const int MostDecals = 220;

	/// <summary>The size of a part of the navigation mesh, the steps that its height goes in, and how far around whoever walks on it there is one.</summary>
	const float TileSize = 1024, TileStep = 1024, TilesWithin = 2300;

	/// <summary>The same around a player while nobody else is there.</summary>
	const float TilesAlone = 500;

	/// <summary>How near to creatures and things that have been left in another area that one stays solid.</summary>
	const float SolidAround = 600;

	/// <summary>The same for other players and for the creatures around them, on the machine that has the game going, and how far around them there's a mesh to walk on.</summary>
	const float SolidForOthers = 1900, TilesForOthers = 1300;

	/// <summary>The size of the boxes that tell which area somebody's in.</summary>
	const float PlaceSize = 384;

	sealed class Box
	{
		public BBox Bounds;
		public int Reaches;
		public readonly List<(Model Model, Transform World)> Parts = new();
	}

	/// <summary>Everywhere that there's one of a model, drawn at once. Where it can be seen through each is on its own, to be drawn from back to front.</summary>
	sealed class Thing
	{
		public Model Model;
		public bool Alone;
		public SceneObject Drawn;
		public readonly List<Transform> Places = new();
	}

	readonly List<Thing> things = new();
	StationProps props;
	internal StationProps Props => props;
	readonly Dictionary<(int, int, int), int> places = new();
	int drawnCount;
	bool shown, drawn;
	float lowest;
	readonly List<Box> waiting = new();
	readonly List<(GameObject Holder, Box Box)> solid = new();
	readonly List<GameObject> lifts = new();
	readonly List<(GameObject Holder, int Reaches)> reaching = new();
	int indoors;
	readonly Dictionary<int, SceneLight> lamps = new();
	readonly Dictionary<int, SceneCubemap> probes = new();
	readonly Dictionary<int, GameObject> decals = new();
	readonly List<StationDoor> doors = new();

	/// <summary>What there is of the navigation mesh, and for which areas. They're all in the same one, and may be above each other.</summary>
	static readonly Dictionary<(int X, int Y), (int Low, int High, int Areas)> tiles = new();
	static Task making;
	static Scene tilesOf;
	float asked = -100;
	bool here = true;
	string looks;
	SceneCubemap everywhere;
	SceneDirectionalLight sun;
	Data data;
	Vector3? sortedFor, chosenFor;
	TimeSince sinceChosen, sinceDoors, sinceTiles;

	internal int Drawn => drawnCount;
	internal bool Shown => shown;
	internal int Waiting => waiting.Count;
	/// <summary>Those that are on near a place.</summary>
	internal IEnumerable<SceneLight> LampsNear( Vector3 at, float radius ) => lamps.Values.Where( x => x.IsValid() && x.RenderingEnabled && x.Position.Distance( at ) < radius );

	internal int LampsOn => lamps.Values.Count( x => x.RenderingEnabled );
	internal int ProbesOn => probes.Values.Count( x => x.RenderingEnabled );
	internal int DecalsOn => decals.Values.Count( x => x.Enabled );
	internal IReadOnlyList<StationDoor> Doors => doors;
	internal StationLevel Level => data?.Level;

	protected override void OnEnabled()
	{
		if ( Building.TryGetTarget( out var building ) && Scene == building )
			return;
		if ( Key is null || !Registry.TryGetValue( Key, out data ) )
		{
			Log.Warning( $"Prey: nothing is known of {Key}. Load the map from its own file" );
			return;
		}
		all.Add( this );
		props = new StationProps( this );

		var boxes = new Dictionary<(int, int, int, int), Box>();
		var parts = data.Level.Models;
		var same = new Dictionary<Model, Thing>();
		lowest = float.MaxValue;
		for ( int i = 0; i < parts.Count; i++ )
		{
			var part = parts[i];
			if ( (part.Loose ? data.Host.Station.GetLoose( part.Model ) : part.Breaks ? data.Host.Station.GetBreakable( part.Model ) : data.Host.Station.Get( part.Model )) is not { } model )
				continue;
			if ( !data.Level.Views.Contains( i ) )
			{
				lowest = MathF.Min( lowest, part.World.Position.z );
				var place = PlaceOf( part.World.Position, PlaceSize );
				places[place] = places.GetValueOrDefault( place ) + 1;
			}
			if ( part.Loose )
			{
				props.Add( model, part.World, PropKind.Of( part.Model.Model ).Name, i );
				continue;
			}
			if ( part.Breaks )
			{
				props.Add( model, part.World, "Hardened GLOO", i, true );
				continue;
			}
			if ( model.MeshCount > 0 )
			{
				bool alone = data.Host.Station.Blends( part.Model );
				Thing thing = null;
				if ( alone || !same.TryGetValue( model, out thing ) )
				{
					things.Add( thing = new Thing { Model = model, Alone = alone } );
					if ( !alone )
						same[model] = thing;
				}
				thing.Places.Add( part.World );
			}
			if ( part.Solid )
				AddSolid( boxes, model, part.World, data.Level.Blocks?[i] ?? 0 );
		}
		foreach ( var door in data.Level.Doors )
			AddDoor( boxes, door );
		_ = PrepareSounds();
		foreach ( var lift in data.Level.Lifts )
			AddLift( lift );
		waiting.AddRange( boxes.Values );

		// What's near there of another area would only be in the way, with nothing to be seen of it
		foreach ( var spot in data.Placed || data.Whole && !data.Begins ? new List<Vector3>() : data.Spots )
			MakeSolid( spot, SolidAtStart, double.MaxValue );

		// Where nothing says what a place looks like, it's as the biggest one that does
		if ( data.Level.Probes.Count > 0 && !Application.IsHeadless && !(data.Placed && data.Level.Area.Id == StationArea.Exterior) )
		{
			var most = data.Level.Probes.MaxBy( x => x.Box.Volume );
			var bounds = data.Level.Models.Count > 0 ? BBox.FromPoints( data.Level.Models.Select( x => x.World.Position ) ).Grow( 2000 ) : most.Box;
			bool space = data.Level.Area.Id == StationArea.Exterior;
			if ( (space ? data.Host.Probes.Earthshine() : data.Host.Probes.Get( most.Texture, ProbeSize )) is { } texture )
			{
				var middle = new Transform( bounds.Center, space ? Rotation.Identity : most.World.Rotation );
				var turned = BBox.FromPositionAndSize( Vector3.Zero, bounds.Size.Length * 2 );
				everywhere = new SceneCubemap( Scene.SceneWorld, texture, turned ) { Transform = middle, TintColor = space ? Color.White : most.Color * 0.6f, Projection = SceneCubemap.ProjectionMode.Sphere, Priority = (space ? -2000 : -1000) + Above, Feathering = 8, RenderingEnabled = !data.Whole };
			}
		}

		foreach ( var (at, gloo, wide) in StationMemory.For( Scene ) )
			Know( at, gloo, wide );
		StationShare.Settle( Scene, AreaId, props );
		if ( Networking.IsActive && !Networking.IsHost && !StationMemory.Asked )
		{
			StationMemory.Asked = true;
			AskChanges();
		}

		if ( Application.IsHeadless )
			return;
		if ( data.Level.Area.Id == StationArea.Exterior && !data.Placed )
			MakeSun();
		if ( data.Spots.Count > 0 && (!data.Whole || data.Begins) )
		{
			shown = true;
			Draw();
			Choose( data.Spots[0] + Vector3.Up * 60 );
		}
		else if ( data.Whole )
		{
			readying = true;
			filled = 0;
			while ( !data.Placed && Filling )
				Fill();
		}
	}

	/// <summary>Has something of this area be as it's been left, with nothing of that to be seen or heard.</summary>
	void Know( Vector3 at, bool gloo, bool wide )
	{
		if ( gloo )
			props.Smash( At.PointToWorld( at ), Vector3.Zero, null, true );
		else
			DoorNear( at )?.Put( wide );
	}

	[Rpc.Host]
	static void AskChanges()
	{
		StationShare.Answer( Game.ActiveScene, Rpc.Caller );
		var changes = StationMemory.For( Game.ActiveScene );
		if ( changes.Length == 0 )
			return;
		using ( Rpc.FilterInclude( Rpc.Caller ) )
			TellChanges( changes.Select( x => x.At ).ToArray(), changes.Select( x => (byte)((x.Gloo ? 1 : 0) | (x.Wide ? 2 : 0)) ).ToArray() );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellChanges( Vector3[] at, byte[] what )
	{
		if ( Networking.IsHost || at is null || what is null )
			return;
		var scene = Game.ActiveScene;
		for ( int i = 0; i < at.Length && i < what.Length; i++ )
		{
			var (gloo, wide) = ((what[i] & 1) != 0, (what[i] & 2) != 0);
			StationMemory.Note( scene, at[i], gloo, wide );
			foreach ( var world in all.Where( x => x.Scene == scene && x.data is not null ).ToArray() )
				world.Know( at[i], gloo, wide );
		}
	}

	/// <summary>Only somebody's own machine knows for certain which of two areas they're in where those are in the same place.</summary>
	static (StationWorld World, TimeSince Since) told;

	void Tell()
	{
		if ( Networking.IsHost || !Networking.IsActive || told.World == this && told.Since < 5 )
			return;
		told = (this, 0);
		TellArea( data.Level.Id );
	}

	[Rpc.Host]
	static void TellArea( ulong area ) => StationMemory.IsIn( Game.ActiveScene, Rpc.CallerId, area );

	/// <summary>The area that a player is in, by what their own machine says if it's another one.</summary>
	static StationWorld AreaOf( PlayerController player ) => player.IsProxy && player.Network.OwnerId is var who && Find( player.Scene, StationMemory.WhereIs( player.Scene, who ) ) is { } its ? its : AreaFor( player.Scene, player.WorldPosition + Vector3.Up * 40 );

	/// <summary>What the map that it's been put on looks like isn't what's to be seen in anything shiny in here.</summary>
	int Above => data.Placed ? 20000 : 0;

	/// <summary>The sun, as the game has it, with nothing to soften its shadows. Only what's outside is lit by it.</summary>
	void MakeSun() => sun = new SceneDirectionalLight( Scene.SceneWorld, Rotation.LookAt( -StationSky.Sun ), new Color( 0.88f, 0.76f, 0.58f ) * 3.2f ) { ShadowsEnabled = true, RenderingEnabled = !data.Whole };

	static (int, int, int) PlaceOf( Vector3 at, float size ) => ((int)MathF.Floor( at.x / size ), (int)MathF.Floor( at.y / size ), (int)MathF.Floor( at.z / size ));

	const int InRoom = 100000;

	/// <summary>How much of this area there is around a place, and that it's in one of its rooms.</summary>
	int Holds( Vector3 at )
	{
		if ( data is null )
			return 0;
		int count = data.Level.Fills( at ) ? InRoom : 0;
		var (x, y, z) = PlaceOf( at, PlaceSize );
		for ( int i = -1; i <= 1; i++ )
			for ( int j = -1; j <= 1; j++ )
				for ( int k = -1; k <= 1; k++ )
					count += places.GetValueOrDefault( (x + i, y + j, z + k) );
		return count;
	}

	/// <summary>The area that a place is in. Outside of all of them it's space.</summary>
	static StationWorld AreaOf( Scene scene, Vector3 at )
	{
		StationWorld best = null, space = null;
		int most = 0;
		foreach ( var world in all )
		{
			if ( world.Scene != scene || world.data is null )
				continue;
			if ( !world.data.Whole )
				return world;
			bool exterior = world.data.Level.Area.Id == StationArea.Exterior;
			if ( exterior )
				space = world;
			// The station's walls are around its rooms as well
			int holds = exterior ? world.data.Level.InAirlock( at ) ? int.MaxValue : world.Holds( at ) / 3 : world.Holds( at );
			if ( holds > most )
				(best, most) = (world, holds);
		}
		return best ?? space;
	}

	static (float Time, Vector3 Eye, StationWorld World) seen;

	/// <summary>Where a door or a lift has last brought whoever's looking. Another area may have a room around that.</summary>
	static (Vector3 At, StationWorld World, float Time) brought;

	/// <summary>How far from there it's certain that they're still in the same one.</summary>
	const float Settled = 1800;

	/// <summary>
	/// The area that comes after the last one. There are doors, lifts and airlocks between them, and those say where they lead to. So whoever
	/// walks stays in the same one, whatever else there is around them: the areas' rooms are larger than the station's walls leave space for,
	/// and in places there's more of another area nearby than of the one that they're in. It's only told by that for those who get about otherwise.
	/// </summary>
	StationWorld Next( Vector3 eye )
	{
		var its = AreaOf( Scene, eye );
		if ( its is null || !seen.World.IsValid() || seen.World.Scene != Scene || seen.World.data is not { Whole: true } last )
			return its;
		bool wasOut = last.Level.Area.Id == StationArea.Exterior;
		if ( wasOut && last.Level.InAirlock( seen.Eye ) && !last.Level.InAirlock( eye ) && last.Level.LeadsIn( seen.Eye, eye ) && Find( Scene, last.Level.AirlockOf( seen.Eye ) ) is { } inside )
		{
			// The floor in there has to be one before they're on it
			inside.MakeSolid( eye, 500, double.MaxValue );
			// The end of some airlocks is only there outside. Who gets through the door there anyway is still in it
			if ( Scene.Trace.Ray( eye, eye + Vector3.Down * 300 ).IgnoreDynamic().RunAll().Any( x => x.GameObject?.Parent?.GetComponent<StationWorld>() == inside ) )
				return inside;
			return seen.World;
		}
		if ( its == seen.World )
			return its;
		bool isOut = its.data.Level.Area.Id == StationArea.Exterior, moved = seen.Eye.Distance( eye ) > 1000;
		if ( !wasOut && (its.data.Level.InAirlock( eye ) || moved && !isOut) )
			return its;
		if ( wasOut && moved && its.data.Level.Fills( eye ) )
		{
			// They've been put somewhere else, like at the start again
			its.MakeSolid( eye, 500, double.MaxValue );
			if ( Scene.Trace.Ray( eye, eye + Vector3.Down * 300 ).IgnoreDynamic().Run().Hit )
				return its;
		}
		if ( wasOut && !isOut && Passes() )
		{
			// Through the hull and into a room, which has a floor and a ceiling
			if ( entered.Time > Time.Now || Time.Now > entered.Time + 0.3f || entered.World != its )
				entered = (Time.Now, its, its.IsAround( eye ));
			if ( entered.Is )
				return its;
		}
		if ( !Passes() )
		{
			// The hull has gaps that look like rooms from within, but nobody gets into those that way
			if ( wasOut || seen.World.Holds( eye ) > 0 && !Under( eye, its ) )
				return seen.World;
			return its;
		}
		if ( !wasOut && !isOut )
		{
			// Where two of them are in the same place, whoever goes through walls stays in the one until there's clearly more of the other
			int before = seen.World.Holds( eye ), now = its.Holds( eye );
			return before >= InRoom == now >= InRoom && now % InRoom < before % InRoom * 2 ? seen.World : its;
		}
		if ( !wasOut && last.Level.Fills( eye ) )
			return seen.World;
		// Whoever goes through a wall is in the middle of the station then, or isn't any more
		if ( shutIn.Time > Time.Now || Time.Now > shutIn.Time + 0.3f )
			shutIn = (Time.Now, (!wasOut || its.data.Level.Fills( eye )) && ShutIn( eye ));
		return shutIn.Is == wasOut ? its : seen.World;
	}

	static (float Time, StationWorld World, bool Is) entered;

	/// <summary>Whether there's something solid of this area both above and below a place.</summary>
	bool IsAround( Vector3 at )
	{
		MakeSolid( at, 500, double.MaxValue );
		return Has( Vector3.Down * 700 ) && Has( Vector3.Up * 1600 );

		bool Has( Vector3 way ) => Scene.Trace.Ray( at, at + way ).IgnoreDynamic().RunAll().Any( x => x.GameObject?.Parent == GameObject );
	}

	/// <summary>Whether whoever's looking stands on something of an area inside, and there's nothing of the last one to stand on.</summary>
	bool Under( Vector3 eye, StationWorld its )
	{
		if ( its.data.Level.Area.Id == StationArea.Exterior )
			return false;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		var from = player.IsValid() && player.WorldPosition.Distance( eye ) < 400 ? player.WorldPosition + Vector3.Up * 20 : eye;
		bool found = false;
		foreach ( var hit in Scene.Trace.Ray( from, from + Vector3.Down * 200 ).IgnoreDynamic().RunAll() )
		{
			var on = hit.GameObject?.Parent?.GetComponent<StationWorld>();
			if ( on == seen.World )
				return false;
			found |= on == its;
		}
		return found;
	}

	static (float Time, bool Is) shutIn;

	/// <summary>When whoever's looking could last go through walls.</summary>
	static float passed;

	/// <summary>Whether whoever's looking goes through walls, or has only just stopped.</summary>
	bool Passes()
	{
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !player.IsValid() || player.Tags.Has( "noclip" ) )
			passed = Time.Now;
		return passed <= Time.Now && Time.Now < passed + 2;
	}

	/// <summary>Whether there's something solid nearly all around.</summary>
	bool ShutIn( Vector3 at )
	{
		int hits = 0, all = 0;
		for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
				for ( int z = -1; z <= 1; z++ )
				{
					if ( x == 0 && y == 0 && z == 0 )
						continue;
					all++;
					if ( Scene.Trace.Ray( at, at + new Vector3( x, y, z ).Normal * SolidInSpace ).IgnoreDynamic().Run().Hit )
						hits++;
				}
		return hits >= all - 2;
	}

	/// <summary>Whether what this one has is there for whoever's looking. The rest of the station isn't, as it's in the way of this one's walls.</summary>
	internal bool IsHere => here;

	/// <summary>The area that something is in. Near whoever's looking that's the one that they're in, or else how it looks to them wouldn't be how it is.</summary>
	static StationWorld AreaFor( Scene scene, Vector3 at )
	{
		if ( seen.World.IsValid() && seen.World.Scene == scene && seen.World.data is { } its && Time.Now >= seen.Time && Time.Now < seen.Time + 1 )
		{
			float apart = seen.Eye.Distance( at );
			if ( apart < 220 || apart < 1500 && its.Level.Area.Id == StationArea.Exterior && !its.Level.InAirlock( seen.Eye ) && !its.Level.InAirlock( at ) )
				return seen.World;
		}
		return AreaOf( scene, at );
	}

	/// <summary>The area that a place is in on a station that's been put on another map, or null when it's outside of all of them.</summary>
	internal static StationWorld Aboard( Scene scene, Vector3 at ) => AreaFor( scene, at ) is { data: { Placed: true } its } world && its.Level.Area.Id != StationArea.Exterior ? world : null;

	/// <summary>The one that's being looked at, if it's been that by now.</summary>
	internal static StationWorld Looking( Scene scene ) => seen.World.IsValid() && seen.World.Scene == scene && seen.World.data is not null && Time.Now < seen.Time + 1 ? seen.World : null;

	/// <summary>Whether the map itself is of the station.</summary>
	internal static bool IsMap( Scene scene ) => all.Any( x => x.Scene == scene && x.data is { Placed: false } );

	/// <summary>Whether a place on the map of the station is out in space, in none of its rooms, wherever anybody's looking.</summary>
	internal static bool InSpace( Scene scene, Vector3 at )
	{
		bool space = false;
		foreach ( var its in all.Where( x => x.Scene == scene && x.data is { Placed: false } ) )
		{
			if ( its.data.Level.Area.Id == StationArea.Exterior )
				space = true;
			else if ( its.data.Level.RoomOf( at ) >= 0 )
				return false;
		}
		return space;
	}

	/// <summary>Whether something is in this area, for whoever's looking.</summary>
	internal bool Has( Vector3 at ) => AreaFor( Scene, at + Vector3.Up * 20 ) == this;

	/// <summary>The area that's being looked at, which each of them asks for every frame.</summary>
	internal StationWorld Seen( Vector3 eye )
	{
		if ( seen.Time != Time.Now || seen.Eye != eye || !seen.World.IsValid() || seen.World.Scene != Scene )
		{
			// Their camera takes a moment to come along. Whoever's outside or in an airlock then is known to be
			bool left = Time.Now > brought.Time + 0.5f && (brought.At.Distance( eye ) > Settled || all.Any( x => x.Scene == Scene && x.data?.Level.InAirlock( eye ) == true )
				|| brought.World.IsValid() && brought.World.data?.Level.Area.Id == StationArea.Exterior);
			if ( left && brought.World.IsValid() )
				seen.World = brought.World;
			if ( left || !brought.World.IsValid() || brought.World.Scene != Scene || Time.Now < brought.Time )
				brought = default;
			seen = (Time.Now, eye, brought.World ?? Next( eye ));
		}
		return seen.World;
	}

	/// <summary>
	/// Draws the area's things, or doesn't when somebody is in another one. The engine keeps lists of all that stays the same, and has
	/// to make them again for even one thing that comes or goes. So nothing does while someone walks about, and leaving out what isn't
	/// in view is up to the graphics card.
	/// </summary>
	void Draw()
	{
		if ( drawn == shown )
			return;
		drawn = shown;
		drawnCount = 0;
		foreach ( var thing in things )
		{
			if ( thing.Drawn is not null )
				thing.Drawn.RenderingEnabled = shown;
			else if ( shown )
				thing.Drawn = Create( thing );
			drawnCount += shown ? thing.Places.Count : 0;
		}
		props.Show( shown );
	}

	/// <summary>
	/// What has never been drawn yet takes the engine up to two seconds to get ready, and is missing until then: whoever came into an area
	/// for the first time would find walls and floors there that can't be seen. So all of them are drawn once the map has loaded, only
	/// that cameras leave out what has this tag.
	/// </summary>
	const string Unready = "prey_unready";
	const float ReadyAfter = 3;
	bool readying;
	int readyFrames;
	TimeSince sinceReadying;

	/// <summary>
	/// There's no loading screen on a map that somebody's already on, and what's new costs the engine more than all the rest of a frame. So
	/// there's only a little of it in each there, and less when they've been taking long.
	/// </summary>
	int filled, share = 12;

	/// <summary>How long a frame takes here when it's quick, up to what's twenty a second.</summary>
	static float usual = 0.016f;

	/// <summary>Every frame in which nothing's being made.</summary>
	internal static void Watch() => usual = RealTime.Delta < usual ? RealTime.Delta : MathF.Min( usual * 1.01f, 0.05f );

	/// <summary>It would have holes in it if somebody saw it now.</summary>
	internal bool Readying => readying;

	internal bool Filling => readying && filled <= things.Count;

	void Fill()
	{
		// Somebody's waiting for the first one that they come to
		bool first = data.Level.Area.Id == "lobby";
		// Somebody may have thirty frames a second at the best of times, so it's slow only by what's usual for them
		float slow = MathF.Max( first ? 0.045f : 0.03f, usual * (first ? 1.7f : 1.4f) );
		share = RealTime.Delta > slow ? Math.Max( share / 2, first ? 16 : 8 ) : Math.Min( share + (first ? 6 : 2), first ? 120 : 60 );
		// However slow it is, it's to be over in a minute
		int now = Math.Max( share, Math.Min( (int)(RealTime.Delta * 600), 60 ) );
		for ( int i = 0; i < now && filled < things.Count; i++ )
		{
			var thing = things[filled++];
			if ( thing.Drawn is not null )
				continue;
			thing.Drawn = Create( thing );
			thing.Drawn.Tags.Add( Unready );
		}
		if ( filled < things.Count )
			return;
		filled++;
		props.Ready( Unready );
	}

	void GetReady()
	{
		if ( !here && Filling )
		{
			Fill();
			return;
		}
		if ( readyFrames++ == 0 )
			sinceReadying = 0;
		foreach ( var camera in Scene.GetAllComponents<CameraComponent>() )
		{
			if ( !camera.RenderExcludeTags.Has( Unready ) )
				camera.RenderExcludeTags.Add( Unready );
		}
		if ( !here && (sinceReadying < ReadyAfter || readyFrames < 40) )
			return;
		readying = false;
		foreach ( var thing in things )
			thing.Drawn?.Tags.Remove( Unready );
		props.IsReady( Unready );
		drawn = !shown;
	}

	SceneObject Create( Thing thing )
	{
		SceneObject its;
		if ( thing.Alone )
			its = new SceneObject( Scene.SceneWorld, thing.Model, thing.Places[0] );
		else
		{
			var many = new SceneModelInstances( Scene.SceneWorld, thing.Model );
			many.SetInstances( thing.Places.ToArray() );
			its = many;
		}
		its.Flags.CastShadows = true;
		its.Flags.IsStatic = true;
		return its;
	}

	/// <summary>Goes to where one of the area's doors leads, with everything solid there before they are.</summary>
	internal bool Arrive( GameObject who, StationDoor from )
	{
		// There may be more than one door between the same two, and some areas have two halves with a door from each to the other
		var door = Doors.Where( x => x != from && x.To == from.World.data.Level.Id ).MinBy( x => x.WorldPosition.Distance( from.WorldPosition ) );
		if ( door is null )
			return false;
		foreach ( var world in all.Where( x => x.Scene == Scene ) )
			world.LookFrom( this, door.WorldPosition + Vector3.Up * 40 );
		// What there is around it says which side to come out on
		Switch( true );
		MakeSolid( door.WorldPosition, 900, double.MaxValue );
		var (at, way) = door.Front();
		Bring( who, at, way );
		door.Sound( true );
		return true;
	}

	/// <summary>Puts somebody down somewhere in this area, once everything's solid there and to be seen.</summary>
	internal void Bring( GameObject who, Vector3 at, Rotation? way )
	{
		Switch( true );
		MakeSolid( at, 1500, double.MaxValue );
		foreach ( var world in all.Where( x => x.Scene == Scene ) )
			world.LookFrom( this, at + Vector3.Up * 40 );
		// Where they've been is in the way of where they are now
		ulong leads = data.Level.AirlockOf( at + Vector3.Up * 40 );
		foreach ( var world in all.Where( x => x.Scene == Scene && x != this && x.data is { Whole: true } its && its.Level.Id != leads ) )
			world.Loosen( at, 1500, double.MaxValue );
		if ( !shown && data.Whole && who.GetComponentInChildren<PlayerController>() is { IsProxy: false } )
			Darken();
		// Both at once, as the engine has to sort all of it anew for each
		foreach ( var world in all.Where( x => x.Scene == Scene && !x.readying && x.data is { Whole: true } ) )
		{
			world.shown = world == this;
			world.Draw();
		}
		shown = true;
		if ( !readying )
			Draw();
		who.WorldPosition = at;
		if ( who.GetComponentInChildren<PlayerController>() is { } player )
		{
			if ( way is { } turn )
				player.EyeAngles = turn.Angles();
			if ( player.Body.IsValid() )
				player.Body.Velocity = 0;
			if ( !player.IsProxy )
				brought = (at, this, Time.Now);
		}
		who.Transform.ClearInterpolation();
	}

	static (Scene Scene, int Frames, float Since) dark;

	/// <summary>The engine needs a frame or two for all that an area has, and until then there's only the sky. That's kept out of sight.</summary>
	void Darken()
	{
		dark = (Scene, 0, 0);
		ShowDark();
	}

	void ShowDark()
	{
		const int Whole = 4;
		const float Clears = 0.25f;
		if ( dark.Scene != Scene || Scene.Camera is not { } camera )
			return;
		dark.Frames++;
		if ( dark.Frames <= Whole )
			dark.Since = RealTime.Now;
		float left = 1 - (RealTime.Now - dark.Since) / Clears;
		if ( left <= 0 )
		{
			dark = default;
			return;
		}
		camera.Hud.DrawRect( new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( left ) );
	}

	/// <summary>Has nothing solid of another area in the rooms or the airlock that somebody's in.</summary>
	void LookFrom( StationWorld its, Vector3 eye )
	{
		if ( data?.Level.Blocks is null )
			return;
		int now = its is null || its == this ? 0 : its.data.Level.InAirlock( eye ) ? StationLevel.Airlocks : its.data.Level.Area.Bit;
		if ( now == indoors )
			return;
		indoors = now;
		foreach ( var (holder, reaches) in reaching )
		{
			if ( holder.IsValid() )
				holder.Enabled = (reaches & indoors) == 0;
		}
	}

	/// <summary>The area that has a number, if it's part of the same map.</summary>
	internal static StationWorld Find( Scene scene, ulong id ) => id == 0 ? null : all.FirstOrDefault( x => x.Scene == scene && x.data is { } its && its.Level.Id == id );

	void AddSolid( Dictionary<(int, int, int, int), Box> boxes, Model model, Transform world, int reaches = 0 )
	{
		if ( model.Physics is not { Parts.Count: > 0 } )
			return;
		var bounds = model.PhysicsBounds.Transform( world );
		var middle = bounds.Center;
		var key = ((int)MathF.Floor( middle.x / BoxSize ), (int)MathF.Floor( middle.y / BoxSize ), (int)MathF.Floor( middle.z / BoxSize ), reaches);
		if ( !boxes.TryGetValue( key, out var box ) || box.Parts.Count >= MostPerBox )
		{
			if ( box is not null )
				waiting.Add( box );
			boxes[key] = box = new Box { Bounds = bounds, Reaches = reaches };
		}
		box.Bounds = box.Bounds.AddBBox( bounds );
		box.Parts.Add( (model, world) );
	}

	/// <summary>A door is heard as it moves, not a moment later.</summary>
	async Task PrepareSounds()
	{
		if ( Application.IsHeadless || doors.Count == 0 )
			return;
		var names = doors.SelectMany( x => x.Heard ).Concat( StationSwitch.Heard ).Distinct().ToArray();
		if ( await data.Host.GetSounds() is { } shelf )
			await shelf.Prepare( names );
	}

	void AddDoor( Dictionary<(int, int, int, int), Box> boxes, StationLevel.Door door )
	{
		var source = door.Model.EndsWith( ".cdf", StringComparison.OrdinalIgnoreCase ) ? data.Host.Station.PrepareDoor( door.Model, door.Opens, door.Closes ) : null;
		if ( source is null && (door.To == 0 || !data.Whole && door.To != data.Level.Id) )
			return;
		var looks = source is null ? Array.Empty<Model>() : data.Host.Station.GetDoor( door.Model, door.Opens, source );
		for ( int i = 0; i < looks.Length; i++ )
		{
			if ( looks[i] is { } model && !source.Moves( source.Pieces[i].Bone ) )
				AddSolid( boxes, model, door.World.ToWorld( source.Opening[0][source.Pieces[i].Bone] ) );
		}
		var holder = new GameObject( GameObject, false, "Door" ) { WorldTransform = door.World };
		holder.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		holder.NetworkMode = NetworkMode.Never;
		// Those who find their way about go through it
		holder.Tags.Add( "nonav" );
		var its = holder.AddComponent<StationDoor>();
		(its.Source, its.Models, its.Reach, its.StartsOpen, its.To, its.World, its.Stays) = (source, looks, door.Reach, door.StartsOpen && door.To == 0, door.To, this, door.Stays);
		if ( titles.FirstOrDefault( x => door.Model.Contains( x.In, StringComparison.OrdinalIgnoreCase ) ).Title is { } title )
			its.Title = title;
		its.Sounds = door.Sounds;
		its.Walked = door.To == 0 && door.Model.Contains( "/door_standard_a", StringComparison.OrdinalIgnoreCase );
		holder.Enabled = true;
		doors.Add( its );
		if ( source is not null )
		{
			foreach ( var control in door.Controls )
				AddControl( its, control );
		}
	}

	/// <summary>What some doors are, by what's in the name of their model.</summary>
	static readonly (string In, string Title)[] titles =
	{
		("/access_panel", "Access panel"), ("/door_crate", "Cargo container"), ("/airlock", "Airlock"), ("/fencing", "Gate"), ("/bathroom_stall", "Stall"), ("/door_freezer", "Freezer"),
		("/containment_", "Containment shield"), ("/shuttle_bridge", "Bridge"), ("/blastdoor", "Blast door"), ("_hiddenkeypad", "Panel"),
	};

	readonly List<StationSwitch> switches = new();

	void AddControl( StationDoor door, StationLevel.Control control )
	{
		var around = data.Host.Station.Get( control.Look ) is { } model && model.Bounds.Size.Length > 1 ? model.Bounds : BBox.FromPositionAndSize( 0, 8 );
		int side = control.Side;
		if ( side == 0 )
		{
			// The button of a container opens both of its ends, and its far one from the inside
			float ahead = door.WorldTransform.PointToLocal( control.World.PointToWorld( around.Center ) ).x;
			side = (ahead < 0 ? -1 : 1) * (door.Title == "Cargo container" && MathF.Abs( ahead ) > 3.5f * Space.Metre ? -1 : 1);
		}
		if ( side > 0 )
			door.With ??= control.Title;
		else
			door.WithBehind ??= control.Title;

		var its = switches.FirstOrDefault( x => x.IsValid() && x.WorldPosition.Distance( control.World.Position ) < 1 );
		if ( its is null )
		{
			var holder = new GameObject( GameObject, false, "Door control" ) { WorldTransform = control.World };
			holder.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
			holder.NetworkMode = NetworkMode.Never;
			holder.Tags.Add( "nonav" );
			its = holder.AddComponent<StationSwitch>();
			// Its desk is part of a workstation as well as its screen
			(its.World, its.Title, its.Around) = (this, control.Title, control.Title == "Workstation" ? around.Grow( 10 ) : around);
			holder.Enabled = true;
			lifts.Add( holder );
			switches.Add( its );
		}
		its.Doors.Add( door );
		door.Controls.Add( (its, side > 0) );
	}

	/// <summary>The door that's at a place, out of all areas.</summary>
	internal static StationDoor DoorAt( Scene scene, Vector3 at ) => all.Where( x => x.Scene == scene ).Select( x => x.DoorNear( at ) ).FirstOrDefault( x => x is not null );

	StationDoor DoorNear( Vector3 at )
	{
		at = At.PointToWorld( at );
		return doors.Where( x => x.IsValid() && x.Source is not null && x.To == 0 ).MinBy( x => x.WorldPosition.DistanceSquared( at ) ) is { } door && door.WorldPosition.Distance( at ) < 4 ? door : null;
	}

	/// <summary>Where something would be on a station that has never been moved, which is the same for everybody.</summary>
	internal Vector3 Unmoved( Vector3 at ) => At.PointToLocal( at );
	internal Vector3 UnmovedWay( Vector3 way ) => At.Rotation.Inverse * way;
	internal Rotation Unturned( Rotation its ) => At.Rotation.Inverse * its;

	/// <summary>And where that is on this one.</summary>
	internal Vector3 Moved( Vector3 at ) => At.PointToWorld( at );
	internal Vector3 MovedWay( Vector3 way ) => At.Rotation * way;
	internal Rotation Turned( Rotation its ) => At.Rotation * its;

	internal ulong AreaId => data?.Level.Id ?? 0;
	internal static StationProps PropsOf( Scene scene, ulong area ) => Find( scene, area )?.props;

	/// <summary>Whoever plays on this machine has hit something, which may be one of the station's things.</summary>
	internal static void Strike( Scene scene, GameObject thing )
	{
		foreach ( var world in all )
		{
			if ( world.Scene == scene && world.props?.Strike( thing ) == true )
				return;
		}
	}

	void AddLift( StationLevel.Lift lift )
	{
		var holder = new GameObject( GameObject, false, "Lift" ) { WorldPosition = lift.Panel.Position, WorldRotation = lift.Panel.Rotation };
		holder.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		holder.NetworkMode = NetworkMode.Never;
		holder.Tags.Add( "nonav" );
		var its = holder.AddComponent<StationLift>();
		(its.Lift, its.World, its.Panel) = (lift, this, lift.Look is { } look && data.Host.Station.Get( look ) is { MeshCount: > 0 } model ? model.Bounds : new BBox( new Vector3( -5, -13, 0 ), new Vector3( 5, 13, 34 ) ));
		holder.Enabled = true;
		lifts.Add( holder );
	}

	protected override void OnDisabled()
	{
		all.Remove( this );
		foreach ( var thing in things.Select( x => x.Drawn ).Concat( lamps.Values ).Concat( probes.Values ) )
			thing?.Delete();
		everywhere?.Delete();
		sun?.Delete();
		(everywhere, sun) = (null, null);
		foreach ( var part in solid.Select( x => x.Holder ).Concat( lifts ).Concat( decals.Values ).Concat( doors.Where( x => x.IsValid() ).Select( x => x.GameObject ) ).Where( x => x.IsValid() ) )
			part.Destroy();
		props?.Clear();
		things.Clear();
		(drawn, drawnCount, shown) = (false, 0, false);
		(readying, readyFrames) = (false, 0);
		places.Clear();
		lamps.Clear();
		probes.Clear();
		waiting.Clear();
		solid.Clear();
		lifts.Clear();
		(settled, loosened) = (true, false);
		reaching.Clear();
		indoors = 0;
		decals.Clear();
		doors.Clear();
		switches.Clear();
		ForgetTiles();
		(data, chosenFor, sortedFor, looks) = (null, null, null, null);
		// None of it is to keep a scene that's over
		if ( all.Count == 0 )
			(tilesOf, seen, brought, left, told, entered) = (null, default, default, default, default, default);
	}

	/// <summary>Whether something at a place floats there, and which way a lift carries it.</summary>
	internal static bool Floats( Scene scene, Vector3 at, out Vector3 carry, out bool lift )
	{
		(carry, lift) = (default, false);
		bool found = false;
		if ( AreaFor( scene, at ) is { } world && !(world.data.Placed && world.data.Level.Area.Id == StationArea.Exterior) )
		{
			foreach ( var zone in world.data.Level.Floats )
			{
				if ( !zone.Box.Contains( zone.World.PointToLocal( at ) ) )
					continue;
				found = true;
				if ( zone.Carry == Vector3.Zero )
					continue;
				lift = true;
				// At its end it puts them out through its door
				var from = zone.World.PointToLocal( at );
				float end = MathF.Abs( Vector3.Dot( zone.Box.Extents, zone.Carry.Abs() ) ) - 45;
				float left = end - Vector3.Dot( from, zone.Carry );
				carry = zone.World.NormalToWorld( zone.Carry ) * Math.Clamp( left / 40, 0, 1 ) + zone.World.NormalToWorld( zone.Out ) * Math.Clamp( 1 - left / 40, 0, 1 );
				return true;
			}
			found |= !world.data.Placed && world.data.Level.Area.Id == StationArea.Exterior && world.data.Level.RoomOf( at ) < 0;
		}
		return found;
	}

	protected override void OnUpdate()
	{
		if ( data is null )
			return;
		if ( Application.IsHeadless || Scene.Camera is not { } camera )
		{
			// Nobody's looking here, but there are others to have it going for
			Settle( false, data.Level.Rooms.Count > 0 ? new Vector3( data.Level.Rooms[0].Outline.FirstOrDefault(), data.Level.Rooms[0].Low ) : Vector3.Zero );
			AskForOthers();
			if ( sinceDoors > 0.12f )
			{
				sinceDoors = 0;
				AskDoors();
			}
			return;
		}
		var eye = camera.WorldPosition;
		// There's only ever the one that they're in. Each has what's to be seen from its windows with it, as in the game
		var its = Seen( eye );
		bool here = its == this, exterior = data.Level.Area.Id == StationArea.Exterior;
		if ( here != this.here )
		{
			(this.here, chosenFor) = (here, null);
			foreach ( var door in doors )
				door.Show( here );
			// Those who go through walls see it come and go as it is
			if ( here && data.Whole && dark.Scene != Scene && Time.Now > 5 && !Passes() )
				dark = (Scene, 0, 0);
		}
		if ( here )
		{
			ShowDark();
			Tell();
		}
		if ( here && looks != data.Level.Area.Id )
		{
			looks = data.Level.Area.Id;
			foreach ( var sky in Scene.GetAllComponents<StationSky>() )
				sky.Hidden = data.Level.Area.Closed;
		}
		else if ( !here )
			looks = null;
		LookFrom( its, eye );
		if ( exterior && sun is not null && sun.RenderingEnabled != here )
			sun.RenderingEnabled = here;
		if ( here && sun is not null )
			sun.Rotation = Rotation.LookAt( -StationSky.Sun );
		shown = here;
		if ( readying )
			GetReady();
		if ( !readying )
			Draw();
		// Who's in an airlock may come on into its area, which has to be solid by then
		ulong leads = its?.data?.Level.AirlockOf( eye ) ?? 0;
		if ( data.Whole )
			Settle( here || leads == data.Level.Id, eye );
		AskForOthers();
		if ( sinceDoors > 0.12f )
		{
			sinceDoors = 0;
			AskDoors();
		}
		if ( waiting.Count > 0 )
		{
			// Every player's surroundings have to be solid for whoever has the game going, but only the area that they're in
			float within = exterior ? SolidInSpace : SolidWithin;
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !data.Whole || here && (!player.IsProxy || AreaOf( player ) == this) )
					MakeSolid( player.WorldPosition, within, FrameTime );
			}
			if ( here )
				MakeSolid( eye, within, FrameTime );
			else if ( leads == data.Level.Id )
				MakeSolid( eye, SolidInLock, FrameTime );
		}
		if ( here && !readying )
			props.Update( eye, waiting.Count == 0 ? float.MaxValue : waiting.Min( x => Apart( x.Bounds, eye ) ) - 60 );
		// What creatures there are outside float as well
		if ( here && sinceTiles > 0.1f && (!exterior || data.Level.RoomOf( eye ) >= 0) )
		{
			sinceTiles = 0;
			AskTile( eye, (exterior ? SolidInSpace : SolidWithin) * 0.8f, TilesWithin, TilesAlone );
		}
		if ( chosenFor is not { } last || last.Distance( eye ) > 48 || sinceChosen > 1 )
		{
			(chosenFor, sinceChosen) = (eye, 0);
			if ( !here )
			{
				foreach ( var light in lamps.Values.Concat( probes.Values ).Append( everywhere ) )
				{
					if ( light is { RenderingEnabled: true } )
						light.RenderingEnabled = false;
				}
				ChooseDecals( eye, false );
				return;
			}
			if ( everywhere is { RenderingEnabled: false } )
				everywhere.RenderingEnabled = true;
			Choose( eye );
		}
	}

	bool settled = true, loosened;
	TimeSince sinceLoose;

	/// <summary>
	/// Has the doors and lifts there or not, and nothing of the area solid once nobody's in it any more. The areas aren't quite apart in
	/// the game's files, and what isn't to be seen would be in the way all the same. Those who are still in there keep what's around them.
	/// </summary>
	void Settle( bool wanted, Vector3 eye )
	{
		// Creatures there are stopped by them as well, for whoever has the game going
		Switch( wanted || Networking.IsHost && Staying().Any( x => x.Reach > SolidAround ) );
		if ( wanted )
		{
			loosened = false;
			return;
		}
		if ( loosened && sinceLoose < 2 || solid.Count == 0 && waiting.Count == 0 )
			return;
		loosened = Loosen( eye, float.MaxValue, FrameTime );
		sinceLoose = 0;
		if ( !loosened )
			return;
		foreach ( var (at, reach) in Staying().OrderByDescending( x => x.Reach ).DistinctBy( x => PlaceOf( x.At, SolidAround ) ).Take( 12 ) )
			MakeSolid( at, reach, FrameTime );
	}

	TimeSince sinceOthers;

	/// <summary>
	/// Everyone's creatures are led by one machine, and whoever is at that may be somewhere else entirely. So it has what's around the
	/// other players solid as well, and somewhere to walk there.
	/// </summary>
	void AskForOthers()
	{
		if ( !Networking.IsHost || sinceOthers < 0.15f )
			return;
		sinceOthers = 0;
		foreach ( var (at, reach) in Staying().Where( x => x.Reach > SolidAround ).ToArray() )
		{
			MakeSolid( at, reach, FrameTime * 2 );
			if ( data.Level.Area.Id != StationArea.Exterior )
				AskTile( at + Vector3.Up * 40, SolidForOthers * 0.9f, TilesForOthers, TilesAlone );
		}
	}

	static (float Time, Scene Scene, (Vector3 At, float Reach, StationWorld World)[] All) left;

	/// <summary>Where there are creatures, things and other players in this area, and how far around them it has to be solid.</summary>
	IEnumerable<(Vector3 At, float Reach)> Staying()
	{
		// Only one of them has to do with more than their own
		float others = Networking.IsHost ? SolidForOthers : SolidAround;
		if ( left.Scene != Scene || Time.Now < left.Time || Time.Now > left.Time + 1 )
			left = (Time.Now, Scene, Scene.GetAll<Sandbox.Npcs.BaseNpc>().Where( x => !x.IsProxy ).Select( x => (x.WorldPosition, SolidAround) )
				.Concat( Scene.GetAll<Rigidbody>().Where( x => !x.IsProxy && !x.Tags.Has( StationProps.Tag ) && !x.GetComponent<PlayerController>().IsValid() ).Select( x => (x.WorldPosition, SolidAround) ) )
				.Select( x => (x.Item1, x.Item2, AreaFor( Scene, x.Item1 + Vector3.Up * 20 )) )
				.Concat( Scene.GetAllComponents<PlayerController>().Where( x => x.IsProxy ).Select( x => (x.WorldPosition, others, AreaOf( x )) ) ).ToArray());
		return left.All.Where( x => x.World == this ).Select( x => (x.At, x.Reach) );
	}

	static (float Time, double For) loosening;

	/// <summary>Has nothing solid any more around somewhere, other than for who's staying, and says whether there was time for all of it.</summary>
	bool Loosen( Vector3 around, float within, double time )
	{
		if ( solid.Count == 0 )
			return true;
		var staying = Staying().ToArray();
		if ( loosening.Time != Time.Now )
			loosening = (Time.Now, 0);
		var clock = System.Diagnostics.Stopwatch.StartNew();
		double before = time < double.MaxValue ? loosening.For : 0;
		bool all = true;
		var gone = new HashSet<GameObject>();
		// The nearest are in the way first
		foreach ( var (holder, box) in solid.Where( x => Apart( x.Box.Bounds, around ) < within && !staying.Any( y => Apart( x.Box.Bounds, y.At ) < y.Reach ) ).OrderBy( x => Apart( x.Box.Bounds, around ) ).ToArray() )
		{
			if ( before + clock.Elapsed.TotalMilliseconds > time )
			{
				all = false;
				break;
			}
			holder.Destroy();
			gone.Add( holder );
			waiting.Add( box );
		}
		loosening.For = before + clock.Elapsed.TotalMilliseconds;
		if ( gone.Count > 0 )
		{
			solid.RemoveAll( x => gone.Contains( x.Holder ) );
			reaching.RemoveAll( x => gone.Contains( x.Holder ) );
			sortedFor = null;
		}
		return all;
	}

	/// <summary>Has the lamps, reflections and decals on that matter the most from somewhere.</summary>
	void Choose( Vector3 eye )
	{
		int room = data.Level.RoomOf( eye );
		var around = room >= 0 ? data.Level.Around( room, 3 ) : null;
		ChooseLamps( eye, around );
		ChooseProbes( eye, around );
		ChooseDecals( eye, true );
	}

	readonly Dictionary<Sandbox.Npcs.BaseNpc, (Vector3 At, float Time)> walked = new();

	void AskDoors()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			Ask( player.WorldPosition, null );
			// Whoever gets out of the station somehow would fall forever
			if ( !player.IsProxy && here && player.WorldPosition.z < all.Where( x => x.Scene == Scene ).Min( x => x.lowest ) - 3000 && data.Spots.Count > 0 && data.Level.Area.Id != StationArea.Exterior )
				player.WorldPosition = data.Spots[0] + Vector3.Up * 10;
			if ( !player.GetComponent<StationFloat>().IsValid() )
				player.AddComponent<StationFloat>().Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
		}
		foreach ( var npc in Scene.GetAll<Sandbox.Npcs.BaseNpc>() )
		{
			var at = npc.WorldPosition;
			var way = npc.GetComponent<NavMeshAgent>() is { Enabled: true } agent ? agent.Velocity : Vector3.Zero;
			// One that's up against it already doesn't get on, and still wants to
			if ( way.Length < 12 && npc.GetComponent<NavMeshAgent>() is { Enabled: true, IsNavigating: true } stuck )
				way = stuck.WishVelocity;
			// Elsewhere than where it's run, there's only how it has moved since
			if ( way.Length < 12 && walked.TryGetValue( npc, out var last ) && last.Time < Time.Now && Time.Now - last.Time < 1 )
				way = (at - last.At) / (Time.Now - last.Time);
			// A player who is one can't press anything, and gets it open by going up to it
			if ( npc is Typhon { Pilot: { } pilot } )
				way = pilot.EyeAngles.Forward * 100;
			walked[npc] = (at, Time.Now);
			Ask( at, way );
		}
		foreach ( var gone in walked.Keys.Where( x => !x.IsValid() ).ToArray() )
			walked.Remove( gone );

		void Ask( Vector3 who, Vector3? way )
		{
			foreach ( var door in doors )
			{
				if ( door.WorldPosition.DistanceSquared( who ) > 400 * 400 )
					continue;
				if ( door.To != 0 )
					door.Fit();
				else if ( way is { } to )
					door.Push( who, to );
				else
					door.Hold( who );
			}
		}
	}

	/// <summary>
	/// Has the nearest part of the navigation mesh made that isn't yet, one at a time and once everything's solid around it. By itself
	/// one is as high as the station, and it takes everything in there: they're only as high here as somebody has got around in them.
	/// </summary>
	/// <param name="near">How far around there everything has to be solid by then.</param>
	void AskTile( Vector3 eye, float near, float reaches, float otherwise )
	{
		var mesh = Scene.NavMesh;
		// Nobody but the one who has the game going has any use for it
		if ( Networking.IsActive && !Networking.IsHost || !mesh.IsEnabled || !mesh.DeferGeneration && !data.Placed )
			return;
		asked = Time.Now;
		if ( making is { IsCompleted: false } || here && props.Settling || waiting.Any( x => Apart( x.Bounds, eye ) < near ) )
			return;
		if ( tilesOf != Scene )
		{
			tiles.Clear();
			tilesOf = Scene;
		}
		int mine = data.Level.Area.Bit;
		(int X, int Y, int Low, int High)? next = null;
		float least = float.MaxValue;
		bool alone = true;
		foreach ( var walker in Scene.GetAllComponents<NavMeshAgent>() )
		{
			if ( walker.WorldPosition.Distance( eye ) > near )
				continue;
			alone = false;
			Look( walker.WorldPosition, reaches );
		}
		Look( eye, alone ? otherwise : reaches );
		if ( next is not { } tile )
			return;
		// Whichever others somebody is in right now are still in it, as what's solid of those is there as well
		int areas = mine | (tiles.TryGetValue( (tile.X, tile.Y), out var old ) ? old.Areas & all.Where( x => x.Scene == Scene && x.data is not null && Time.Now - x.asked < 1 ).Aggregate( 0, ( x, y ) => x | y.data.Level.Area.Bit ) : 0);
		if ( areas != mine )
			(tile.Low, tile.High) = (Math.Min( tile.Low, old.Low ), Math.Max( tile.High, old.High ));
		tiles[(tile.X, tile.Y)] = (tile.Low, tile.High, areas);
		var middle = new Vector3( (tile.X + 0.5f) * TileSize, (tile.Y + 0.5f) * TileSize, eye.z );
		// The map below is in it too, and has bounds of its own
		if ( !data.Placed )
		{
			mesh.CustomBounds = true;
			mesh.Bounds = new BBox( new Vector3( -500000, -500000, (tile.Low - 0.5f) * TileStep ), new Vector3( 500000, 500000, (tile.High + 1.5f) * TileStep ) );
		}
		else if ( mesh.CustomBounds )
			mesh.Bounds = mesh.Bounds.AddPoint( mesh.Bounds.Center.WithZ( (tile.Low - 0.5f) * TileStep ) ).AddPoint( mesh.Bounds.Center.WithZ( (tile.High + 1.5f) * TileStep ) );
		making = mesh.GenerateTile( Scene.PhysicsWorld, middle );

		void Look( Vector3 from, float within )
		{
			int step = (int)MathF.Floor( from.z / TileStep );
			var (x0, x1) = ((int)MathF.Floor( (from.x - within) / TileSize ), (int)MathF.Floor( (from.x + within) / TileSize ));
			var (y0, y1) = ((int)MathF.Floor( (from.y - within) / TileSize ), (int)MathF.Floor( (from.y + within) / TileSize ));
			for ( int y = y0; y <= y1; y++ )
			{
				for ( int x = x0; x <= x1; x++ )
				{
					var closest = new Vector3( Math.Clamp( from.x, x * TileSize, (x + 1) * TileSize ), Math.Clamp( from.y, y * TileSize, (y + 1) * TileSize ), from.z );
					float apart = closest.Distance( from );
					if ( apart >= least || apart > within )
						continue;
					bool known = tiles.TryGetValue( (x, y), out var has ) && (has.Areas & mine) != 0;
					if ( known && has.Low <= step && step <= has.High )
						continue;
					(next, least) = ((x, y, known ? Math.Min( has.Low, step ) : step, known ? Math.Max( has.High, step ) : step), apart);
				}
			}
		}
	}

	/// <summary>Has the navigation mesh made anew around something that's come or gone, if it's been made there.</summary>
	internal void AskAgain( BBox around )
	{
		for ( int y = (int)MathF.Floor( around.Mins.y / TileSize ); y <= (int)MathF.Floor( around.Maxs.y / TileSize ); y++ )
		{
			for ( int x = (int)MathF.Floor( around.Mins.x / TileSize ); x <= (int)MathF.Floor( around.Maxs.x / TileSize ); x++ )
				tiles.Remove( (x, y) );
		}
	}

	/// <summary>What there was to walk on of it goes with it.</summary>
	void ForgetTiles()
	{
		if ( data is null || tilesOf != Scene )
			return;
		foreach ( var (at, its) in tiles.Where( x => (x.Value.Areas & data.Level.Area.Bit) != 0 ).ToArray() )
		{
			tiles.Remove( at );
			if ( data.Placed && Networking.IsHost && Scene.NavMesh is { IsEnabled: true } mesh && !Scene.IsDestroyed )
				mesh.RequestTileGeneration( new Vector3( (at.X + 0.5f) * TileSize, (at.Y + 0.5f) * TileSize, its.Low * TileStep ) );
		}
	}

	/// <summary>Gloo at a place is smashed, on this machine.</summary>
	internal static void Smash( Scene scene, Vector3 at, Vector3 along )
	{
		StationMemory.Note( scene, at, true, false );
		foreach ( var world in all )
		{
			if ( world.Scene == scene && world.props?.Smash( world.At.PointToWorld( at ), world.At.Rotation * along, world.data?.Host.Station.GetShards() ) == true )
				return;
		}
	}

	static (float Time, double For) spent;

	/// <summary>Turns its doors and lifts on or off.</summary>
	void Switch( bool on )
	{
		if ( on == settled )
			return;
		settled = on;
		foreach ( var its in doors.Select( x => x.GameObject ).Concat( lifts ) )
		{
			if ( its.IsValid() )
				its.Enabled = on;
		}
	}

	internal void MakeSolid( Vector3 around, float within, double time )
	{
		if ( waiting.Count == 0 )
			return;
		if ( sortedFor is not { } last || last.Distance( around ) > BoxSize / 4 )
		{
			// The nearest come last, where they're the quickest to take away
			waiting.Sort( ( a, b ) => Apart( b.Bounds, around ).CompareTo( Apart( a.Bounds, around ) ) );
			sortedFor = around;
		}
		var clock = System.Diagnostics.Stopwatch.StartNew();
		if ( spent.Time != Time.Now )
			spent = (Time.Now, 0);
		// All that's done in a frame has to do with the time that there is for it
		double before = time < double.MaxValue ? spent.For : 0;
		while ( waiting.Count > 0 && before + clock.Elapsed.TotalMilliseconds < time && Apart( waiting[^1].Bounds, around ) < within )
		{
			var box = waiting[^1];
			waiting.RemoveAt( waiting.Count - 1 );
			var holder = new GameObject( GameObject, false, "Solid" );
			holder.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
			holder.NetworkMode = NetworkMode.Never;
			var collider = holder.AddComponent<StationCollider>();
			collider.Parts = box.Parts;
			collider.Static = true;
			holder.Enabled = (box.Reaches & indoors) == 0;
			solid.Add( (holder, box) );
			if ( box.Reaches != 0 )
				reaching.Add( (holder, box.Reaches) );
		}
		spent.For = before + clock.Elapsed.TotalMilliseconds;
	}

	static float Apart( BBox box, Vector3 from ) => box.ClosestPoint( from ).Distance( from );

	/// <summary>Has those of some there that matter the most, and hides the others that had been.</summary>
	static List<int> Best( IEnumerable<(int Index, float Worth)> from, int most ) => from.OrderByDescending( x => x.Worth ).Take( most ).Select( x => x.Index ).ToList();

	void ChooseLamps( Vector3 eye, HashSet<int> around )
	{
		var level = data.Level;
		// What it lights up, as big as that looks from here
		float Worth( int index ) => level.Lamps[index].Radius / MathF.Max( level.Lamps[index].Position.Distance( eye ) - level.Lamps[index].Radius, 40 );
		IEnumerable<(int, float)> Wanted()
		{
			for ( int i = 0; i < level.Lamps.Count; i++ )
			{
				var lamp = level.Lamps[i];
				float apart = lamp.Position.Distance( eye );
				if ( around is not null && lamp.Room >= 0 && !around.Contains( lamp.Room ) && apart > lamp.Radius )
					continue;
				yield return (i, Worth( i ));
			}
		}

		var best = Best( Wanted(), MostLamps );
		var on = best.ToHashSet();
		foreach ( var (index, lamp) in lamps )
		{
			if ( lamp.RenderingEnabled && !on.Contains( index ) )
				lamp.RenderingEnabled = false;
		}
		// Another one's shadows cost a whole frame. Those that there are stay until there's one that matters a good deal more
		var casting = Best( best.Where( x => level.Lamps[x].Shadows ).Select( x => (x, Worth( x ) * (lamps.TryGetValue( x, out var its ) && its.RenderingEnabled && its.ShadowsEnabled ? ShadowsStay : 1)) ), MostShadows ).ToHashSet();
		foreach ( int index in best )
		{
			if ( !lamps.TryGetValue( index, out var lamp ) )
				lamps[index] = lamp = MakeLamp( level.Lamps[index] );
			if ( !lamp.RenderingEnabled )
				lamp.RenderingEnabled = true;
			bool casts = casting.Contains( index );
			if ( lamp.ShadowsEnabled != casts )
				lamp.ShadowsEnabled = casts;
		}
	}

	SceneLight MakeLamp( StationLevel.Lamp lamp )
	{
		// The game's fades as 1 / (1 + how far, in bulbs)², from what makes it as bright as it says a metre away. With a larger
		// bulb it's not as harsh close by, and the same as in the game a good way off
		float far = lamp.Radius / Space.Metre * 0.4f, large = MathF.Max( lamp.Bulb, far * 0.375f );
		float bulb = large * Space.Metre, near = (lamp.Bulb + 1) / (lamp.Bulb + far) * (large + far) / large;
		var color = lamp.Color * (near * near);
		SceneLight light;
		if ( lamp.Angle is > 0 and < 175 )
		{
			float cone = Math.Clamp( lamp.Angle * 0.5f, 5, 85 );
			light = new SceneSpotLight( Scene.SceneWorld, lamp.Position, color ) { ConeOuter = cone, ConeInner = cone * 0.35f, FallOff = 1 };
		}
		else
			light = new ScenePointLight( Scene.SceneWorld, lamp.Position, lamp.Radius, color );
		light.Transform = new Transform( lamp.Position, lamp.Turn );
		light.Radius = lamp.Radius;
		light.LinearAttenuation = 2 / bulb;
		// It's given for a distance of 100
		light.QuadraticAttenuation = 10000 / (bulb * bulb);
		light.RenderSpecular = !lamp.Ambient;
		light.ShadowsEnabled = false;
		return light;
	}

	void ChooseProbes( Vector3 eye, HashSet<int> around )
	{
		var level = data.Level;
		IEnumerable<(int, float)> Wanted()
		{
			for ( int i = 0; i < level.Probes.Count; i++ )
			{
				var probe = level.Probes[i];
				float apart = Apart( probe.Box, probe.World.PointToLocal( eye ) );
				if ( around is not null && probe.Room >= 0 && !around.Contains( probe.Room ) && apart > 0 )
					continue;
				yield return (i, probe.Box.Size.Length / MathF.Max( apart, 60 ));
			}
		}

		var on = Best( Wanted(), MostProbes ).ToHashSet();
		foreach ( var (index, probe) in probes )
			probe.RenderingEnabled = on.Contains( index );
		foreach ( int index in on )
		{
			var its = level.Probes[index];
			if ( probes.ContainsKey( index ) || data.Host.Probes.Get( its.Texture, ProbeSize ) is not { } texture )
				continue;
			probes[index] = new SceneCubemap( Scene.SceneWorld, texture, its.Box )
			{
				Transform = its.World,
				TintColor = its.Color,
				Priority = its.Order + Above,
				// Less than nothing has it fade inwards
				Feathering = -its.Edge,
			};
		}
	}

	void ChooseDecals( Vector3 eye, bool any )
	{
		var level = data.Level;
		IEnumerable<(int, float)> Wanted()
		{
			for ( int i = 0; i < level.Decals.Count; i++ )
			{
				float apart = level.Decals[i].World.Position.Distance( eye ), size = MathF.Max( level.Decals[i].Size.y, level.Decals[i].Size.z );
				if ( apart < MathF.Min( size * DecalReach, DecalFarthest ) + size )
					yield return (i, size / MathF.Max( apart, 30 ));
			}
		}

		var on = any ? Best( Wanted(), MostDecals ).ToHashSet() : new HashSet<int>();
		foreach ( var (index, decal) in decals )
		{
			if ( decal.IsValid() && decal.Enabled != on.Contains( index ) )
				decal.Enabled = !decal.Enabled;
		}
		foreach ( int index in on )
		{
			if ( !decals.ContainsKey( index ) )
				decals[index] = MakeDecal( level.Decals[index] );
		}
	}

	GameObject MakeDecal( StationLevel.Decal from )
	{
		var holder = new GameObject( GameObject, false, "Decal" ) { WorldTransform = from.World };
		holder.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		holder.NetworkMode = NetworkMode.Never;
		if ( data.Host.Station.Materials.GetDecal( from.Material ) is not { } look )
			return holder;
		var decal = holder.AddComponent<Decal>();
		decal.Decals = new List<DecalDefinition> { look };
		decal.Size = new Vector2( from.Size.y, from.Size.z );
		decal.Depth = from.Size.x;
		decal.Scale = 1f;
		decal.SortLayer = (uint)Math.Clamp( from.Order, 0, 1000 );
		// Otherwise what's painted on a floor runs up whatever stands on it, in streaks
		decal.AttenuationAngle = 1f;
		holder.Enabled = true;
		return holder;
	}
}

/// <summary>Everything solid in a small part of the station, as one.</summary>
[Hide]
public sealed class StationCollider : Collider
{
	internal List<(Model Model, Transform World)> Parts;

	protected override IEnumerable<PhysicsShape> CreatePhysicsShapes( PhysicsBody targetBody, Transform local )
	{
		if ( Parts is null )
			yield break;
		var self = WorldTransform;
		foreach ( var (model, world) in Parts )
		{
			var at = local.ToWorld( self.ToLocal( world ) );
			foreach ( var part in model.Physics.Parts )
			{
				var place = at.ToWorld( part.Transform );
				float scale = MathF.Max( MathF.Abs( place.Scale.x ), MathF.Max( MathF.Abs( place.Scale.y ), MathF.Abs( place.Scale.z ) ) );
				foreach ( var hull in part.Hulls )
					yield return targetBody.AddShape( hull, place, false );
				foreach ( var mesh in part.Meshes )
					yield return targetBody.AddShape( mesh, place, false, false );
				foreach ( var ball in part.Spheres )
					yield return targetBody.AddSphereShape( place.PointToWorld( ball.Sphere.Center ), ball.Sphere.Radius * scale, false );
				foreach ( var capsule in part.Capsules )
					yield return targetBody.AddCapsuleShape( place.PointToWorld( capsule.Capsule.CenterA ), place.PointToWorld( capsule.Capsule.CenterB ), capsule.Capsule.Radius * scale, false );
			}
		}
	}
}
