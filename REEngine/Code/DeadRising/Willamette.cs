using System;
using System.Collections.Generic;
using System.IO;

namespace REEngine.DeadRising;

// Only entry points and player starts are needed up front. Discover each
// area's geometry from its scene graph when Sandbox opens that scene.
internal sealed record Willamette( string Stage, string Name, Vector3 Start, float Yaw, bool Alternate = false )
{
	internal string Root => $"scene/location/stage{Stage[0]}/s{Stage}/scn_s{Stage}.scn";

	// These location scenes share a coordinate system and many of
	// their placements. A short event set needs the rest of the room.
	internal IEnumerable<Willamette> Surroundings()
	{
		string[] stages = Stage switch
		{
			"140" or "804" or "806" => ["100"],
			"803" => ["135"],
			"807" => ["600"],
			"808" => ["136"],
			"701" => ["805"],
			"400" or "500" or "501" or "809" => ["400", "501", "500"],
			"b00" or "b01" or "b02" or "b03" => ["b00", "b01", "b02", "b03"],
			"135" or "231" => ["135", "231"],
			_ => []
		};
		foreach ( var stage in stages )
		{
			if ( stage == Stage ) continue;
			var other = Array.Find( Areas, a => a.Stage == stage );
			yield return other with { Alternate = Alternate && stage is "400" or "501" };
		}
	}

	internal static IEnumerable<Willamette> Layouts()
	{
		foreach ( var area in Areas )
		{
			yield return area;
			// These areas have matching pairs of standard and alternate
			// placement tables. Never draw the two layouts over each other.
			if ( area.Stage is "100" or "136" or "200" or "230" or "231" or "300" or "400" or "401" or
				"501" or "503" or "504" or "600" or "601" or "700" or "900" or "a00" )
				yield return area with { Name = area.Name + "_alternate", Alternate = true };
		}
	}

	internal static readonly Willamette[] Areas =
	[
		new( "100", "entrance_plaza", new( 7394, 4246, 24 ), -5 ),
		new( "135", "heliport", new( 8096, 6088, 567 ), -90 ),
		new( "136", "security_room", new( 9908, 5178, 321 ), 85 ),
		new( "138", "stage_138", new( 9908, 5178, 321 ), 85 ),
		new( "140", "stage_140", new( 10859, 4331, 331 ), -90 ),
		new( "200", "paradise_plaza", new( -1227, 5470, 18 ), -133 ),
		new( "230", "warehouse", new( 3097, 7382, 24 ), -31 ),
		new( "231", "rooftop", new( 4122, 7374, 331 ), 0 ),
		new( "300", "wonderland_plaza", new( -3978, -6895, 203 ), 50 ),
		new( "400", "north_plaza", new( -4249, -7106, 203 ), -172 ),
		new( "401", "carlitos_hideout", new( -7650, -104, 368 ), -158 ),
		new( "500", "grocery_store", new( -9237, -8235, 213 ), -20 ),
		new( "501", "crislips_hardware", new( -6108, 2221, 221 ), -14 ),
		new( "503", "cinema", new( -4508, 4660, 18 ), -90 ),
		new( "504", "cultists_hideout", new( -4554, 3399, 24 ), -23 ),
		new( "600", "maintenance_tunnels", new( -1183, -2187, -299 ), 180 ),
		new( "601", "meat_processing_area", new( -10709, -9961, -94 ), -68 ),
		new( "700", "leisure_park", new( 265, 66, 16 ), 90 ),
		new( "701", "parking_lot", new( -5118, -8771, 24 ), -131 ),
		new( "800", "stage_800", new( -83500, -10750, 2105 ), -169 ),
		new( "801", "stage_801", new( -824, 910, 441 ), -152 ),
		new( "802", "stage_802", new( 20068, -130707, 31 ), 61 ),
		new( "803", "stage_803", new( 9724, 4944, 608 ), 58 ),
		new( "804", "stage_804", new( 10731, 4826, 24 ), -66 ),
		new( "805", "stage_805", new( -4252, -6277, 16 ), 78 ),
		new( "806", "stage_806", new( 6030, 4593, 24 ), 157 ),
		new( "807", "stage_807", new( -9666, -9577, -102 ), 50 ),
		new( "808", "stage_808", new( 8997, 5791, 380 ), 100 ),
		new( "809", "stage_809", new( -7500, -6153, 221 ), -96 ),
		new( "900", "alfresca_plaza", new( 5547, -115, 24 ), -45 ),
		new( "a00", "food_court", new( 4215, -5144, 6 ), 11 ),
		new( "b00", "bomb_shelter_a", new( -4084, 14, -803 ), -98 ),
		new( "b01", "bomb_shelter_b", new( -8080, -72, -960 ), 177 ),
		new( "b02", "bomb_shelter_c", new( -15561, 3, -2031 ), -170 ),
		new( "b03", "construction_site", new( -20323, 6331, -2109 ), -5 ),
	];
}

internal sealed class MapSource( PakArchive pak, Func<string, Stream> open )
{
	readonly Dictionary<string, Dictionary<string, ItemMaterials.Surface>> materials = new();

	internal bool Has( string path ) => pak.Find( "natives/stm/" + path, out _ );

	internal byte[] Read( string path )
	{
		if ( !pak.Find( "natives/stm/" + path, out var entry ) )
			throw new InvalidDataException( $"Missing scenery resource {path}" );
		return entry.Read( open );
	}

	internal Dictionary<string, ItemMaterials.Surface> Surfaces( string path )
	{
		if ( !materials.TryGetValue( path, out var set ) )
			materials[path] = set = ItemMaterials.ReadSurfaces( new AssetData( Read( path + ".40" ) ) );
		return set;
	}

	internal byte[] Texture( string name )
	{
		// The base bank contains the resident mips. Do not pull thousands
		// of full-resolution streaming entries into memory at map load.
		if ( !pak.Find( $"natives/stm/{name}.tex.240606151", out var file ) &&
			!ItemCatalog.FindTexture( pak, name, out file ) )
			throw new InvalidDataException( $"Missing scenery texture {name}" );
		return file.Read( open );
	}

	internal IEnumerable<SceneFile> Scenes( Willamette area )
	{
		var visited = new HashSet<string>();
		var pending = new Stack<string>();
		pending.Push( area.Root );
		while ( pending.TryPop( out var path ) )
		{
			if ( !visited.Add( path ) ) continue;
			if ( path.EndsWith( "_brokentower.scn" ) && !area.Alternate ||
				path.EndsWith( "_normaltower.scn" ) && area.Alternate ) continue;
			if ( visited.Count > 1024 ) throw new InvalidDataException( "Too many linked scenes." );
			var scene = new SceneFile( Read( path + ".21" ) );
			foreach ( var child in scene.Children ) pending.Push( child );
			yield return scene;
		}
	}
}
