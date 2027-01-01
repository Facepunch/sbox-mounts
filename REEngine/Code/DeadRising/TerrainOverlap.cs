using System;
using System.Collections.Generic;
using System.Linq;
using Instance = REEngine.DeadRising.SceneFile.Instance;

namespace REEngine.DeadRising;

// Adjacent scenes can contain the same wall in two different terrain
// meshes. Only compare geometry in the same coordinate system and only
// trim the supplementary mesh. Offsets map to the surviving corners
// of each cut face, or an empty array for a complete duplicate.
internal sealed class TerrainOverlap( MapSource source )
{
	readonly Dictionary<string, Dictionary<int, Vector3[]>> cuts = new();

	internal bool TryGet( string path, out Dictionary<int, Vector3[]> offsets ) => cuts.TryGetValue( path, out offsets );

	// Source coordinates are in metres. Allow two millimetres of export
	// error, including a change in winding or in the first corner.
	const float Tolerance = 0.002f;

	readonly record struct Face( Vector3 A, Vector3 B, Vector3 C )
	{
		internal Vector3 Normal => Vector3.Cross( B - A, C - A ).Normal;
		internal BBox Bounds => new( Vector3.Min( A, Vector3.Min( B, C ) ), Vector3.Max( A, Vector3.Max( B, C ) ) );
		internal Vector3 Center => (A + B + C) / 3;

		internal bool Matches( Face other )
		{
			static bool Near( Vector3 a, Vector3 b ) => (a - b).LengthSquared <= Tolerance * Tolerance;
			bool Pair( Vector3 b, Vector3 c ) => Near( other.B, b ) && Near( other.C, c ) || Near( other.C, b ) && Near( other.B, c );
			return Near( other.A, A ) && Pair( B, C ) || Near( other.A, B ) && Pair( A, C ) || Near( other.A, C ) && Pair( A, B );
		}
	}

	// The road, garage and rooftop use different triangulations on
	// opposite sides of scene boundaries. Only compare opaque sections
	// of the same surface. The rooftop has two finishes and a border.
	static string Surface( string material ) => material switch
	{
		"M_100_135_FloorA_A_Default" or "M_100_135_FloorB_A_Default" or "M_100_135_PartA_A_Default" => "roof",
		"M_700_700_RoadB_A_Default" or "M_700_700_WallB_A_Default" or "M_100_127_Ceiling_A_Default" => material,
		_ => null
	};

	// Snap intersections within a quarter millimetre of an edge to
	// avoid slivers when the model is converted to inches.
	const float EdgeTolerance = 0.00025f;

	// Work in barycentric coordinates of the incoming face. Each edge
	// splits a convex polygon in two. Keep the outside piece and pass
	// the inside on to the next edge. Only discard the intersection.
	static bool Subtract( List<List<Vector3>> pieces, int index, Vector3[] edges )
	{
		static float Distance( Vector3 w, Vector3 edge )
		{
			float d = Vector3.Dot( w, edge );
			return MathF.Abs( d ) < EdgeTolerance ? 0 : d;
		}

		var inside = pieces[index];
		int start = pieces.Count;
		foreach ( var edge in edges )
		{
			bool enters = false;
			var next = new List<Vector3>();
			var outside = new List<Vector3>();
			var a = inside[^1];
			float da = Distance( a, edge );
			foreach ( var b in inside )
			{
				float db = Distance( b, edge );
				if ( da * db < 0 )
				{
					var hit = Vector3.Lerp( a, b, da / (da - db) );
					next.Add( hit );
					outside.Add( hit );
				}
				if ( db > 0 ) enters = true;
				if ( db >= 0 ) next.Add( b );
				if ( db <= 0 ) outside.Add( b );
				a = b;
				da = db;
			}
			if ( !enters || next.Count < 3 )
			{
				pieces.RemoveRange( start, pieces.Count - start );
				return false;
			}
			if ( outside.Count >= 3 ) pieces.Add( outside );
			inside = next;
		}
		pieces.RemoveAt( index );
		return true;
	}

	static Vector3[] Clip( Face face, List<Face> masks )
	{
		var normal = face.Normal;
		var bounds = face.Bounds.Grow( Tolerance );
		bool OnPlane( Vector3 p ) => MathF.Abs( Vector3.Dot( p - face.A, normal ) ) <= Tolerance;
		Vector3 Edge( Vector3 a, Vector3 b )
		{
			var axis = Vector3.Cross( normal, b - a ).Normal;
			return new( Vector3.Dot( face.A - a, axis ), Vector3.Dot( face.B - a, axis ), Vector3.Dot( face.C - a, axis ) );
		}

		bool changed = false;
		List<List<Vector3>> pieces = null;
		foreach ( var mask in masks )
		{
			if ( !bounds.Overlaps( mask.Bounds ) || Vector3.Dot( normal, mask.Normal ) < 0.9999f ) continue;
			if ( !OnPlane( mask.A ) || !OnPlane( mask.B ) || !OnPlane( mask.C ) ) continue;
			pieces ??= [[new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 )]];
			Vector3[] edges = [Edge( mask.A, mask.B ), Edge( mask.B, mask.C ), Edge( mask.C, mask.A )];
			for ( int i = pieces.Count - 1; i >= 0; --i )
				changed |= Subtract( pieces, i, edges );
			if ( pieces.Count == 0 ) return [];
			// Leave the original intact if the cut becomes too complex.
			if ( pieces.Count > 64 ) return null;
		}
		if ( !changed ) return null;

		Vector3 Point( Vector3 w ) => (face.B - face.A) * w.y + (face.C - face.A) * w.z;

		var result = new List<Vector3>();
		foreach ( var piece in pieces )
			for ( int i = 2; i < piece.Count; i++ )
			{
				var a = Point( piece[0] );
				var b = Point( piece[i - 1] ) - a;
				var c = Point( piece[i] ) - a;
				float extent = MathF.Max( (c - b).Length, MathF.Max( b.Length, c.Length ) );
				if ( Vector3.Dot( Vector3.Cross( b, c ), normal ) <= extent * EdgeTolerance ) continue;
				result.Add( piece[0] );
				result.Add( piece[i - 1] );
				result.Add( piece[i] );
			}
		return result.ToArray();
	}

	sealed class Index
	{
		readonly Dictionary<(int, int, int), int> cells = new();
		readonly List<(Face Face, int Previous)> entries = new();

		static int Cell( float value ) => (int)MathF.Floor( value * 10 );

		internal void Add( Face face )
		{
			var p = face.Center;
			var key = (Cell( p.x ), Cell( p.y ), Cell( p.z ));
			entries.Add( (face, cells.GetValueOrDefault( key )) );
			cells[key] = entries.Count;
		}

		internal bool Contains( Face face )
		{
			var low = face.Center - Vector3.One * Tolerance;
			var high = face.Center + Vector3.One * Tolerance;
			for ( int x = Cell( low.x ); x <= Cell( high.x ); ++x )
				for ( int y = Cell( low.y ); y <= Cell( high.y ); ++y )
					for ( int z = Cell( low.z ); z <= Cell( high.z ); ++z )
					{
						for ( int i = cells.GetValueOrDefault( (x, y, z) ); i > 0; i = entries[i - 1].Previous )
							if ( face.Matches( entries[i - 1].Face ) ) return true;
					}
			return false;
		}
	}

	AssetData Read( string path ) => new( source.Read( path + ".240424828" ) );

	static BBox Bounds( AssetData file )
	{
		var bounds = MapPlacement.MeshBounds( file );
		return new BBox( bounds.Mins / MapPlacement.Inches, bounds.Maxs / MapPlacement.Inches ).Grow( Tolerance );
	}

	static IEnumerable<(int Offset, Face Face, string Surface)> Faces( AssetData file )
	{
		var mesh = new ItemMesh( file, true );
		foreach ( var section in mesh.Sections )
		{
			var surface = Surface( section.Material );
			Vector3 Point( int offset ) => MapPlacement.Vector( file.Bytes,
				mesh.Positions + 12 * (section.Vertex + file.U16( offset )) );
			for ( int i = section.Index; i < section.Index + 2 * section.Count; i += 6 )
				yield return (i, new Face( Point( i ), Point( i + 2 ), Point( i + 4 ) ), surface);
		}
	}

	internal void Compare( IEnumerable<Instance> previous, List<Instance> additions )
	{
		static bool Terrain( Instance i ) => i.Path.EndsWith( "_terrain.mesh" );
		var incoming = additions.Where( Terrain ).ToLookup( i => i.Placement );
		var redundant = new HashSet<Instance>();
		foreach ( var group in previous.Where( Terrain ).GroupBy( i => i.Placement ) )
		{
			if ( !incoming.Contains( group.Key ) ) continue;
			var existing = new Index();
			var layers = new Dictionary<string, List<Face>>();
			var neighbors = incoming[group.Key].ToDictionary( i => i, i => Bounds( Read( i.Path ) ) );
			var range = BBox.FromPoints( neighbors.Values.SelectMany( b => new[] { b.Mins, b.Maxs } ) );
			var regions = new List<BBox>();
			foreach ( var item in group )
			{
				var file = Read( item.Path );
				var bounds = Bounds( file );
				if ( !neighbors.Values.Any( b => b.Overlaps( bounds ) ) ) continue;
				regions.Add( bounds );
				foreach ( var entry in Faces( file ) )
				{
					if ( range.Contains( entry.Face.A ) ) existing.Add( entry.Face );
					if ( entry.Surface is null ) continue;
					if ( !layers.TryGetValue( entry.Surface, out var masks ) ) layers[entry.Surface] = masks = [];
					masks.Add( entry.Face );
				}
			}
			foreach ( var (item, bounds) in neighbors )
			{
				if ( !regions.Any( b => b.Overlaps( bounds ) ) ) continue;
				var trimmed = new Dictionary<int, Vector3[]>();
				int count = 0;
				foreach ( var entry in Faces( Read( item.Path ) ) )
				{
					if ( existing.Contains( entry.Face ) ) trimmed[entry.Offset] = [];
					else if ( entry.Surface is not null && layers.TryGetValue( entry.Surface, out var masks ) &&
						Clip( entry.Face, masks ) is { } corners ) trimmed[entry.Offset] = corners;
					count++;
				}
				if ( trimmed.Count == count && trimmed.Values.All( v => v.Length == 0 ) ) redundant.Add( item );
				else if ( trimmed.Count > 0 ) cuts[item.Path] = trimmed;
			}
		}
		additions.RemoveAll( redundant.Contains );
	}
}
