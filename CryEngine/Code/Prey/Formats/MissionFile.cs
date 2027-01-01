using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Prey.Formats;

using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;
using Matrix4x4 = System.Numerics.Matrix4x4;

/// <summary>What many of the things in the levels have in common, by name, such as the model of a kind of chair (libs/entityarchetypes).</summary>
internal sealed class Templates
{
	readonly Dictionary<string, CryXml> all = new( StringComparer.OrdinalIgnoreCase );

	public Templates( Func<string, byte[]> read, IEnumerable<string> paths )
	{
		foreach ( var path in paths.Where( x => x.StartsWith( "libs/entityarchetypes/", StringComparison.OrdinalIgnoreCase ) && x.EndsWith( ".xml", StringComparison.OrdinalIgnoreCase ) ) )
		{
			if ( read( path ) is not { } data )
				continue;
			var library = CryXml.Read( data );
			foreach ( var template in library.Children.Where( x => x.Tag == "EntityPrototype" ) )
				all[$"{library["Name"]}.{template["Name"]}"] = template;
		}
	}

	public int Count => all.Count;
	public CryXml Find( string name ) => name is null ? null : all.GetValueOrDefault( name );
}

/// <summary>What one of the game's levels has in it that isn't fixed in place: its mission file. Everything's in metres.</summary>
internal sealed class MissionFile
{
	/// <summary>What the game puts onto one of a thing's joints once it runs, such as what a screen shows.</summary>
	/// <param name="Material">What's on it while nobody uses it.</param>
	/// <param name="Shut">The same for a door that's locked.</param>
	/// <param name="Next">What's on this in turn.</param>
	public sealed record Fitting( string Model, string Joint, string Material, string Shut = null, Fitting Next = null );

	/// <summary>Stands for the material of a panel that has a lift's stops on it, which the game draws itself.</summary>
	public const string Choices = "#lift";

	/// <param name="Loose">It can be picked up and thrown about.</param>
	/// <param name="Solid">Whether it's in anyone's way. Rugs and what's folded flat aren't.</param>
	public readonly record struct Thing( string Kind, string Name, string Model, string Material, string Layer, Matrix4x4 World, bool Loose, float Mass, string Carrier, bool Solid, Fitting Fitted );

	/// <param name="Angle">How wide a beam it has, in degrees, or 0 when it shines all around.</param>
	public readonly record struct Lamp( string Layer, Vector3 Position, Quaternion Turn, Vector3 Color, float Strength, float Radius, float Angle, bool Shadows, bool Ambient, float Bulb, string Carrier );

	/// <param name="To">The number of the level it leads to, for one that leads out of this one.</param>
	/// <param name="Stays">How long it's open for once somebody has opened it, in seconds, or less than nothing when that's until it's shut.</param>
	/// <param name="Panels">What's on the wall beside it to open it with.</param>
	public readonly record struct Door( string Name, string Template, string Model, string Layer, Vector3 Position, Quaternion Turn, string Opens, string Closes, float Length, float Width, float Height, bool StartsOpen, ulong To, Fitting Fitted, float Stays, Panel[] Panels )
	{
		/// <summary>What opens it from elsewhere in the room, as the level's scripts have it.</summary>
		public Wire[] Wires { get; init; }
		public Heard Sounds { get; init; }
	}

	/// <summary>What a door sounds like, by the game's names for that. Null where it makes none.</summary>
	public sealed record Heard( string Open, string Close, string Locked );

	/// <summary>A keypad, a card reader or a button that a door comes with.</summary>
	/// <param name="Inside">Which side of the door it's on.</param>
	/// <param name="Offset">How far from its joint, along the door's own axes.</param>
	public sealed record Panel( string Title, bool Inside, Fitting Fitted, Vector3 Offset );

	/// <summary>A thing of its own that opens a door: a button, a terminal.</summary>
	public sealed record Wire( string Title, string Model, string Layer, Matrix4x4 World );

	/// <summary>What a place looks like all around, for what's shiny there.</summary>
	/// <param name="Order">The higher ones are used first where some overlap.</param>
	/// <param name="Edge">How much of it, from its sides inwards, it fades out over.</param>
	public readonly record struct Probe( string Layer, Vector3 Position, Quaternion Turn, Vector3 Size, string Texture, float Strength, Vector3 Color, int Order, float Edge );

	/// <summary>A place without gravity, or a lift that carries whoever is in it along.</summary>
	/// <param name="Least">Its box, seen from where it is.</param>
	/// <param name="Carry">Which way a lift goes, or nothing.</param>
	public readonly record struct Float( string Layer, Matrix4x4 World, Vector3 Least, Vector3 Most, Vector3 Carry, Vector3 Out = default );

	public readonly record struct Start( string Name, string Layer, Vector3 Position, Quaternion Turn );

	/// <summary>A lift that goes between places. What it's made of has its number as the carrier.</summary>
	public readonly record struct Lift( string Id, string Layer, Vector3 Position, Vector3 Panel, Quaternion PanelTurn, (string Name, Vector3 At)[] Stops );

	public List<Thing> Things { get; } = new();
	public List<Lamp> Lamps { get; } = new();
	public List<Door> Doors { get; } = new();
	public List<Probe> Probes { get; } = new();
	public List<Start> Starts { get; } = new();
	public List<Float> Floats { get; } = new();
	public List<Lift> Lifts { get; } = new();

	/// <summary>The number that doors to this level go by.</summary>
	public ulong Id { get; private set; }

	/// <summary>Where a thing's model is named, by what kind of thing it is.</summary>
	static readonly string[] modelNames = { "object_Model", "model_DefaultTurretModel", "object_PickupModel", "object_GeometryTP", "object_MultiGeometryTP" };

	/// <summary>Those that show nothing until something happens, or that are here in another way.</summary>
	static readonly HashSet<string> unseen = new( StringComparer.OrdinalIgnoreCase )
	{
		"ArkSurfaceHazard", "ArkNpcSpawner", "ArkCinematicCharacter", "ArkMarker", "ArkTurret", "ArkNpcSpawnCystoidNest", "ArkNpcSpawnCystoid", "ArkApexTentacleSpawner",
		"ArkRoomVolume", "ArkRoomPortal", "ArkBasicEntity", "ArkLurkPoint", "ArkMetricCamera", "ArkNpcSpawnGroup", "ParticleEffect",
		// What a cargo lift feels with whether somebody's in its way
		"ArkElevatorCollisionDetector",
	};

	/// <summary>Things that lie about.</summary>
	static readonly HashSet<string> loose = new( StringComparer.OrdinalIgnoreCase )
	{
		"RigidBodyEx", "ArkBreakable", "ArkScalableBreakable", "ArkExplosiveTank", "ArkRecyclerJunk", "ArkFood", "ArkAlcohol",
	};

	/// <summary>The layers that the level's own scripts take away as it starts.</summary>
	public HashSet<string> Away { get; } = new( StringComparer.OrdinalIgnoreCase );

	public static MissionFile Read( byte[] data, Templates templates )
	{
		var mission = new MissionFile();
		var root = CryXml.Read( data );
		if ( root.Child( "ArkLevelProperties" )?.Child( "Group" )?["Location"] is { } id && ulong.TryParse( id, out ulong number ) )
			mission.Id = number;

		var entities = (root.Child( "Objects" ) ?? root).Children.Where( x => x["EntityClass"] is not null ).ToList();
		var byId = new Dictionary<string, CryXml>();
		foreach ( var entity in entities )
		{
			if ( entity["EntityId"] is { } its )
				byId[its] = entity;
		}
		var gone = mission.Begin( entities );
		var wired = Wired( entities );
		foreach ( var entity in entities )
		{
			// Or it's part of a scene that only one of the large screens shows
			if ( entity["HiddenInGame"] == "1" || OnlyOnScreen( entity ) || IsGone( entity, byId, gone ) )
				continue;
			// A lift's cabins in one spot of its shaft are only there for something that happens
			var root2 = Root( entity, byId );
			if ( root2["EntityClass"] == "GeomEntity" && root2["Geometry"] is { } its && its.EndsWith( "/lift_a.cgf", StringComparison.OrdinalIgnoreCase ) )
				continue;
			mission.Add( entity, templates, Place( entity, byId, 0 ), root2["EntityClass"] == "ArkElevator" ? root2["EntityId"] : null );
			if ( entity["EntityClass"] == "ArkElevator" )
				mission.AddLift( entity, entities, byId );
			if ( entity["EntityClass"] == "ArkDoor" && entity["EntityGuid"] is { } door && wired.Contains( door.TrimStart( '0' ) ) && mission.Doors.Count > 0 && mission.Doors[^1].Name == entity["Name"] )
			{
				var wires = wired[door.TrimStart( '0' )].Where( x => x["HiddenInGame"] != "1" && !IsGone( x, byId, gone ) ).Select( x =>
				{
					var its = templates.Find( x["Archetype"] )?.Child( "Properties" );
					var model = x.Child( "Properties" )?["object_Model"] ?? its?["object_Model"];
					return string.IsNullOrEmpty( model ) ? null : new Wire( controls[x["EntityClass"]], model.Replace( '\\', '/' ), x["Layer"] ?? "", Place( x, byId, 0 ) );
				} ).Where( x => x is not null && ((x.World.Translation - mission.Doors[^1].Position).Length() < Wiring
					|| mission.Doors[^1].Model.Contains( "/shuttle_bridge", StringComparison.OrdinalIgnoreCase )) ).ToArray();
				mission.Doors[^1] = mission.Doors[^1] with { Wires = wires };
			}
		}
		return mission;
	}

	/// <summary>
	/// What the level's own scripts hide as soon as it starts, by number: what comes in its place later, like a door that's sealed or a
	/// catwalk that's broken by then, and what only is there for a scene. They're followed from the start as far as that's certain.
	/// </summary>
	HashSet<string> Begin( List<CryXml> entities )
	{
		// The last one that has to do with something is how it stays
		var things = new Dictionary<string, (float Time, bool Hides)>( StringComparer.OrdinalIgnoreCase );
		var layers = new Dictionary<string, (float Time, bool Hides)>( StringComparer.OrdinalIgnoreCase );
		static void Set( Dictionary<string, (float Time, bool Hides)> all, string which, float time, string port )
		{
			bool hides = port is "Hide" or "Unload" or "Remove", shows = port is "Show" or "UnHide" or "Unhide" or "Load";
			if ( (hides || shows) && which is { Length: > 0 } && !(all.TryGetValue( which, out var known ) && known.Time > time) )
				all[which] = (time, hides);
		}
		static string Plain( string value ) => value is null or "" or "false" ? "0" : value == "true" ? "1" : value;

		foreach ( var entity in entities )
		{
			if ( entity.Child( "FlowGraph" ) is not { } graph || graph["enabled"] == "0" )
				continue;
			var nodes = new Dictionary<string, CryXml>();
			foreach ( var node in graph.Child( "Nodes" )?.Children ?? new() )
				nodes[node["Id"] ?? ""] = node;
			var wires = (graph.Child( "Edges" )?.Children ?? new()).Where( x => x["enabled"] != "0" ).ToLookup( x => (x["nodeOut"], x["portOut"]?.ToLowerInvariant()) );
			var next = new Queue<(string Node, string Port, float Time)>( nodes.Where( x => x.Value["Class"] == "Game:Start" ).Select( x => (x.Key, "output", 0f) ) );
			var been = new HashSet<(string, string)>();
			while ( next.TryDequeue( out var from ) )
			{
				foreach ( var wire in wires[(from.Node, from.Port)] )
				{
					var (to, port) = (wire["nodeIn"], wire["portIn"]);
					if ( to is null || !nodes.TryGetValue( to, out var node ) || !been.Add( (to, port) ) )
						continue;
					var inputs = node.Child( "Inputs" );
					switch ( node["Class"] )
					{
						case "Time:FrameDelay" when port == "in":
							next.Enqueue( (to, "out", from.Time + 0.02f) );
							break;
						case "Time:Delay" when port == "in":
							next.Enqueue( (to, "out", from.Time + (inputs?.Number( "delay", 1 ) ?? 1)) );
							break;
						case "Logic:Any":
						case "Logic:Once":
						case "Logic:Gate" when port == "In" && (inputs?["SetClosed"]) != "1":
							next.Enqueue( (to, "out", from.Time) );
							break;
						case "Mission:GameTokenCheck":
							bool so = Plain( story.GetValueOrDefault( inputs?["gametokenid_Token"] ?? "" ) ) == Plain( inputs?["CheckValue"] );
							next.Enqueue( (to, so ? "true" : "false", from.Time) );
							break;
						case "Engine:LayerSwitch":
							Set( layers, inputs?["Layer"], from.Time, port );
							next.Enqueue( (to, port switch { "Load" => "loaded", "Unload" => "unloaded", "Hide" => "hidden", _ => "unhidden" }, from.Time) );
							break;
						case "Ark:EntityControl":
						// A thing in the graph itself, which has more than this to turn on and off
						case { } kind when kind.StartsWith( "entity:", StringComparison.Ordinal ) && port.EndsWith( "Hide", StringComparison.OrdinalIgnoreCase ):
							Set( things, node["EntityGUID_64"]?.TrimStart( '0' ), from.Time, port );
							break;
					}
				}
			}
		}
		// Those that only aren't loaded until somebody comes near are there all the same
		Away.UnionWith( layers.Where( x => x.Value.Hides && !x.Key.EndsWith( "_Unload", StringComparison.OrdinalIgnoreCase ) ).Select( x => x.Key ) );
		var gone = things.Where( x => x.Value.Hides ).Select( x => x.Key ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		gone.UnionWith( Spare( entities ) );
		return gone;
	}

	/// <summary>
	/// The panels beside a lift that take the place of its own while it's out of order, by number. A script swaps them between two marks,
	/// the one on the wall and one below the floor. Until it has, they stand about in front of the lift, at neither of the two.
	/// </summary>
	static IEnumerable<string> Spare( List<CryXml> entities )
	{
		var byGuid = new Dictionary<string, CryXml>();
		foreach ( var entity in entities )
		{
			if ( entity["EntityGuid"] is { } its )
				byGuid[its.TrimStart( '0' )] = entity;
		}
		var marks = new List<(string Which, Vector3 Mark)>();
		foreach ( var entity in entities )
		{
			if ( entity.Child( "FlowGraph" ) is not { } graph || graph["enabled"] == "0" )
				continue;
			var nodes = new Dictionary<string, CryXml>();
			foreach ( var node in graph.Child( "Nodes" )?.Children ?? new() )
				nodes[node["Id"] ?? ""] = node;
			foreach ( var wire in (graph.Child( "Edges" )?.Children ?? new()).Where( x => x["enabled"] != "0" && x["portIn"] == "Position" ) )
			{
				if ( nodes.TryGetValue( wire["nodeIn"] ?? "", out var moves ) && moves["Class"] == "Entity:BeamEntity" && moves["EntityGUID_64"]?.TrimStart( '0' ) is { } which
					&& byGuid.TryGetValue( which, out var its ) && its["EntityClass"] == "ArkKiosk"
					&& nodes.TryGetValue( wire["nodeOut"] ?? "", out var to ) && to["Class"] == "Entity:EntityPos" && byGuid.TryGetValue( to["EntityGUID_64"]?.TrimStart( '0' ) ?? "", out var mark ) )
					marks.Add( (which, Vector( mark["Pos"], Vector3.Zero )) );
			}
		}
		return marks.GroupBy( x => x.Which ).Where( x => x.All( y => (y.Mark - Vector( byGuid[x.Key]["Pos"], Vector3.Zero )).Length() > 0.05f ) ).Select( x => x.Key );
	}

	/// <summary>How far from a door what opens it can be, in metres. Whoever stands at the door wouldn't find it any further away.
	/// The bridge to the shuttle is worked from the room that looks down on it.</summary>
	const float Wiring = 8;

	/// <summary>What somebody can work a door with.</summary>
	static readonly Dictionary<string, string> controls = new( StringComparer.OrdinalIgnoreCase )
	{
		["ArkInteractiveObject"] = "Button", ["ArkKeypad"] = "Keypad", ["ArkKeycardReader"] = "Card reader", ["ArkWorkstationScreen"] = "Terminal", ["ArkSecurityStationScreen"] = "Security terminal",
		["ArkKiosk"] = "Terminal", ["ArkGenericElevatorKiosk"] = "Terminal",
	};

	/// <summary>What opens which door through the level's own scripts, by the number of the door.</summary>
	static ILookup<string, CryXml> Wired( List<CryXml> entities )
	{
		var byGuid = new Dictionary<string, CryXml>();
		foreach ( var entity in entities )
		{
			if ( entity["EntityGuid"] is { } its && controls.ContainsKey( entity["EntityClass"] ) )
				byGuid[its.TrimStart( '0' )] = entity;
		}
		var found = new HashSet<(string Door, CryXml With)>();
		foreach ( var entity in entities )
		{
			if ( entity.Child( "FlowGraph" ) is not { } graph || graph["enabled"] == "0" )
				continue;
			var nodes = new Dictionary<string, CryXml>();
			foreach ( var node in graph.Child( "Nodes" )?.Children ?? new() )
				nodes[node["Id"] ?? ""] = node;
			var wires = (graph.Child( "Edges" )?.Children ?? new()).Where( x => x["enabled"] != "0" ).ToLookup( x => x["nodeOut"] );
			foreach ( var (id, node) in nodes )
			{
				if ( node["Class"]?.StartsWith( "entity:", StringComparison.Ordinal ) != true || !byGuid.TryGetValue( node["EntityGUID_64"]?.TrimStart( '0' ) ?? "", out var with ) )
					continue;
				var next = new Queue<(string Node, int Far)>();
				next.Enqueue( (id, 0) );
				var been = new HashSet<string> { id };
				while ( next.TryDequeue( out var from ) )
				{
					foreach ( var wire in wires[from.Node] )
					{
						if ( wire["nodeIn"] is not { } to || !nodes.TryGetValue( to, out var then ) )
							continue;
						if ( then["Class"] == "entity:ArkDoor" )
						{
							if ( wire["portIn"] is "Open" or "Unlock" or "PowerOn" && then["EntityGUID_64"]?.TrimStart( '0' ) is { } door )
								found.Add( (door, with) );
						}
						else if ( from.Far < 5 && then["Class"]?.StartsWith( "entity:", StringComparison.Ordinal ) != true && been.Add( to ) )
							next.Enqueue( (to, from.Far + 1) );
					}
				}
			}
		}
		return found.ToLookup( x => x.Door, x => x.With );
	}

	/// <summary>The keypads, card readers and buttons that are beside a door on either side.</summary>
	static Panel[] PanelsOf( CryXml own, CryXml common, CryXml changes, Templates templates )
	{
		string Property( string name ) => own?[name] ?? common?[name];
		var bones = (own?.Child( "KeypadBoneNames" ) ?? common?.Child( "KeypadBoneNames" ))?.Child( changes?["bKeypadsOnLeftSide"] == "0" ? "right" : "left" );
		if ( bones is null )
			return Array.Empty<Panel>();
		var panels = new List<Panel>();
		void Add( string title, string template, bool inside, Vector3 offset )
		{
			if ( templates.Find( Property( template ) )?.Child( "Properties" ) is not { } its || its["object_Model"] is not { Length: > 0 } model || bones[inside ? "inside" : "outside"] is not { Length: > 0 } joint )
				return;
			var screen = ScreenOf( its, null );
			// One that's not locked to begin with says so
			if ( screen is not null && changes["bStartsLocked"] != "1" && its.Child( "Materials" )?["material_UnlockedMaterial"] is { Length: > 0 } unlocked )
				screen = screen with { Material = unlocked.Replace( '\\', '/' ) };
			panels.Add( new Panel( title, inside, new Fitting( model.Replace( '\\', '/' ), joint, null, null, screen ), offset ) );
		}
		int keypads = (int)(changes?.Number( "nKeypads", 0 ) ?? 0);
		bool cards = changes?["bUseKeycardReaders"] == "1";
		for ( int i = 0; i < Math.Min( keypads, 2 ); i++ )
			Add( cards ? "Card reader" : "Keypad", cards ? "archetype_KeycardReader" : "archetype_Keypad", i == 1, default );
		if ( keypads < 2 && changes?["bUseFreeExitButton"] == "1" )
			Add( "Button", "archetype_FreeExitButton", true, Vector( changes["vector_FreeExitOffset"], Vector3.Zero ) );
		return panels.ToArray();
	}

	/// <summary>
	/// Whether only one of the large screens or false windows shows it. Skylights are such windows too, but without the panes behind
	/// them the room would be open at the top, so those stay.
	/// </summary>
	static bool OnlyOnScreen( CryXml entity )
	{
		string model = (entity["Geometry"] ?? "").Split( '/' )[^1];
		return entity["SceneMask"] == "2" && !model.StartsWith( "ceiling_", StringComparison.OrdinalIgnoreCase ) && !model.StartsWith( "skylight_", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>Whether it's hidden, or what it's part of is.</summary>
	static bool IsGone( CryXml entity, Dictionary<string, CryXml> byId, HashSet<string> gone )
	{
		for ( int i = 0; i < 8; i++ )
		{
			if ( entity["EntityGuid"] is { } its && gone.Contains( its.TrimStart( '0' ) ) )
				return true;
			if ( entity["ParentId"] is not { } parent || !byId.TryGetValue( parent, out entity ) )
				return false;
		}
		return false;
	}

	/// <summary>What a thing is part of in the end, or itself.</summary>
	static CryXml Root( CryXml entity, Dictionary<string, CryXml> byId )
	{
		for ( int i = 0; i < 8 && entity["ParentId"] is { } parent && byId.TryGetValue( parent, out var above ); i++ )
			entity = above;
		return entity;
	}

	void AddLift( CryXml entity, List<CryXml> entities, Dictionary<string, CryXml> byId )
	{
		var id = entity["EntityId"];
		// One that nobody can work isn't for riding
		var panel = entities.FirstOrDefault( x => x["ParentId"] == id && x["Name"] is { } name && (name.Contains( "ElevatorKiosk", StringComparison.OrdinalIgnoreCase ) || name.Contains( "LiftControl", StringComparison.OrdinalIgnoreCase )) );
		if ( panel is null )
			return;
		var stops = new List<(string, Vector3)>();
		foreach ( var link in entity.Child( "EntityLinks" )?.Children ?? new() )
		{
			// At one of them there's nothing but an ambush
			if ( link["Name"] is { } name && !name.Contains( "Ambush", StringComparison.OrdinalIgnoreCase ) && link["TargetId"] is { } target && byId.TryGetValue( target, out var stop ) )
				stops.Add( (name, Place( stop, byId, 0 ).Translation) );
		}
		Matrix4x4.Decompose( Place( panel, byId, 0 ), out _, out var turn, out var at );
		if ( stops.Count > 1 )
			Lifts.Add( new Lift( id, entity["Layer"] ?? "", Place( entity, byId, 0 ).Translation, at, turn, stops.ToArray() ) );
	}

	static Matrix4x4 Place( CryXml entity, Dictionary<string, CryXml> byId, int depth )
	{
		var place = Matrix4x4.CreateScale( Vector( entity["Scale"], Vector3.One ) ) * Matrix4x4.CreateFromQuaternion( Turn( entity["Rotate"] ) ) * Matrix4x4.CreateTranslation( Vector( entity["Pos"], Vector3.Zero ) );
		return depth < 8 && entity["ParentId"] is { } parent && byId.TryGetValue( parent, out var above ) ? place * Place( above, byId, depth + 1 ) : place;
	}

	void Add( CryXml entity, Templates templates, Matrix4x4 world, string carrier )
	{
		var template = templates.Find( entity["Archetype"] );
		var kind = entity["EntityClass"];
		var layer = entity["Layer"] ?? "";
		// What it has itself comes before what all of its kind have
		var own = entity.Child( "Properties" );
		var common = template?.Child( "Properties" );
		var changes = entity.Child( "Properties2" );
		string Property( string name ) => own?[name] ?? common?[name];

		Matrix4x4.Decompose( world, out _, out var turn, out var position );
		switch ( kind )
		{
			case "SpawnPoint":
				Starts.Add( new Start( entity["Name"], layer, position, turn ) );
				return;

			case "EnvironmentLight":
				if ( own is null || own["bActive"] == "0" || own.Child( "OptionsAdvanced" )?["texture_deferred_cubemap"] is not { Length: > 0 } texture )
					return;
				var tint = own.Child( "Color" );
				Probes.Add( new Probe( layer, position, turn, new Vector3( own.Number( "BoxSizeX", 1 ), own.Number( "BoxSizeY", 1 ), own.Number( "BoxSizeZ", 1 ) ), texture.Replace( '\\', '/' ),
					tint?.Number( "fDiffuseMultiplier", 1 ) ?? 1, Vector( tint?["clrDiffuse"], Vector3.One ),
					(int)(own.Child( "Options" )?.Number( "SortPriority", 0 ) ?? 0), own.Child( "Options" )?.Number( "fAttenuationFalloffMax", 0.3f ) ?? 0.3f ) );
				return;

			case "GravityBox":
				if ( own is null || own["bActive"] == "0" )
					return;
				Floats.Add( new Float( layer, world, Axes( own.Child( "BoxMin" ) ), Axes( own.Child( "BoxMax" ) ), default ) );
				return;

			case "GravityCylinder":
				if ( own is null || own["bActive"] == "0" )
					return;
				float wide = own.Number( "Radius", 1 ), tall = own.Number( "Height", 1 );
				Floats.Add( new Float( layer, world, new Vector3( -wide, -wide, -tall ), new Vector3( wide, wide, tall ), default ) );
				return;

			// Those that the story has off until somebody mends them work here all the same
			case "ArkGravShaft":
				if ( (changes?.Child( "GravShaft" ) ?? common?.Child( "GravShaft" )) is not { } shaft )
					return;
				var half = new Vector3( shaft.Number( "DimX", 3 ), shaft.Number( "DimY", 3 ), shaft.Number( "DimZ", 10 ) ) / 2;
				Floats.Add( new Float( layer, world, -half, half, Axes( shaft.Child( "vTravelDirection" ) ) * (shaft["bReverseDirection"] == "1" ? -1 : 1), Axes( shaft.Child( "vExitDirection" ) ) ) );
				return;

			case "ArkDoor":
			case "ArkLevelTransitionDoor":
				if ( Property( "object_Model" ) is not { Length: > 0 } door )
					return;
				var moves = own?.Child( "Animation" ) ?? common?.Child( "Animation" );
				ulong.TryParse( changes?["location_Destination"], out ulong to );
				float Size( string name, float otherwise ) => float.TryParse( Property( name ), NumberStyles.Float, CultureInfo.InvariantCulture, out float size ) && size > 0 ? size : otherwise;
				Doors.Add( new Door( entity["Name"], entity["Archetype"], door.Replace( '\\', '/' ), layer, position, turn, moves?["anim_Open"], moves?["anim_Close"],
					Size( "triggerLength", 5 ), Size( "triggerWidth", 3 ), Size( "triggerHeight", 3 ), changes?["bStartsOpen"] == "1", to, ScreenOf( own, common ),
					float.TryParse( Property( "openTimer" ), NumberStyles.Float, CultureInfo.InvariantCulture, out float stays ) ? stays : -1, PanelsOf( own, common, changes, templates ) )
				{
					Sounds = new Heard( Sound( "Open" ), Sound( "Close" ), Sound( "Locked" ) ),
				} );
				string Sound( string name ) => (own?.Child( "Sound" )?[$"audioTrigger_{name}"] ?? common?.Child( "Sound" )?[$"audioTrigger_{name}"]) is { Length: > 0 } sound ? sound : null;
				return;
		}

		if ( kind == "ArkLight" )
			AddLamps( layer, world, own, common, changes, carrier );
		if ( unseen.Contains( kind ) )
			return;

		string model = entity["Geometry"];
		foreach ( var name in modelNames )
			model ??= Property( name ) is { Length: > 0 } named ? named : null;
		model ??= (own?.Child( "Model" ) ?? common?.Child( "Model" ))?["object_Model"];
		if ( model is null or "" || model.Contains( "Volume_Blocking", StringComparison.OrdinalIgnoreCase ) )
			return;
		var physics = own?.Child( "Physics" ) ?? common?.Child( "Physics" );
		bool falls = loose.Contains( kind ) && physics?["bPhysicalize"] != "0" && physics?["bRigidBody"] != "0";
		var cover = entity["Material"] is { Length: > 0 } its ? its : (own?.Child( "Model" ) ?? common?.Child( "Model" ))?["material_Material"];
		// Those that make different kinds of operators are painted differently
		if ( cover is null && kind == "ArkOperatorDispenser" && template?["Name"] is { } dispenser )
			cover = $"{model.Substring( 0, model.LastIndexOfAny( new[] { '/', '\\' } ) + 1 )}OperatorDispensor_A{dispenser.Substring( dispenser.LastIndexOf( '_' ) )}";
		var fitted = ScreenOf( own, common );
		if ( fitted is null && Property( "archetype_KeypadArchetype" ) is { Length: > 0 } lockedBy && Property( "KeypadBoneName" ) is { Length: > 0 } lockedAt
			&& templates.Find( lockedBy )?.Child( "Properties" ) is { } keypad && (keypad["object_Model"] ?? keypad.Child( "Model" )?["object_Model"]) is { Length: > 0 } keys )
			fitted = new Fitting( keys.Replace( '\\', '/' ), lockedAt, null, null, ScreenOf( keypad, null ) );
		Things.Add( new Thing( kind, entity["Name"], model.Replace( '\\', '/' ), cover is { Length: > 0 } ? cover.Replace( '\\', '/' ) : null, layer, world, falls, physics?.Number( "Mass", 0 ) ?? 0, carrier, Property( "bCollisionEnabled" ) != "0" && physics?["bPhysicalize"] != "0", fitted ) );
	}

	/// <summary>The panel that the game puts on a thing with a screen, with what's to be seen there before anybody touches it.</summary>
	static Fitting ScreenOf( CryXml own, CryXml common )
	{
		string Property( string name ) => own?[name] ?? common?[name];
		string Cover( string name ) => (own?.Child( "Materials" )?[name] ?? common?.Child( "Materials" )?[name] ?? Property( name )) is { Length: > 0 } its ? its.Replace( '\\', '/' ) : null;
		if ( Property( "object_Screen" ) is not { Length: > 0 } panel || Property( "sScreenBoneName" ) is not { Length: > 0 } joint )
			return null;
		var cover = Property( "sUIElementName" ) switch
		{
			"DanielleElevatorGeneric" => Choices,
			"DanielleSimlabsWorkstation" => "#picture|libs/ui/textures/danielle_workstation_simlabs/rorschach_apex.dds",
			"DanielleLevelTransDoor" => Cover( "material_UnlockedMaterial" ),
			_ => Cover( "material_ScreensaverMaterial" ) ?? Cover( "material_LockedMaterial" ),
		};
		return cover is null ? null : new Fitting( panel.Replace( '\\', '/' ), joint, cover, Cover( "material_LockedMaterial" ) );
	}

	void AddLamps( string layer, Matrix4x4 world, CryXml own, CryXml common, CryXml changes, string carrier )
	{
		if ( changes?["bActive"] == "0" || changes?["bIsBroken"] == "1" )
			return;
		var color = Vector( own?["color_DiffuseColor"] ?? common?["color_DiffuseColor"], Vector3.One );
		float strength = changes?.Child( "Enabled" )?.Number( "fStrength", 1 ) ?? 1;
		foreach ( var name in new[] { "Light1", "Light2" } )
		{
			if ( (own?.Child( name ) ?? common?.Child( name )) is not { } light || light["bEnabled"] != "1" )
				continue;
			var change = changes?.Child( name );
			if ( change?["bForceDisable"] == "1" )
				continue;
			float Or( string field, float otherwise ) => change?.Number( field, 0 ) is > 0 and var changed ? changed : otherwise;

			float radius = Or( "fRadiusOverride", light.Number( "fRadius", 1 ) );
			var shape = light.Child( "Shape" );
			float angle = shape?["texture_ProjectorTexture"] is { Length: > 0 } ? Or( "fFovOverride", shape.Number( "fFov", 90 ) ) : 0;
			var shadows = light.Child( "Shadows" );
			float casts = change?.Number( "eiCastShadowsOverride", -1 ) is >= 0 and var forced ? forced : shadows?.Number( "eiCastShadows", 0 ) ?? 0;
			float bright = light.Number( "fDiffuseMultiplier", 1 ) * strength;
			if ( radius <= 0.05f || bright <= 0 )
				continue;

			var angles = Vector( light["vector_Angles"], Vector3.Zero ) * (MathF.PI / 180);
			var turn = Quaternion.CreateFromAxisAngle( Vector3.UnitX, angles.X ) * Quaternion.Identity;
			turn = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, angles.Z ) * Quaternion.CreateFromAxisAngle( Vector3.UnitY, angles.Y ) * turn;
			var place = Matrix4x4.CreateFromQuaternion( turn ) * Matrix4x4.CreateTranslation( Vector( light["vector_Offset"], Vector3.Zero ) ) * world;
			Matrix4x4.Decompose( place, out _, out var facing, out var position );
			Lamps.Add( new Lamp( layer, position, facing, color, bright, radius, angle, casts > 0, light.Child( "Options" )?["bAmbient"] == "1", light.Number( "fAttenuationBulbSize", 0.1f ), carrier ) );
		}
	}

	static Vector3 Axes( CryXml of ) => of is null ? default : new Vector3( of.Number( "x", 0 ), of.Number( "y", 0 ), of.Number( "z", 0 ) );

	static Vector3 Vector( string text, Vector3 otherwise )
	{
		if ( text is null )
			return otherwise;
		var parts = text.Split( ',' );
		return parts.Length == 3 && float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x ) && float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y )
			&& float.TryParse( parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z ) ? new Vector3( x, y, z ) : otherwise;
	}

	static Quaternion Turn( string text )
	{
		if ( text is null )
			return Quaternion.Identity;
		var parts = text.Split( ',' ).Select( x => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) ? value : 0 ).ToArray();
		// W comes first
		return parts.Length == 4 && parts.Any( x => x != 0 ) ? Quaternion.Normalize( new Quaternion( parts[1], parts[2], parts[3], parts[0] ) ) : Quaternion.Identity;
	}

	/// <summary>
	/// How far the story has come where that changes a level, by the number it goes by there. It hasn't begun anywhere else.
	/// Neuromod Division has its laboratories, which first are a city that isn't real. The Shuttle Bay is open, with a shuttle
	/// in it. The cave outside of the Cargo Bay has been found.
	/// </summary>
	static readonly Dictionary<string, string> story = new() { ["399849264"] = "1", ["1990946021"] = "1", ["412351937"] = "1" };

	/// <summary>A level's layers by number, with whether each is there. What the story brings later isn't.</summary>
	public static Dictionary<int, (string Name, bool There)> Layers( byte[] data )
	{
		var layers = new Dictionary<int, (string, bool)>();
		foreach ( var layer in CryXml.Read( data ).Child( "Layers" )?.Children ?? new() )
		{
			if ( !int.TryParse( layer["Id"], out int id ) )
				continue;
			layers[id] = (layer["Name"] ?? "", layer["LoadTokenId"] is not { } token || (layer["LoadTokenValue"] ?? "0") == story.GetValueOrDefault( token, "0" ));
		}
		return layers;
	}
}
