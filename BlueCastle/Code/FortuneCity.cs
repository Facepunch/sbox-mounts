using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BlueCastle;

// An area can stream several different versions of the same interior.
// A playable scene needs one of those versions plus the shared zones.
internal sealed record FortuneCity( string Name, string Area, string Objects, string[] Zones )
{
	internal const string Environment = "data/models/environment";
	internal const string Definitions = "data/datafile.big";

	internal static IEnumerable<FortuneCity> Layouts( Func<string, Stream> open )
	{
		foreach ( var area in new[] { "americana_casino", "arena_backstage", "arena_stadium", "atlantica_casino",
			"boss_battle_kcot", "boss_battle_train", "food_barn", "fortune_exterior", "laboratory", "palisades_mall",
			"royal_flush", "safehouse", "south_plaza", "tape_die", "underground", "yucatan_casino" } )
		{
			var list = ReadZones( open, area, "zonelist" );
			if ( list.Length == 0 ) continue;

			string[] Without( params string[] omitted ) => list.Where( z => !omitted.Contains( z ) ).ToArray();
			switch ( area )
			{
				case "americana_casino":
					yield return new( area, area, area, Without( "americana_casino_z06" ) );
					yield return new( area + "_aftermath", area, area, Without( "americana_casino_z05" ) );
					break;
				case "safehouse":
					yield return new( area, area, area, Without( "safehouse_breach", "safehouse_after" ) );
					yield return new( "safehouse_breach", area, area, Without( "safehouse", "safehouse_after" ) );
					yield return new( "safehouse_after", area, area, Without( "safehouse", "safehouse_breach" ) );
					var room = ReadZones( open, area, "zonelist_safehouse_poker" );
					if ( room.Length > 0 )
						yield return new( "safehouse_poker", area, "safehouse_poker",
							[.. room, .. Without( "safehouse_breach", "safehouse_after" )] );
					break;
				case "underground":
					yield return new( area, area, area, Without( "underground_z07" ) );
					yield return new( "underground_intact", area, area, Without( "underground_z08" ) );
					break;
				case "fortune_exterior":
					var decks = list.Concat( ReadZones( open, area, "zonelist_rooftop_hotel" ) )
						.Concat( ReadZones( open, area, "zonelist_rooftop_yucatan" ) ).Distinct().ToArray();
					yield return new( area, area, area, decks );
					yield return new( "main_menu", area, area, ["main_menu", .. decks] );
					foreach ( string roof in Roofs ) yield return new( roof, area, area, decks );
					break;
				case "arena_stadium":
					// The stadium itself is a bowl with no floor. Use the empty training rink.
					yield return new( area, area, area, [.. list, "lawnmower"] );
					yield return new( "tir_bike_shop", area, null, ["arena_stadium", "minigame_stage", "tir_bike_shop"] );
					yield return new( "tir_bike_shop_02", area, null, ["arena_stadium", "minigame_stage", "tir_bike_shop", "tir_bike_shop_02"] );
					yield return new( "tkot_battle", area, "tkot_battle", ReadZones( open, area, "zonelist_tkot_battle" ) );
					foreach ( var (title, floor, props) in Events )
						yield return new( "tir_" + title, area, "gs_" + props, ["arena_stadium", "minigame_stage", floor] );
					break;
				default:
					var script = area switch { "palisades_mall" => "palisades", "boss_battle_kcot" => "arena_kcot", _ => area };
					yield return new( area, area, script, list );
					break;
			}
		}
	}

	static readonly string[] Roofs =
	[
		"rooftop_atlantica", "rooftop_royal", "rooftop_safehouse", "rooftop_theater", "rooftop_hotel", "rooftop_yucatan"
	];

	static readonly (string Title, string Floor, string Props)[] Events =
	[
		("hat_trick", "hattrick", "hattrick"), ("ramsterball", "ramsterball", "ramsterball"),
		("slice_cycles_training", "lawnmower", "biketutorial"), ("slice_cycles", "lawnmower_v2", "lawnmower"),
		("pounds_of_flesh", "rumble", "moosehead"), ("ball_buster", "tir_ball_busters", "shootinggallery"),
		("bounty_hunter", "tir_bounty_hunter", "bountyhunter"), ("master_shafter", "tir_master_shafter", "pike"),
		("spring_cleaning", "tir_spring_cleaning", "wheelbarrow"), ("stand_up_zomedy", "tir_stand_up_zomedy", "stickit"),
		("zomboni", "tir_zomboni", "tank")
	];

	static string[] ReadZones( Func<string, Stream> open, string area, string file )
	{
		using var stream = open( $"{Environment}/{area}/{file}.big" );
		if ( stream is null ) return [];
		var archive = BigArchive.Open( stream );
		var list = archive["ZoneList"].Read( stream );
		if ( list.Length % 132 != 0 ) throw new InvalidDataException( "Invalid zone list." );
		var zones = new string[list.Length / 132];
		for ( int i = 0; i < zones.Length; ++i )
		{
			var name = MapGeometry.Name( list.AsSpan( i * 132, 64 ) );
			if ( !name.StartsWith( area + "/" ) || !ValidName( name[(area.Length + 1)..] ) )
				throw new InvalidDataException( "Invalid zone filename." );
			zones[i] = name[(area.Length + 1)..];
		}
		return zones;
	}

	static bool ValidName( string name ) => name.Length is > 0 and <= 120 && name.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' );

	internal static IEnumerable<(string Name, Placement Pose)> Instances( byte[] organization )
	{
		using var source = new MemoryStream( organization, writable: false );
		var entries = BigArchive.Open( organization );
		foreach ( var table in new[] { "ModelInstanceArray", "ModelInstanceArray_Dynamic" } )
		{
			if ( !entries.TryGetValue( table, out var section ) ) continue;
			var records = section.Read( source );
			if ( records.Length % 208 != 0 ) throw new InvalidDataException( "Invalid zone model array." );
			for ( int i = 0; i < records.Length; i += 208 )
			{
				string key = MapGeometry.Name( records.AsSpan( i, 32 ) );
				// Closed shadow volumes cover the rooms when drawn as opaque geometry.
				if ( key is "abs_shadowbox" or "fc_shadbox" or "north_shadow" or "shadow_park" or "south_shadow"
					or "z01_mall_shadowbox" or "rf_shadowbox" or "shadow_box" or "c01_hotel_rooftop_01" ) continue;
				// The low detail hotel facade coincides with the exterior's street model.
				if ( key == "roof_hotel_neona" || (key.StartsWith( "roof_hotel_lowr" ) &&
					int.TryParse( key.AsSpan( "roof_hotel_lowr".Length ), out int floor ) && floor is < 16 or > 25) ) continue;
				yield return (key, Placement.Read( records.AsSpan( i + 64, 40 ) ));
			}
		}
	}

	internal sealed class ObjectList
	{
		internal readonly HashSet<(string Name, Placement Pose)> Doors = new();
		internal readonly List<(string Name, Placement Pose)> Items = new();
		internal readonly List<(string Parent, Placement Pose, string[] Children)> Attachments = new();
		internal readonly List<(Vector3 Point, float Yaw)> Starts = new();
		internal readonly Dictionary<string, string[]> Aliases = new();

		internal ObjectList( Stream stream, FortuneCity layout )
		{
			var entries = BigArchive.Open( stream );
			if ( layout.Objects is null )
			{
				var shop = layout.Name == "tir_bike_shop" ? Placement.Convert( -6, -1.8f, -9 ) : Placement.Convert( -80, -8.2f, -64 );
				Starts.Add( (shop, 0) );
				return;
			}

			bool poker = layout.Name == "safehouse_poker";
			Vector3? table = null;
			float? threshold = null;
			var layers = new List<string> { layout.Objects };
			if ( poker ) layers.Add( "safehouse" );
			if ( layout.Area == "fortune_exterior" ) layers.AddRange( Roofs );
			var spawn = layout.Name.StartsWith( "rooftop_" ) ? layout.Name : layout.Objects;
			var shared = new HashSet<(string, int, int, int)>();
			foreach ( string layer in layers )
				foreach ( var (kind, key, fields) in ReadObjects( entries[layer + ".txt"].Read( stream ) ) )
				{
					if ( layer == spawn && kind == "cSpawnPoint" && fields.TryGetValue( "Location0", out var start ) )
					{
						float yaw = float.Parse( fields.GetValueOrDefault( "Rotation0", "0" ), CultureInfo.InvariantCulture );
						Starts.Add( (Point( start ), yaw * 180 / MathF.PI) );
					}
					if ( poker && kind == "cSpawnPoint" && key == "poker_room" )
						table = Point( fields["Location0"] );

					if ( !fields.TryGetValue( "ItemName", out var model ) || !fields.TryGetValue( "Location", out var pos ) ) continue;
					var rotation = Rotation.Identity;
					if ( fields.TryGetValue( "Rotation", out var text ) )
					{
						var q = Numbers( text, 4 );
						rotation = new Rotation( q[2], q[0], q[1], q[3] ).Normal;
					}
					// The room file only supplies a start. Its furnishing and marker
					// live in the safehouse, with the folded table stored against a wall.
					if ( poker && key == "pokertable_interactive" ) continue;
					var position = Point( pos );
					if ( poker && key == "door_poker_room" )
					{
						rotation = Rotation.FromYaw( 90 );
						threshold = position.z;
					}
					if ( layout.Name == "underground_intact" && position.x is > -10320 and < -8530 && position.y is > 7510 and < 9820 ) continue;
					model = model.ToLowerInvariant();
					if ( layout.Area == "fortune_exterior" )
					{
						// The title set already has seating at the arena entrance.
						if ( layout.Name == "main_menu" && model == "bench_2" &&
							(int)MathF.Round( position.y ) is -14046 or -13768 or -13518 ) continue;
						static int Bin( float n ) => (int)MathF.Round( n * 10 );
						bool first = shared.Add( (model, Bin( position.x ), Bin( position.y ), Bin( position.z )) );
						if ( layer != layout.Objects && !first ) continue;
					}
					if ( layer == "gs_wheelbarrow" && model == "industrialcart" )
						position.z = -2.38f * Placement.Inches + 42.0472f;
					var pose = new Placement( position, rotation, Vector3.One );
					Items.Add( (model, pose) );
					// Transitions can hide a blank wall or an empty shaft.
					// The vent covers at the safehouse and Royal Flush Plaza
					// also lead to sealed ducts. Keep the poker room entrance
					// open so you can walk into the furnished safehouse.
					bool transfer = bool.TryParse( fields.GetValueOrDefault( "TeleportOnUse" ), out var travel ) && travel;
					if ( kind == "cDoorPlacement" && !transfer && model is not ("door_elevator" or "door_vent") &&
						!(poker && key == "door_poker_room") )
						Doors.Add( (model, pose) );
					if ( kind == "cItemWithAttachedPropsPlacement" )
					{
						var children = fields.Where( f => f.Key.StartsWith( "AttachedProp" ) && f.Value.Length > 0 )
							.OrderBy( f => f.Key ).Select( f => f.Value.ToLowerInvariant() ).ToArray();
						if ( children.Length > 0 ) Attachments.Add( (model, pose, children) );
					}
				}

			if ( table is { } spot )
				Items.Add( ("pokertable_strip", Placement.Identity with { Position = spot.WithZ( threshold ?? spot.z ) }) );

			if ( layout.Area == "boss_battle_train" )
			{
				// The controller recycles the same section. Tile its 120 m span
				// between the end caps instead of stacking the pool at the origin.
				var pool = ReadObjects( entries["battle_trainc.txt"].Read( stream ) );
				var start = pool.First( x => x.Values.GetValueOrDefault( "ItemName" ) == "modular_tunnels" );
				var anchor = Point( start.Values["Location"] );
				for ( int i = -7; i <= 6; ++i )
				{
					var pos = anchor + new Vector3( 0, 120 * Placement.Inches * i, 0 );
					Items.Add( ("modular_tunnels", Placement.Identity with { Position = pos }) );
				}
			}
			if ( layout.Area == "underground" )
				for ( int i = 1; i <= 5; ++i ) Items.Add( ($"kctrain0{i}", Placement.Identity) );

			var names = Items.Select( x => x.Name ).Concat( Attachments.SelectMany( a => a.Children ) ).ToHashSet();
			foreach ( var (_, key, fields) in ReadObjects( entries["items.txt"].Read( stream ) ) )
			{
				if ( !names.Contains( key ) ) continue;
				Aliases[key] = new[] { "MergedFilename", "AssetFilename" }
					.Select( k => fields.GetValueOrDefault( k, "" ).Replace( '\\', '/' ).ToLowerInvariant() )
					.Where( path => path.Length > 0 && path.Split( '/' ).All( ValidName ) ).ToArray();
			}
		}

		static Vector3 Point( string text )
		{
			var v = Numbers( text, 3 );
			return Placement.Convert( v[0], v[1], v[2] );
		}

		static float[] Numbers( string text, int count )
		{
			var fields = text.Split( ',' );
			if ( fields.Length != count ) throw new InvalidDataException( "Invalid placement." );
			return fields.Select( s => float.Parse( s, CultureInfo.InvariantCulture ) ).ToArray();
		}

		static IEnumerable<(string Type, string Name, Dictionary<string, string> Values)> ReadObjects( byte[] bytes )
		{
			var text = Encoding.Latin1.GetString( bytes );
			foreach ( Match match in Regex.Matches( text, @"(?m)^(\w+)\s+(\S+)\s*\{([^}]*)\}" ) )
			{
				var values = new Dictionary<string, string>();
				foreach ( Match field in Regex.Matches( match.Groups[3].Value, @"(\w+)\s*=\s*""([^""]*)""" ) )
					values[field.Groups[1].Value] = field.Groups[2].Value;
				yield return (match.Groups[1].Value, match.Groups[2].Value.ToLowerInvariant(), values);
			}
		}
	}
}
