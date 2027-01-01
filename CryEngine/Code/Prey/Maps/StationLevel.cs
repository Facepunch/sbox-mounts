using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey.Maps;

/// <summary>An area as read from the game, with everything where it goes in s&amp;box. Safe to use from any thread.</summary>
internal sealed class StationLevel
{
	/// <param name="Loose">Whether it can be moved, thrown and knocked over.</param>
	/// <param name="Breaks">Whether it's hardened gloo, which is solid until somebody smashes it.</param>
	public readonly record struct Placed( ModelKey Model, Transform World, int Room, bool Solid, bool Loose = false, bool Breaks = false );

	/// <param name="Color">How bright it is a metre away.</param>
	/// <param name="Bulb">How big what shines is, in metres.</param>
	/// <param name="Angle">How wide its beam is, or 0 when it shines all around.</param>
	public readonly record struct Lamp( Vector3 Position, Rotation Turn, Color Color, float Bulb, float Radius, float Angle, bool Shadows, bool Ambient, int Room );
	public readonly record struct Decal( string Material, Transform World, Vector3 Size, int Order );

	/// <param name="Box">Around where it is, along its own axes.</param>
	/// <param name="Edge">How far from its sides it's all there.</param>
	public readonly record struct Probe( string Texture, Transform World, BBox Box, Color Color, int Order, float Edge, int Room );

	/// <summary>A place without gravity, or a lift that carries whoever's in it along.</summary>
	public readonly record struct Float( Transform World, BBox Box, Vector3 Carry, Vector3 Out );
	public readonly record struct Door( string Name, string Model, string Opens, string Closes, Transform World, Vector3 Reach, bool StartsOpen, ulong To, float Stays, Control[] Controls, MissionFile.Heard Sounds );

	/// <summary>What a door is opened with, which is one of the area's models.</summary>
	/// <param name="Side">Which side of the door it's on: ahead of it, behind it, or 0 for one that isn't part of it.</param>
	public readonly record struct Control( string Title, ModelKey Look, Transform World, int Side );
	public readonly record struct Start( string Name, Vector3 Position, float Yaw );

	/// <summary>A lift's panel at one of its stops, for going to one of the others.</summary>
	/// <param name="Look">The panel's model, if it has one.</param>
	/// <param name="Which">Which of the panel's choices it is, from the top, out of so many.</param>
	/// <param name="Carry">How far away that other stop is.</param>
	public readonly record struct Lift( Transform Panel, ModelKey? Look, string Title, int Which, int Of, Vector3 Carry );

	/// <summary>A room, or a portal between rooms, from the outline of its floor up.</summary>
	public sealed record Room( string Name, bool Portal, Vector2[] Outline, float Low, float High, int[] Links )
	{
		public bool Has( Vector3 at )
		{
			if ( at.z < Low || at.z > High )
				return false;
			bool inside = false;
			for ( int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++ )
			{
				var (a, b) = (Outline[i], Outline[j]);
				if ( a.y > at.y != b.y > at.y && at.x < (b.x - a.x) * (at.y - a.y) / (b.y - a.y) + a.x )
					inside = !inside;
			}
			return inside;
		}
	}

	public StationArea Area { get; }
	public List<Placed> Models { get; } = new();
	public List<MissionFile.Thing> Things { get; } = new();
	public List<Lamp> Lamps { get; } = new();
	public List<Room> Rooms { get; } = new();
	public List<Start> Starts { get; } = new();
	public List<Decal> Decals { get; } = new();
	public List<Probe> Probes { get; } = new();
	public List<Float> Floats { get; } = new();
	public List<Door> Doors { get; } = new();
	public List<Lift> Lifts { get; } = new();

	/// <summary>The airlocks outside, each from the door to an area up to the one to space. An area's own rooms reach into some of them.</summary>
	readonly List<(Transform At, BBox Box, ulong To)> airlocks = new();

	public bool InAirlock( Vector3 at ) => airlocks.Any( x => x.Box.Contains( x.At.PointToLocal( at ) ) );

	/// <summary>The number of the area that the airlock at a place is of, or 0.</summary>
	public ulong AirlockOf( Vector3 at ) => airlocks.FirstOrDefault( x => x.Box.Contains( x.At.PointToLocal( at ) ) ).To;

	/// <summary>Whether somebody who was in an airlock has left it on the side of the area, and not on that of space.</summary>
	public bool LeadsIn( Vector3 from, Vector3 to ) => airlocks.Any( x => x.Box.Contains( x.At.PointToLocal( from ) ) && x.At.PointToLocal( to ).x < x.Box.Maxs.x * 0.5f );

	/// <summary>
	/// Which areas' rooms what's solid of each of the models is in, and <see cref="Airlocks"/>. The areas aren't quite apart in the game's
	/// files, and there's only ever one of them to be seen: another one's things would be in the way there with nothing to show for it.
	/// </summary>
	public int[] Blocks { get; private set; }

	/// <summary>All the rooms that somebody can be in, with what stands for their area.</summary>
	static (Room Room, int Bit, BBox Box)[] RoomsOf( IEnumerable<StationLevel> levels ) => levels.SelectMany( x => x.Rooms.Where( y => !y.Portal && y.Outline.Length > 2 && !OnlyView( y ) ).Select( y => (y, x.Area.Bit, new BBox(
		new Vector3( y.Outline.Min( z => z.x ), y.Outline.Min( z => z.y ), y.Low ), new Vector3( y.Outline.Max( z => z.x ), y.Outline.Max( z => z.y ), y.High ) )) ) ).ToArray();

	/// <summary>Which of the models are only there to be seen from the area's windows. Where those are says nothing of where the area is.</summary>
	public HashSet<int> Views { get; } = new();

	/// <summary>Whether nobody ever comes to be in it, and it's only there for what can be seen from other rooms.</summary>
	static bool OnlyView( Room room ) => room.Name.Contains( "vista", StringComparison.OrdinalIgnoreCase );

	/// <summary>What stands for the airlocks among what a model reaches into, next to the areas.</summary>
	public const int Airlocks = 1 << 30;

	/// <summary>
	/// Any thread, once the models have been read. Which of the walls stand across one of the airlocks outside, behind that one's
	/// own, and which of all that's solid is in another area's rooms.
	/// </summary>
	public void FindBlocks( IReadOnlyCollection<StationLevel> all, Func<ModelKey, BBox[]> solidsOf )
	{
		const float apart = 80;
		var outside = all.First( x => x.Area.Id == StationArea.Exterior );
		var rooms = RoomsOf( all.Where( x => x != this && x != outside ) );
		var found = new int[Models.Count];
		var solids = new Dictionary<ModelKey, BBox[]>();
		for ( int i = 0; i < found.Length; i++ )
		{
			var (model, world) = (Models[i].Model, Models[i].World);
			if ( !solids.TryGetValue( model, out var shapes ) )
				solids[model] = shapes = solidsOf( model );
			if ( !Models[i].Solid || shapes.Length == 0 )
				continue;
			var around = shapes.Skip( 1 ).Aggregate( shapes[0], ( x, y ) => x.AddBBox( y ) ).Transform( world );
			foreach ( var (room, bit, box) in rooms )
			{
				// Nobody inside is ever held up by the station's outer walls. They're so large that where they are says little of where they aren't
				if ( (found[i] & bit) == 0 && box.Overlaps( around ) && shapes.Any( x => x.Transform( world ).Overlaps( box ) && (this == outside || Within( x, room )) ) )
					found[i] |= bit;
			}
			foreach ( var (at, box, _) in outside.airlocks )
			{
				if ( this == outside )
					break;
				// Where somebody walks, from the one door to the other
				var way = new BBox( new Vector3( 4, -90, 8 ), new Vector3( box.Maxs.x - 60, 90, 90 ) );
				if ( shapes.Any( x => BBox.FromPoints( x.Corners.Select( y => at.PointToLocal( world.PointToWorld( y ) ) ) ).Overlaps( way ) ) )
				{
					found[i] |= Airlocks;
					break;
				}
			}

			bool Within( BBox shape, Room room )
			{
				int Steps( float size, float scale ) => Math.Clamp( (int)MathF.Ceiling( size * MathF.Abs( scale ) / apart ), 1, 12 );
				var (across, along, up) = (Steps( shape.Size.x, world.Scale.x ), Steps( shape.Size.y, world.Scale.y ), Steps( shape.Size.z, world.Scale.z ));
				for ( int x = 0; x <= across; x++ )
					for ( int y = 0; y <= along; y++ )
						for ( int z = 0; z <= up; z++ )
						{
							if ( room.Has( world.PointToWorld( shape.Mins + shape.Size * new Vector3( (float)x / across, (float)y / along, (float)z / up ) ) ) )
								return true;
						}
				return false;
			}
		}
		Blocks = found;
	}

	/// <summary>The number that doors which lead here have.</summary>
	public ulong Id { get; }
	public Func<string, byte[]> Own { get; }

	/// <summary>Layers that are looked at through a screen, or that aren't there until something happens.</summary>
	static bool Apart( string layer ) => new[] { "LoadScreen", "MorganLookingGlassTrackview", "LookingGlass_Loading", "Diagnostic", "MainVideo", "QuakeCon", "Backup", "Apex", "ShadowShell", "_Shell", "Coral", "LookingGlass_Screensaver", "LookingGlass_Error",
		// The station has power, and nothing has blown up yet
		"Lighting_Final_OFF", "Lighting_Emergency", "Reboot_After", "Catwalks_Broken", "animation_sq_03_jettison",
		// The same as another layer, for when that has gone or hasn't come yet
		"Sq04_ShowEntities" }.Any( x => layer.Contains( x, StringComparison.OrdinalIgnoreCase ) ) || layer.EndsWith( "_LOADIN", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Layers of what one of the station's large screens shows. The game keeps those scenes where they are to be seen from the right
	/// place, which is across the rooms around, and says of each thing whether only the screen shows it. What else there is of them
	/// is in the room itself, like the frame, but for what turns those scenes about.
	/// </summary>
	static bool OnScreen( string layer ) => layer.StartsWith( "LookingGlass", StringComparison.OrdinalIgnoreCase ) || new[] { "MorganLookingGlass", "TrackviewMorganLG", "CalvinoScene", "Arboretum_LookingGlass" }.Any( x => layer.Contains( x, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>
	/// The scene behind the glass in the office at Psychotronics goes on where the room ends. One can get behind that glass, and without
	/// it would fall out of the station there.
	/// </summary>
	static bool GoesOn( string layer ) => layer.Equals( "Geo_LookingGlass", StringComparison.OrdinalIgnoreCase );

	/// <summary>How bright one of the game's lights is here. Its own camera adjusts to a dim room, and this one less so.</summary>
	const float Exposure = 5.5f;

	/// <summary>Layers of what's outside, as far as it can be seen from an area's windows.</summary>
	static bool Outside( string layer ) => layer.Contains( "Vista", StringComparison.OrdinalIgnoreCase ) || layer.Contains( "Exterior", StringComparison.OrdinalIgnoreCase );

	/// <param name="place">Where the area goes, in the game's metres.</param>
	/// <param name="whole">Whether the rest of the station is there as well.</param>
	public StationLevel( PreyGameMount host, Templates templates, StationArea area, Numerics.Matrix4x4 place, bool whole )
	{
		Area = area;
		materials = host.Station.Materials;
		Own = host.Files.OpenApart( area.Archive );
		var layers = MissionFile.Layers( Own( "leveldata.xml" ) );
		var hidden = layers.Values.Where( x => !x.There || Apart( x.Name ) ).Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		var mission = MissionFile.Read( Own( "mission_mission0.xml" ), templates );
		hidden.UnionWith( mission.Away );
		string LayerOf( int layer ) => layers.TryGetValue( layer, out var its ) ? its.Name : "";
		bool Hidden( int layer ) => hidden.Contains( LayerOf( layer ) );
		bool Missing( string layer, Numerics.Matrix4x4 world ) => hidden.Contains( layer ) || OnScreen( layer ) && RoomNear( Space.Point( Numerics.Vector3.Transform( world.Translation, place ) ), 160 ) < 0;

		var level = LevelFile.Read( Own( "terrain/terrain.dat" ), Own( "terrain/indoor.dat" ) );
		foreach ( var room in level.Rooms )
		{
			var outline = room.Outline.Select( x => Space.Point( Numerics.Vector3.Transform( x, place ) ) ).ToArray();
			float low = outline.Length > 0 ? outline.Min( x => x.z ) : 0;
			Rooms.Add( new Room( room.Name, room.Portal, outline.Select( x => new Vector2( x.x, x.y ) ).ToArray(), low, low + room.Height * Space.Metre, room.Links ) );
		}

		foreach ( var model in level.Models )
		{
			var layer = LayerOf( model.Layer );
			if ( Missing( layer, model.World ) || Loads( model.Model ) || Grown( model.Model ) || model.Material is null && Stands( model.Model ) || Put( model.World * place ) is not { } at )
				continue;
			if ( model.Scene == 2 )
			{
				bool ground = model.Model.Contains( "_custom_floors_", StringComparison.OrdinalIgnoreCase );
				if ( !GoesOn( layer ) || !ground && RoomNear( at.Position, 0 ) >= 0 )
					continue;
				// Its floor reaches under that of the room as well, at the same height
				if ( ground )
					at = at.WithPosition( at.Position + Vector3.Down * 4 );
			}
			if ( area.Id != StationArea.Exterior && (Outside( layer ) && (model.Room < 0 || OnlyView( Rooms[model.Room] )) || model.Model.Contains( "_vista", StringComparison.OrdinalIgnoreCase )) && RoomNear( at.Position, 160 ) < 0 )
				Views.Add( Models.Count );
			var key = Key( model.Model, model.Material );
			Models.Add( new Placed( key, at, model.Room, true, model.Scene != 2 && !OnScreen( layer ) && !Views.Contains( Models.Count ) && PropKind.Of( key.Model ) is { } prop && Loosens( prop, layer, at.Position ) ) );
		}

		foreach ( var decal in level.Decals )
		{
			if ( Hidden( decal.Layer ) || host.Station.Materials.Find( decal.Material, null ) is not { } material )
				continue;
			var (right, up, front) = (Numerics.Vector3.TransformNormal( decal.Right, place ), Numerics.Vector3.TransformNormal( decal.Up, place ), Numerics.Vector3.TransformNormal( decal.Front, place ));
			if ( right.LengthSquared() * up.LengthSquared() * front.LengthSquared() <= 0 )
				continue;
			// It's looked at from the front, and those here look the way they're put on
			var turn = Rotation.LookAt( -Space.Direction( Numerics.Vector3.Normalize( front ) ), Space.Direction( Numerics.Vector3.Normalize( up ) ) );
			Decals.Add( new Decal( material, new Transform( Space.Point( Numerics.Vector3.Transform( decal.Position, place ) ), turn ),
				new Vector3( Math.Clamp( front.Length(), 0.02f, 1.5f ), right.Length(), up.Length() ) * 2 * Space.Metre, decal.Order ) );
		}

		foreach ( var plant in level.Plants )
		{
			var world = Numerics.Matrix4x4.CreateScale( plant.Scale ) * Numerics.Matrix4x4.CreateRotationZ( plant.Yaw ) * Numerics.Matrix4x4.CreateTranslation( plant.Position ) * place;
			if ( Put( world ) is { } at )
				Models.Add( new Placed( Key( plant.Model, null ), at, -1, false ) );
		}

		foreach ( var (model, at, solid) in StationGround.Make( host.Station, level, CryXml.Read( Own( "leveldata.xml" ) ), area.Id ) )
		{
			if ( Put( Numerics.Matrix4x4.CreateTranslation( at ) * place ) is { } world )
				Models.Add( new Placed( model, world, -1, solid ) );
		}

		Id = mission.Id;
		var gates = mission.Things.Where( x => x.Model.EndsWith( "/lift_a_door_outside.cga", StringComparison.OrdinalIgnoreCase ) ).Select( x => x.World.Translation ).ToArray();
		foreach ( var thing in mission.Things )
		{
			var still = Still( thing.Model );
			if ( Missing( thing.Layer, thing.World ) || !Static( still ) || Grown( still ) )
				continue;
			int stop = -1;
			foreach ( var away in Stops( thing.Carrier ) )
			{
				stop++;
				var world = thing.World * Numerics.Matrix4x4.CreateTranslation( away );
				// A lift waits at each of its stops, with the doors to there open
				if ( thing.Model.Contains( "/lift_a_door_", StringComparison.OrdinalIgnoreCase ) && gates.Any( x => (x - world.Translation) is var apart && MathF.Abs( apart.X ) < 1.2f && MathF.Abs( apart.Y ) < 1.2f && MathF.Abs( apart.Z ) < 2.5f ) )
					continue;
				if ( Put( world * place ) is not { } at )
					continue;
				// The shuttles that some windows have in the distance
				if ( area.Id != StationArea.Exterior && thing.Model.Contains( "_vista", StringComparison.OrdinalIgnoreCase ) && RoomNear( at.Position, 160 ) < 0 )
					Views.Add( Models.Count );
				var key = Key( still, thing.Material );
				bool breaks = thing.Kind == "ArkScalableBreakable" && !Views.Contains( Models.Count );
				bool loose = !breaks && thing.Fitted is null && thing.Solid && thing.Carrier is null && !OnScreen( thing.Layer ) && !Views.Contains( Models.Count ) && PropKind.Of( key.Model ) is { } prop && (thing.Loose || Loosens( prop, thing.Layer, at.Position ));
				Models.Add( new Placed( key, at, RoomOf( at.Position ), thing.Solid && !breaks, loose, breaks ) );
				if ( thing.Fitted is { } fitted )
					Fit( fitted, thing.Model, world, thing.Carrier, stop, false );
			}
		}

		// What's on one of its joints, such as what a screen shows, just off the glass that's there
		Transform? Fit( MissionFile.Fitting fitting, string on, Numerics.Matrix4x4 world, string carrier, int stop, bool shut )
		{
			if ( host.Station.JointOf( Archives.GameFiles.Normalize( on ), fitting.Joint ) is not { } joint || Put( Numerics.Matrix4x4.CreateTranslation( 0, fitting.Next is null ? 0.003f : 0, 0 ) * joint * world * place ) is not { } at )
				return null;
			var material = shut ? fitting.Shut ?? fitting.Material : fitting.Material;
			if ( material == MissionFile.Choices )
			{
				var lift = carrier is null ? default : mission.Lifts.FirstOrDefault( x => x.Id == carrier );
				material = lift.Id is null ? "objects/environment/props/gameplay/screen_workstation_a/workstation_screensaver" : StationMaterials.Choices + string.Join( "|", Others( lift, lift.Stops[stop] ).Select( x => x.Title ) );
			}
			Models.Add( new Placed( Key( fitting.Model, material ), at, RoomOf( at.Position ), false ) );
			if ( fitting.Next is { } next )
				Fit( next, fitting.Model, joint * world, carrier, stop, shut );
			return at;
		}

		// Where a lift goes from one of its stops, from the top
		static (string Title, Numerics.Vector3 At)[] Others( MissionFile.Lift lift, (string Name, Numerics.Vector3 At) here ) => lift.Stops.Where( x => x != here ).OrderByDescending( x => x.At.Z ).Select( x =>
		{
			bool up = x.At.Z > here.At.Z;
			return (x.Name.Contains( '_' ) ? up ? "Go up" : "Go down" : $"{(up ? "Up" : "Down")} to {x.Name}", x.At);
		} ).ToArray();

		// Where a lift has to be as well, from where it is
		Numerics.Vector3[] Stops( string carrier )
		{
			var lift = carrier is null ? default : mission.Lifts.FirstOrDefault( x => x.Id == carrier );
			return lift.Id is null ? new[] { default( Numerics.Vector3 ) } : lift.Stops.Select( x => x.At - Home( lift ) ).ToArray();
		}

		Numerics.Matrix4x4.Decompose( place, out _, out var turned, out _ );
		Transform At( Numerics.Vector3 position, Numerics.Quaternion turn ) => new( Space.Point( Numerics.Vector3.Transform( position, place ) ), Space.Turn( Numerics.Quaternion.Concatenate( turn, turned ) ) );
		foreach ( var door in mission.Doors )
		{
			// Alex's bunker has a door for each way that the story ends, kept where the one that's locked until then is
			if ( hidden.Contains( door.Layer ) || Endings.Contains( door.To ) )
				continue;
			var at = At( door.Position, door.Turn );
			if ( Static( door.Model ) )
			{
				Models.Add( new Placed( Key( door.Model, null ), at, RoomOf( at.Position + Vector3.Up * 40 ), true ) );
				// Those to another area only lead somewhere when that's on the same map
				if ( door.Fitted is { } fitted )
					Fit( fitted, door.Model, Numerics.Matrix4x4.CreateFromQuaternion( door.Turn ) * Numerics.Matrix4x4.CreateTranslation( door.Position ), null, 0, door.To == 0 || !whole && door.To != mission.Id );
			}
			bool moves = door.Model.EndsWith( ".cdf", StringComparison.OrdinalIgnoreCase );
			var controls = new List<Control>();
			if ( moves && door.To == 0 )
			{
				foreach ( var panel in door.Panels )
				{
					var fitting = panel.Fitted;
					// Some only have joints on one side of them
					if ( host.Station.JointOf( Archives.GameFiles.Normalize( door.Model ), fitting.Joint ) is null )
						fitting = fitting with { Joint = (fitting.Joint[0] == 'l' ? "r" : "l") + fitting.Joint.Substring( 1 ) };
					var world = Numerics.Matrix4x4.CreateTranslation( panel.Offset ) * Numerics.Matrix4x4.CreateFromQuaternion( door.Turn ) * Numerics.Matrix4x4.CreateTranslation( door.Position );
					if ( Fit( fitting, door.Model, world, null, 0, false ) is { } on )
						controls.Add( new Control( panel.Title, Key( fitting.Model, null ), on, panel.Inside ? -1 : 1 ) );
				}
				foreach ( var wire in door.Wires ?? Array.Empty<MissionFile.Wire>() )
				{
					bool bridge = door.Model.Contains( "/shuttle_bridge", StringComparison.OrdinalIgnoreCase );
					// Only what there is to be seen
					if ( Put( wire.World * place ) is { } on && Models.FirstOrDefault( x => x.World.Position.Distance( on.Position ) < 0.5f ).Model is { Model: not null } look )
						controls.Add( new Control( bridge ? "Workstation" : wire.Title, look, on, 0 ) );
				}
			}
			if ( moves || door.To != 0 )
				Doors.Add( new Door( door.Name, door.Model, door.Opens, door.Closes, at, new Vector3( door.Length, door.Width, door.Height ) * Space.Metre, door.StartsOpen, door.To, door.Stays, controls.ToArray(), door.Sounds ) );
		}

		foreach ( var lift in mission.Lifts.Where( x => !hidden.Contains( x.Layer ) ) )
		{
			var look = mission.Things.FirstOrDefault( x => x.Carrier == lift.Id && x.Kind.EndsWith( "Kiosk", StringComparison.OrdinalIgnoreCase ) );
			foreach ( var here in lift.Stops )
			{
				var others = Others( lift, here );
				for ( int i = 0; i < others.Length; i++ )
				{
					var from = At( lift.Panel + here.At - Home( lift ), lift.PanelTurn );
					Lifts.Add( new Lift( from, look.Model is null ? null : Key( look.Model, look.Material ), others[i].Title, i, others.Length, Space.Direction( Numerics.Vector3.TransformNormal( others[i].At - here.At, place ) ) * Space.Metre ) );
				}
			}
		}

		if ( whole && area.Id == StationArea.Exterior )
		{
			foreach ( var door in Doors.Where( x => x.To != 0 ) )
			{
				var ends = Doors.Where( x => x.To == 0 ).Select( x => door.World.PointToLocal( x.World.Position ) ).Where( x => x.x > 100 && x.x < 480 && MathF.Abs( x.y ) < 160 && MathF.Abs( x.z ) < 160 ).ToArray();
				if ( ends.Length > 0 )
					airlocks.Add( (door.World.WithScale( 1 ), new BBox( new Vector3( -6, -190, -120 ), new Vector3( ends.Min( x => x.x ) + 50, 190, 240 ) ), door.To) );
			}
		}

		foreach ( var lamp in mission.Lamps.Where( x => !hidden.Contains( x.Layer ) ).SelectMany( x => Stops( x.Carrier ).Select( y => x with { Position = x.Position + y } ) ) )
		{
			// Its beam goes along its X, which is to its right
			var turn = Numerics.Quaternion.Concatenate( lamp.Turn, turned );
			var beam = Rotation.LookAt( Space.Direction( Numerics.Vector3.Transform( Numerics.Vector3.UnitX, turn ) ), Space.Direction( Numerics.Vector3.Transform( Numerics.Vector3.UnitZ, turn ) ) );
			var at = Space.Point( Numerics.Vector3.Transform( lamp.Position, place ) );
			var color = new Color( lamp.Color.X, lamp.Color.Y, lamp.Color.Z ) * Dim( lamp.Strength ) * Exposure * (lamp.Ambient ? 0.5f : 1);
			Lamps.Add( new Lamp( at, beam, color, Math.Clamp( lamp.Bulb, 0.05f, 3 ), lamp.Radius * Space.Metre, lamp.Angle, lamp.Shadows, lamp.Ambient, RoomOf( at ) ) );
		}

		// The pictures are along the level's own axes, however the box is turned
		var axes = Rotation.LookAt( Space.Direction( Numerics.Vector3.TransformNormal( Numerics.Vector3.UnitX, place ) ), Vector3.Up );
		foreach ( var probe in mission.Probes.Where( x => !hidden.Contains( x.Layer ) ) )
		{
			var turn = Numerics.Matrix4x4.CreateFromQuaternion( probe.Turn );
			var half = probe.Size / 2;
			half = new Numerics.Vector3( MathF.Abs( turn.M11 ) * half.X + MathF.Abs( turn.M21 ) * half.Y + MathF.Abs( turn.M31 ) * half.Z, MathF.Abs( turn.M12 ) * half.X + MathF.Abs( turn.M22 ) * half.Y + MathF.Abs( turn.M32 ) * half.Z,
				MathF.Abs( turn.M13 ) * half.X + MathF.Abs( turn.M23 ) * half.Y + MathF.Abs( turn.M33 ) * half.Z );
			var size = new Vector3( half.X, half.Y, half.Z ) * Space.Metre;
			var at = Space.Point( Numerics.Vector3.Transform( probe.Position, place ) );
			float edge = Math.Clamp( probe.Edge * MathF.Min( size.x, MathF.Min( size.y, size.z ) ), 2, 80 );
			Probes.Add( new Probe( probe.Texture, new Transform( at, axes ), new BBox( -size, size ), new Color( probe.Color.X, probe.Color.Y, probe.Color.Z ) * probe.Strength * (area.Id == StationArea.Exterior ? Exposure * 3 : Exposure), probe.Order, edge, RoomOf( at ) ) );
		}

		foreach ( var place2 in mission.Floats.Where( x => !hidden.Contains( x.Layer ) ) )
		{
			if ( Put( place2.World * place ) is not { } at )
				continue;
			var (least, most) = (Space.Point( place2.Least ), Space.Point( place2.Most ));
			var carry = place2.Carry == default ? Vector3.Zero : Space.Direction( place2.Carry ).Normal;
			Floats.Add( new Float( at, new BBox( Vector3.Min( least, most ), Vector3.Max( least, most ) ), carry, place2.Out == default ? Vector3.Zero : Space.Direction( place2.Out ).Normal ) );
		}

		foreach ( var start in mission.Starts )
		{
			var at = At( start.Position, start.Turn );
			Starts.Add( new Start( start.Name, at.Position, at.Rotation.Yaw() ) );
		}

	}

	/// <summary>The same area somewhere else. It isn't tilted there, or any larger.</summary>
	public StationLevel At( Transform to ) => new( this, to.WithScale( 1 ) );

	StationLevel( StationLevel from, Transform to )
	{
		(Area, Id, Own, materials, Blocks, Views) = (from.Area, from.Id, from.Own, from.materials, from.Blocks, from.Views);
		Things = from.Things;
		Models = from.Models.Select( x => x with { World = to.ToWorld( x.World ) } ).ToList();
		Lamps = from.Lamps.Select( x => x with { Position = to.PointToWorld( x.Position ), Turn = to.Rotation * x.Turn } ).ToList();
		Rooms = from.Rooms.Select( x => x with { Outline = x.Outline.Select( y => (Vector2)to.PointToWorld( new Vector3( y.x, y.y, 0 ) ) ).ToArray(), Low = x.Low + to.Position.z, High = x.High + to.Position.z } ).ToList();
		float yaw = to.Rotation.Yaw();
		Starts = from.Starts.Select( x => new Start( x.Name, to.PointToWorld( x.Position ), x.Yaw + yaw ) ).ToList();
		Decals = from.Decals.Select( x => x with { World = to.ToWorld( x.World ) } ).ToList();
		Probes = from.Probes.Select( x => x with { World = to.ToWorld( x.World ) } ).ToList();
		Floats = from.Floats.Select( x => x with { World = to.ToWorld( x.World ) } ).ToList();
		Doors = from.Doors.Select( x => x with { World = to.ToWorld( x.World ), Controls = x.Controls.Select( y => y with { World = to.ToWorld( y.World ) } ).ToArray() } ).ToList();
		Lifts = from.Lifts.Select( x => x with { Panel = to.ToWorld( x.Panel ), Carry = to.Rotation * x.Carry } ).ToList();
		airlocks = from.airlocks.Select( x => (to.ToWorld( x.At ), x.Box, x.To) ).ToList();
	}

	/// <summary>
	/// Whether something the game has fixed in place is loose here. What it has out in space for its scenes or for the view stays there,
	/// and so does what one of its scripts moves about.
	/// </summary>
	bool Loosens( PropKind prop, string layer, Vector3 at ) => prop.Always && (!prop.Indoors || RoomOf( at ) >= 0 && !layer.Contains( "Scripting", StringComparison.OrdinalIgnoreCase ));

	/// <summary>Where the story ends, which is nowhere on the station.</summary>
	static readonly ulong[] Endings = { 14667999412570822910, 14667999412570822861 };

	/// <summary>Which of its stops a lift is at.</summary>
	static Numerics.Vector3 Home( MissionFile.Lift lift ) => lift.Stops.MinBy( x => (x.At - lift.Position).Length() ).At;

	/// <summary>Boxes that stand for something else than themselves.</summary>
	static bool Stands( string model ) => new[] { "/doorway_navmesh_entity", "/primitive_cube.", "/primitive_plane.", "_trigger.", "/conductive_surface", "/volume_blocking" }.Any( x => model.Contains( x, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The inside of a large screen while there's nothing on it yet, which is as big as a room.</summary>
	static bool Loads( string model ) => model.Contains( "/loading_lookingglass", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// The coral that grows over the shuttle that's adrift outside, and others in the distance. It belongs to a later part of the story,
	/// where the rest of the station has it as well.
	/// </summary>
	static bool Grown( string model ) => model.Contains( "/architecture/coral/coral_exterior", StringComparison.OrdinalIgnoreCase );

	/// <summary>Machines that move have a model besides that doesn't.</summary>
	static string Still( string model )
	{
		foreach ( var (moves, still) in new[] { ("/fabricator_a.cdf", "/fabricator_a.cgf"), ("/recycler.cdf", "/recycler_a.cgf"), ("/operatordispensor.cdf", "/operatordispensor_a.cgf") } )
		{
			if ( model.EndsWith( moves, StringComparison.OrdinalIgnoreCase ) )
				return model.Substring( 0, model.Length - moves.Length ) + still;
		}
		return model;
	}

	static bool Static( string model ) => !Stands( model ) && !Loads( model ) && (model.EndsWith( ".cgf", StringComparison.OrdinalIgnoreCase ) || model.EndsWith( ".cga", StringComparison.OrdinalIgnoreCase ));

	/// <summary>The strongest lamps are nearer to the others than they are in the game, or what's beside them would be all white.</summary>
	static float Dim( float strength ) => strength > 2 ? 2 * MathF.Pow( strength / 2, 0.7f ) : strength;

	/// <summary>Where players start in an area, in the game's metres.</summary>
	public static Numerics.Vector3 StartOf( PreyGameMount host, StationArea area )
	{
		var starts = MissionFile.Read( host.Files.OpenApart( area.Archive )( "mission_mission0.xml" ), host.GetTemplates() ).Starts;
		var start = starts.FirstOrDefault( x => x.Name.Equals( area.Start, StringComparison.OrdinalIgnoreCase ) );
		return start.Name is null ? starts.FirstOrDefault().Position : start.Position;
	}

	readonly StationMaterials materials;

	ModelKey Key( string model, string material )
	{
		model = Archives.GameFiles.Normalize( model ).ToLowerInvariant();
		// One of the level's own, which another level may have one of the same name as
		if ( model.StartsWith( "%level%/", StringComparison.Ordinal ) )
			model = $"{Area.Id}|{model.Substring( 8 )}";
		return new ModelKey( model, materials.Find( material, model.Substring( model.IndexOf( '|' ) + 1 ) ) );
	}

	/// <summary>Whether a place is in a room of this area, and not one that only is there to see out of.</summary>
	public bool Fills( Vector3 at )
	{
		int room = RoomOf( at );
		return room >= 0 && !Rooms[room].Name.Contains( "vista", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>One of the rooms, not of the portals, that a place is no further from than this, or -1.</summary>
	public int RoomNear( Vector3 at, float reach )
	{
		for ( int i = 0; i < Rooms.Count; i++ )
		{
			var room = Rooms[i];
			if ( !room.Portal && !OnlyView( room ) && at.z > room.Low - reach && at.z < room.High + reach && room.Outline.Length > 2
				&& at.x > room.Outline.Min( x => x.x ) - reach && at.x < room.Outline.Max( x => x.x ) + reach && at.y > room.Outline.Min( x => x.y ) - reach && at.y < room.Outline.Max( x => x.y ) + reach )
				return i;
		}
		return -1;
	}

	public int RoomOf( Vector3 at )
	{
		for ( int i = 0; i < Rooms.Count; i++ )
		{
			if ( !Rooms[i].Portal && Rooms[i].Has( at ) )
				return i;
		}
		return -1;
	}

	/// <summary>The rooms that can be seen into from one: those behind so many portals.</summary>
	public HashSet<int> Around( int room, int portals )
	{
		var found = new HashSet<int> { room };
		var edge = new List<int> { room };
		// Every other step is a portal
		for ( int i = 0; i < portals * 2; i++ )
		{
			edge = edge.Where( x => x >= 0 && x < Rooms.Count ).SelectMany( x => Rooms[x].Links ).Where( found.Add ).ToList();
			if ( edge.Count == 0 )
				break;
		}
		return found;
	}

	static Transform? Put( Numerics.Matrix4x4 world )
	{
		if ( !Numerics.Matrix4x4.Decompose( world, out var scale, out var turn, out var position ) || !float.IsFinite( position.X + position.Y + position.Z ) )
			return null;
		// Its X is to its right, which here is the other way along Y
		return new Transform( Space.Point( position ), Space.Turn( turn ), new Vector3( scale.Y, scale.X, scale.Z ) );
	}
}
