using System;
using System.Collections.Generic;
using System.Linq;
using Instance = REEngine.DeadRising.SceneFile.Instance;

namespace REEngine.DeadRising;

internal sealed class MapAssembly( MapSource source )
{
	internal readonly HashSet<Instance> Instances = new();
	internal readonly TerrainOverlap Terrain = new( source );

	HashSet<Instance> Read( Willamette area )
	{
		var objects = new MapObjects( source, area );
		var result = new HashSet<Instance>();
		foreach ( var scene in source.Scenes( area ) )
		{
			objects.Include( scene );
			foreach ( var instance in scene.Models )
			{
				// Reflection proxies, light blockers and occlusion meshes are invisible.
				if ( instance.Path.EndsWith( "_occ.mesh" ) || instance.Path.EndsWith( "_lightblocker.mesh" ) ||
					instance.Path.EndsWith( "/sm_s400_lightbox.mesh" ) || instance.Path.EndsWith( "/sm_s135_ref.mesh" ) ) continue;
				result.Add( instance );
			}
		}
		// The park has a small set of additional numbered garden plots
		// outside the scene links. They are already in world coordinates.
		if ( area.Stage == "700" )
		{
			string[] plots = ["lp_07", "lp_150", "lp_151", "lp_153", "lp_154", "lp_155",
				"lp_156", "lp_157", "lp_159", "lp_160", "lp_161", "wi_08"];
			foreach ( var plot in plots )
			{
				var path = $"environment/location/leisurepark/foliage/foliage_{plot}.fol";
				if ( source.Has( path + ".230913255" ) )
					result.Add( new Instance( path, "", MapPlacement.Identity ) );
			}
		}

		result.UnionWith( objects.Read() );
		if ( area.Stage is "400" or "500" or "501" or "809" ) OpenGroceryStore( result );
		return result;
	}

	// The grocery doors are part of the wall. The event scene has the
	// same entrance with one pair open and the panes and notices built in.
	Instance? groceryEntrance;

	void OpenGroceryStore( HashSet<Instance> room )
	{
		if ( !groceryEntrance.HasValue )
		{
			var plaza = Willamette.Areas.First( a => a.Stage == "809" );
			if ( !source.Has( plaza.Root + ".21" ) ) return;
			groceryEntrance = source.Scenes( plaza ).SelectMany( s => s.Models )
				.FirstOrDefault( i => i.Path.EndsWith( "/sm_809_northplaza_00_terrain.mesh" ) );
		}
		var entrance = groceryEntrance.Value;
		if ( entrance.Path is null ) return;

		var frame = Bounds( entrance );
		room.RemoveWhere( i => i.Path.EndsWith( "/sm_500_500_grocerystore_03_terrain.mesh" ) ||
			(i.Path.Contains( "/sm_gs_glasstype" ) || i.Path.Contains( "/sm_gs_notice" )) &&
			frame.Contains( Bounds( i ).Center ) );
		room.Add( entrance );
	}

	internal void Build( Willamette area )
	{
		Instances.UnionWith( Read( area ) );
		foreach ( var next in area.Surroundings() )
		{
			var room = Read( next );
			var additions = room.Except( Instances ).ToList();

			var previous = Instances.ToLookup( i => i.Path );
			additions.RemoveAll( i => !i.Path.EndsWith( "_terrain.mesh" ) &&
				i.Path.EndsWith( ".mesh" ) && previous[i.Path].Any( p => SameProp( Bounds( p ), Bounds( i ) ) ) );
			Terrain.Compare( Instances.Except( room ), additions );
			Instances.UnionWith( additions );
		}
	}

	readonly Dictionary<string, BBox> bounds = new();

	BBox Bounds( Instance instance )
	{
		if ( !bounds.TryGetValue( instance.Path, out var box ) )
			bounds[instance.Path] = box = MapPlacement.MeshBounds( new AssetData( source.Read( instance.Path + ".240424828" ) ) );
		return instance.Placement.Bounds( box, Vector3.Zero );
	}

	// A lamp or cabinet may move between event sets. Prefer the position
	// in the requested scene, preserving stacks within a single set.
	static bool SameProp( BBox a, BBox b )
	{
		if ( !a.Overlaps( b ) ) return false;
		if ( a.Center.Distance( b.Center ) < 12 ) return true;
		static float Common( float x1, float x2, float y1, float y2 ) =>
			(Math.Min( x2, y2 ) - Math.Max( x1, y1 )) / Math.Max( 0.001f, Math.Min( x2 - x1, y2 - y1 ) );
		return Common( a.Mins.x, a.Maxs.x, b.Mins.x, b.Maxs.x ) *
			Common( a.Mins.y, a.Maxs.y, b.Mins.y, b.Maxs.y ) *
			Common( a.Mins.z, a.Maxs.z, b.Mins.z, b.Maxs.z ) > 0.52f;
	}
}
