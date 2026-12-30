using System;
using System.Collections.Generic;
using System.Linq;
using Instance = REEngine.DeadRising.SceneFile.Instance;

namespace REEngine.DeadRising;

// Adjacent scenes can contain the same wall in two different terrain
// meshes. Only compare geometry in the same coordinate system and only
// remove whole matching triangles from the supplementary mesh.
internal sealed class TerrainOverlap( MapSource source )
{
	readonly Dictionary<string, HashSet<int>> cuts = new();

	internal bool TryGet( string path, out HashSet<int> offsets ) => cuts.TryGetValue( path, out offsets );

	// Source coordinates are in metres. Allow two millimetres of export
	// error, including a change in winding or in the first corner.
	const float Tolerance = 0.002f;

	readonly record struct Face( Vector3 A, Vector3 B, Vector3 C )
	{
		internal Vector3 Center => (A + B + C) / 3;

		internal bool Matches( Face other )
		{
			static bool Near( Vector3 a, Vector3 b ) => (a - b).LengthSquared <= Tolerance * Tolerance;
			bool Pair( Vector3 b, Vector3 c ) => Near( other.B, b ) && Near( other.C, c ) || Near( other.C, b ) && Near( other.B, c );
			return Near( other.A, A ) && Pair( B, C ) || Near( other.A, B ) && Pair( A, C ) || Near( other.A, C ) && Pair( A, B );
		}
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

	static IEnumerable<(int Offset, Face Face)> Faces( AssetData file )
	{
		var mesh = new ItemMesh( file, true );
		foreach ( var section in mesh.Sections )
		{
			Vector3 Point( int offset ) => MapPlacement.Vector( file.Bytes,
				mesh.Positions + 12 * (section.Vertex + file.U16( offset )) );
			for ( int i = section.Index; i < section.Index + 2 * section.Count; i += 6 )
				yield return (i, new Face( Point( i ), Point( i + 2 ), Point( i + 4 ) ));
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
					if ( range.Contains( entry.Face.A ) ) existing.Add( entry.Face );
			}
			foreach ( var (item, bounds) in neighbors )
			{
				if ( !regions.Any( b => b.Overlaps( bounds ) ) ) continue;
				var removed = new HashSet<int>();
				int count = 0;
				foreach ( var entry in Faces( Read( item.Path ) ) )
				{
					if ( existing.Contains( entry.Face ) ) removed.Add( entry.Offset );
					count++;
				}
				if ( removed.Count == count ) redundant.Add( item );
				else if ( removed.Count > 0 ) cuts[item.Path] = removed;
			}
		}
		additions.RemoveAll( redundant.Contains );
	}
}
