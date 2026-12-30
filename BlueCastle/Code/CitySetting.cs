using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

// Story events in DR3 are separate district placement layers. Each scene
// selects one compatible set, with a player start near its changed scenery.
internal sealed record CitySetting( string Key, Vector3 Start, float Yaw, string Layers, int Episode = 0 )
{
	internal string Name => Key.Length == 0 ? "los_perdidos" : "los_perdidos_" + Key;
	const string Early = "gdoor_closed cmty_prechp2 pre_ch04 prech6 pre05_1 pre05_2 tosunset cmty_garagedoor ";
	const string Open = "gdoor_open cmty_postchp2 postch01 post_planecrash ";
	const string Middle = Open + "pre_ch04 pre05_1 pre05_2 prech6 tosunset cmty_garagedoor ";
	const string Late = Open + "post_ch04 sm28_mural ";

	internal static readonly CitySetting[] Layouts =
	[
		new( "", CityLayout.Start, -9.5f, "gdoor_open masterdog cmty_garagedoor package_force ch3_floor sm28_mural cinematics" ),
		new( "prologue", new( -24272, -33442, 2462 ), -144, Early + "ch00_planecrash pre_ch01" ),
		new( "chapter_1", new( 1053, 15613, 939 ), 135, Early + "ch01_blockade ch01_loadsigns post_planecrash ch01_fueltruck" ),
		new( "chapter_2", new( -11896, 5656, 2640 ), -35, Early + "ch02_bikermoment ch02_bikers ch02_firealley " +
			"ch02_fueltruck ch02_hearse ch02_resourceguy ch02_collins postch01 ch01_removesign post_planecrash package_force" ),
		new( "chapter_3", new( 23249, -21601, 625 ), 75, Middle + "ch03_wh ch3_barrier ch0304 sm17 sm17_food ch3_floor" ),
		new( "chapter_4", new( -5203, -22788, 1190 ), 88, Open +
			"pre05_1 pre05_2 prech6 tosunset cmty_garagedoor ch04camp ch04_elecpanels ch04_pt1 ch0304 sm17 sm17_guns" ),
		new( "chapter_5", new( -1050, 14546, 1361 ), -22, Late + "ch05_freecars ch5_sun1car ch5_suncar so_sb_ch05 pre05_1 pre05_2 prech6 sm55_no_rv" ),
		new( "chapter_5_aftermath", new( -7152, 13612, 2047 ), -46, Late + "ch5_deadcar ch05_deadcars ch5_dead1 so_sb_ch05 prech6 post05" ),
		new( "chapter_6", new( -11558, 8283, 3179 ), 20, Late + "ch6 so_sb_ch06 post05" ),
		new( "chapter_7", new( 15274, 567, 1547 ), -86, Late + "so_sb_ch07 ch07_siege ch07 post05 ch6 ch08_harvest" ),
		new( "episode_1", new( 10413, -8186, 1359 ), -60, "dlc_ep1 dlc_ep1_taxico dlc_ep1_apcs dlcep1m dlcep1sz", 1 ),
		new( "episode_2", new( 13222, -17571, 857 ), -104, "dlc_ep2_bld dlc_ep2 dlc_ep2_com dlc_ep2_med dlc_ep2_pos dlc_ep2_sch " +
			"dlc_ep2_sfz dlc_ep2_trp dlc_ep2_wep dlc_ep2_eow", 2 ),
		new( "episode_3", new( 261, 16713, 939 ), 87, "ep3_collect ep3_tlive", 3 ),
		new( "episode_3_aftermath", new( -4871, 9388, 2031 ), -91, "ep3_tdead ep3_collect ep3_tbody", 3 ),
		new( "episode_4", new( -3753, 14147, 1673 ), -43, "dlc_ep4_lab dlc_ep4 dlc_ep4_bik dlc_ep4_bld dlc_ep4_cor dlc_ep4_van " +
			"dlc_ep4_nel dlc_ep4_spec ep4_collect ep4_nelson ep4_bodies", 4 ),
		new( "episode_4_aftermath", new( -14076, 13110, 3150 ), 163, "ep4_5_spec dlc_ep4 dlc_ep4_bik dlc_ep4_bld dlc_ep4_cor " +
			"dlc_ep4_eow dlc_ep4_lab ep4_bodies ep4_collect", 4 ),
		new( "str_1", new( -3754, 13260, 1696 ), 158, "str_1player str" ),
		new( "str_2", new( -10250, 18083, 2224 ), 25, "str_2player str" ),
		new( "str_3", new( -10738, 11992, 2663 ), 155, "str_3player str" ),
		new( "str_4", new( -7746, 6116, 2381 ), 55, "str_4player str" ),
		new( "south_almuda_prototype", new( 15510, -16288, 801 ), -54, "almuda almuda_sp gdoor_open", 1 ),
		new( "south_almuda_prototype_str", new( 14912, -19048, 796 ), 84, "almuda almuda_sp almuda_str gdoor_open", 1 )
	];

	// The prototype replaces the entire South Almuda object list. In
	// the retail district only one aircraft can occupy the crash site.
	internal IEnumerable<string> Select( Dictionary<string, List<string>> directory )
	{
		var tags = new List<string> { "base", "collectible", "sp" };
		if ( !Key.StartsWith( "south_almuda_" ) )
		{
			tags.Add( "south_base" );
			tags.Add( Key switch
			{
				"chapter_5" or "chapter_5_aftermath" or "chapter_6" => "plane2",
				"chapter_7" => "plane3",
				_ => "plane1"
			} );
		}
		tags.AddRange( Layers.Split( ' ' ) );
		if ( tags.Any( x => !directory.ContainsKey( x ) ) ) return [];
		return tags.SelectMany( tag => directory[tag] );
	}

	internal static Dictionary<string, List<string>> Index( IEnumerable<string> files )
	{
		var result = new Dictionary<string, List<string>>();
		const string city = "san_paulino";
		const string district = "z_dlc01_prototype_south_almuda";
		foreach ( var path in files.OrderBy( f => f, StringComparer.OrdinalIgnoreCase ) )
		{
			string file = Path.GetFileName( path );
			string name = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
			string key;
			if ( name.StartsWith( district ) ) key = "almuda" + name[district.Length..];
			else if ( name == "cinematics" ) key = name;
			else if ( name == city + "_south_almuda" ) key = "south_base";
			else if ( name.StartsWith( city ) )
			{
				key = name[city.Length..].TrimStart( '_' );
				foreach ( string region in new[] { "central_city", "ingleton", "south_almuda", "sunset_hills", "freeway" } )
				{
					if ( key != region && !key.StartsWith( region + "_" ) ) continue;
					key = key[region.Length..].TrimStart( '_' );
					break;
				}
				if ( key.Length == 0 ) key = "base";
			}
			else continue;
			if ( !result.TryGetValue( key, out var list ) ) result[key] = list = new();
			list.Add( "data/levels/" + file );
		}
		return result;
	}
}
