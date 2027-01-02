using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class MapObjects( MapSource source, Willamette area )
{
	const string Prefix = "scene/userdata/itemlayout/itl_itemlayout";
	const string Suffix = "_ud.user";
	readonly HashSet<string> files = new();
	readonly Dictionary<string, List<MapPlacement>> placed = new();

	internal void Include( SceneFile scene ) => files.UnionWith( scene.Layouts );

	void FindRoomTables()
	{
		// A few event tables are named for the room without a direct SCN
		// reference. Look up their numbered entries in the same archive.
		var rooms = new HashSet<string>();
		foreach ( var path in files )
		{
			if ( !path.StartsWith( Prefix ) || !path.EndsWith( Suffix ) ) continue;
			var room = path[Prefix.Length..^Suffix.Length].TrimEnd( 's' );
			if ( room.Length == 3 ) rooms.Add( room );
		}
		foreach ( var room in rooms )
		{
			for ( int i = 0; i < 256; ++i )
			{
				string id = $"{room}_{i:x3}";
				// Two lists retain their old room numbers. Use the areas
				// containing their world positions.
				if ( id is "111_04c" or "404_0b6" ) continue;
				string path = Prefix + id + Suffix;
				if ( source.Has( path + ".3" ) ) files.Add( path );
			}
		}
		if ( rooms.Contains( "319" ) ) files.Add( Prefix + "111_04c" + Suffix );
		if ( rooms.Contains( "a03" ) ) files.Add( Prefix + "404_0b6" + Suffix );
	}

	bool IncludeTable( string path )
	{
		if ( !path.StartsWith( Prefix ) || !path.EndsWith( Suffix ) ) return true;
		var id = path[Prefix.Length..^Suffix.Length];
		if ( id == "402_0a3" ) return !area.Alternate;
		if ( id == "402_0b7" ) return area.Alternate;
		if ( id.EndsWith( 's' ) && files.Contains( Prefix + id[..^1] + Suffix ) ) return area.Alternate;
		return !area.Alternate || !files.Contains( Prefix + id + "s" + Suffix );
	}

	bool Repeated( SceneFile.Instance instance )
	{
		if ( !placed.TryGetValue( instance.Path, out var list ) ) placed[instance.Path] = list = new();
		var name = Path.GetFileNameWithoutExtension( instance.Path );
		bool door = name.StartsWith( "om010d" ) || name.StartsWith( "om010f" ) ||
			name.StartsWith( "om0116" ) || name.StartsWith( "om0121" ) || name.StartsWith( "om0145" );
		float radius = door ? 3.25f : name.StartsWith( "om009" ) ? 1.5f : 0.55f;
		var next = instance.Placement;
		foreach ( var other in list )
		{
			if ( other.Position.Distance( next.Position ) >= radius ) continue;
			if ( door || (Vector3.Dot( next.X.Normal, other.X.Normal ) > 0.96f &&
				Vector3.Dot( next.Z.Normal, other.Z.Normal ) > 0.96f) ) return true;
		}
		list.Add( next );
		return false;
	}

	IEnumerable<ObjectLayout> Rows()
	{
		FindRoomTables();
		var schedule = new Dictionary<ObjectLayout, int>();
		foreach ( var path in files.OrderBy( p => p, StringComparer.Ordinal ) )
		{
			if ( !IncludeTable( path ) ) continue;
			foreach ( var row in ObjectLayout.Read( source.Read( path + ".3" ) ) )
			{
				if ( path.Contains( "/modellayout/" ) )
				{
					schedule[row] = schedule.GetValueOrDefault( row ) + 1;
					continue;
				}

				if ( row.Resource.EndsWith( "/om010f" ) )
				{
					// The alternate plaza starts this door already swung against
					// the adjacent pane. Use the closed pose at the same hinge.
					const string closed = Prefix + "100_050" + Suffix;
					if ( path == Prefix + "100_000s" + Suffix && files.Contains( closed ) ) continue;

					// A second placement floats four inches above the floor
					// inside the fixed wall by the exit sign.
					if ( path == closed && row.Placement.Position.z > 2 ) continue;
				}

				// The cinema event list repeats lockers at the security room's
				// coordinates. A plaza table has markers far below the floor.
				if ( path.EndsWith( "itl_503_ev_ud.user" ) && row.Resource.EndsWith( "/om0121" ) ) continue;
				if ( path.EndsWith( "itl_itemlayout200_0d0_ud.user" ) && row.Resource.EndsWith( "/om013e" ) &&
					row.Placement.Position.z < -28 * MapPlacement.Inches ) continue;
				yield return row;
			}
		}

		// In the tunnels, one truck has two parking positions across the schedules.
		foreach ( var (row, count) in schedule )
		{
			if ( area.Stage == "600" && row.Label == "uvehicleom99" && (count > 1) == area.Alternate ) continue;
			yield return row;
		}
	}

	// Settle static vehicles on their parking surfaces (heights in metres).
	// The same truck can spawn in the upper garage or on the lower service road.
	MapPlacement Place( ObjectLayout row, SceneFile.Instance part )
	{
		var pose = row.Placement.Combine( part.Placement );
		float? floor = area.Stage switch
		{
			"600" when row.Label == "uvehicleom99" => pose.Position.z > -5 * MapPlacement.Inches ? -2.98f : -8f,
			"600" when row.Label == "uvehicleom98" => -7.97f,
			"b02" when row.Label == "uvehicleom9a" => -52f,
			"900" when row.Label == "uvehicleom9d" => 0.06f,
			"100" when row.Label == "uvehicleom9d" => 0f,
			_ => null
		};
		if ( !floor.HasValue ) return pose;

		var data = new AssetData( source.Read( part.Path + ".240424828" ) );
		var bottom = pose.Bounds( MapPlacement.MeshBounds( data ), Vector3.Zero ).Mins.z;
		return pose with { Position = pose.Position + Vector3.Up * (floor.Value * MapPlacement.Inches - bottom) };
	}

	internal IEnumerable<SceneFile.Instance> Read()
	{
		var prefabs = new ItemPrefabs( source );
		foreach ( var row in Rows() )
		{
			foreach ( var part in prefabs.Resolve( row ) )
			{
				var instance = part with
				{
					Placement = Place( row, part ),
					Material = part.Material.Length == 0 ? part.Path[..^5] + ".mdf2" : part.Material
				};
				if ( !Repeated( instance ) ) yield return instance;
			}
		}
	}
}
