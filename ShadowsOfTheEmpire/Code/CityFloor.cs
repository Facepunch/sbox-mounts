using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// The level owns the packed collision faces. Runtime transforms and the
	// previous region belong to the caller. No player or scene references here.
	internal CityFloors BuildCityFloors( Region[] regions )
	{
		Require( regions.Length is > 0 and <= 256 );
		var rows = new CityFloorRow[regions.Length];
		var triangles = new List<SewerTriangle>();
		var patches = new List<CityFloorPatch>();
		var adjacent = new List<int>();
		foreach ( var r in regions )
		{
			// 466280, 4662B0. +BC is independent of the tag 7 visibility list.
			Require( Big( r.Address + 180 ) == (r.Id == 0 ? 0 : regions[r.Id - 1].Address - objectOrigin) );
			adjacent.Clear();
			for ( int p = r.Address + 184; Big( p ) != 0; p += 4 )
			{
				int address = Payload( Big( p ), 52 );
				int id = Big( address - 4 );
				Require( (uint)id < regions.Length && regions[id].Address == address && adjacent.Count < regions.Length );
				adjacent.Add( id );
			}
			int start = patches.Count;
			foreach ( int record in GeometryFor( r, 1 ) ) Append( new Part( record, Basis.Identity ) );
			int split = patches.Count;
			int flags = Big( r.Address + 12 );
			if ( (flags & 1) != 0 )
			{
				// 49E6EA. Transform the probe into the current mover pose.
				Require( r.Value( 17 ) != 0 );
				foreach ( var part in MovingParts( r, out _, 15 ) ) Append( part );
			}
			float ceiling = BitConverter.Int32BitsToSingle( r.Value( 5 ) );
			Require( float.IsFinite( ceiling ) );
			rows[r.Id] = new( ceiling, adjacent.ToArray(), Bounds( start, split ), Bounds( split, patches.Count ) );
		}
		return new CityFloors( rows, patches.ToArray() );

		// Store one conservative XY range per static or translated group.
		// Degenerate halves can pass the original winding test outside
		// their vertices. Keep those groups on the exact path.
		FloorRange Bounds( int begin, int end )
		{
			float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
			for ( int i = begin; i < end; ++i )
			{
				var patch = patches[i];
				var (a, b, c) = (patch.Face.A, patch.Face.B, patch.Face.C);
				if ( Flat( a, b, c ) || patch.Fourth != a && Flat( b, patch.Fourth, c ) )
					return new( begin, end, float.MinValue, float.MinValue, float.MaxValue, float.MaxValue );
				Add( a ); Add( b ); Add( c ); Add( patch.Fourth );
			}
			return new( begin, end, x0, y0, x1, y1 );

			static bool Flat( Vector3 a, Vector3 b, Vector3 c ) =>
				((double)b.x - a.x) * ((double)c.y - a.y) == ((double)b.y - a.y) * ((double)c.x - a.x);
			void Add( Vector3 p )
			{
				x0 = Math.Min( x0, p.x ); y0 = Math.Min( y0, p.y );
				x1 = Math.Max( x1, p.x ); y1 = Math.Max( y1, p.y );
			}
		}

		void Append( Part part )
		{
			// Reuse the PC indexed collision stream, not display vertices.
			triangles.Clear();
			ContactTriangles( part, triangles );
			bool quad = (Word( Record( part.Record ) + 24 ) >> 16) == 4;
			for ( int i = 0; i < triangles.Count; i++ )
			{
				var first = triangles[i];
				var second = quad ? triangles[++i] : default;
				var normal = Plane( first );
				var origin = first.A;
				// 46BFDF..46C09E. Both halves use the same A-B-D plane.
				if ( Math.Abs( normal.z ) < .001f && quad )
				{
					normal = Plane( second );
					origin = second.A;
				}
				if ( Math.Abs( normal.z ) >= .001f )
					patches.Add( new( first, quad ? second.B : first.A, normal, normal.Dot( origin ) ) );
			}
		}

		static Vector3 Plane( SewerTriangle face )
		{
			var normal = Vector3.Cross( face.B - face.A, face.C - face.B );
			return normal.LengthSquared == 0 ? Vector3.Zero : normal.Normal;
		}
	}

	internal readonly record struct FloorRange( int Begin, int End, float MinX, float MinY, float MaxX, float MaxY );
	internal readonly record struct CityFloorRow( float Ceiling, int[] Adjacent, FloorRange Fixed, FloorRange Moving );
	internal readonly record struct CityFloorPatch( SewerTriangle Face, Vector3 Fourth, Vector3 Normal, float Offset )
	{
		// 496CD0 and 496E00 accept either winding and shared edges.
		static bool Inside( Vector3 a, Vector3 b, Vector3 c, Vector3 p )
		{
			static double Side( Vector3 a, Vector3 b, Vector3 p ) =>
				((double)b.x - a.x) * ((double)p.y - a.y) - ((double)b.y - a.y) * ((double)p.x - a.x);
			double x = Side( a, b, p ), y = Side( b, c, p ), z = Side( c, a, p );
			return (x >= 0 && y >= 0 && z >= 0) || (x <= 0 && y <= 0 && z <= 0);
		}

		internal float Test( Vector3 p, float best )
		{
			if ( !Inside( Face.A, Face.B, Face.C, p ) &&
				(Fourth == Face.A || !Inside( Face.B, Fourth, Face.C, p )) ) return best;
			float height = (float)((Offset - (double)Normal.x * p.x - (double)Normal.y * p.y) / Normal.z);
			return height < p.z && height > best ? height : best;
		}
	}

	internal sealed class CityFloors( CityFloorRow[] rows, CityFloorPatch[] patches )
	{
		internal int Count => rows.Length;

		// 44AACB, 44AD09, 49FB10, 44B04C. The upper sphere has a
		// stance-dependent center. Only a strict penetration clips it.
		internal float Limit( int region, float feet, float duck )
		{
			float top = rows[region].Ceiling;
			float center = (float)(feet + 4.3) - duck * 10;
			return top != 0 && center + 2.5 > top ? (float)(top - 2.5 - 4.3) + duck * 10 : feet;
		}

		// 46AF30 mode 2 keeps the highest face strictly below the probe.
		float Below( Vector3 point, in FloorRange range )
		{
			if ( point.x < range.MinX || point.x > range.MaxX || point.y < range.MinY || point.y > range.MaxY ) return -600;
			float height = -600;
			for ( int i = range.Begin; i < range.End; i++ ) height = patches[i].Test( point, height );
			return height;
		}

		internal float Height( int region, Vector3 point, Component[] surfaces )
		{
			ref readonly var row = ref rows[region];
			float z = Below( point, row.Fixed );
			if ( row.Moving.Begin == row.Moving.End || !surfaces[region].IsValid() ) return z;
			var at = surfaces[region].LocalPosition / PcMeshes.Scale;
			float local = Below( surfaces[region].LocalRotation.Inverse * (point - at), row.Moving );
			return local > -200 ? Math.Max( z, local + at.z ) : z;
		}

		// 449132 and 49EB60. Test prior ownership before any other floor.
		// Keep first ties in authored adjacency order, then descending ID.
		internal int Find( Vector3 localFeet, int previous, Component[] surfaces )
		{
			Vector3 p = localFeet / PcMeshes.Scale;
			p.z += 4.5f;
			int found = -1;
			float best = -2000;
			if ( (uint)previous < rows.Length )
			{
				if ( Height( previous, p, surfaces ) > -200 ) return previous;
				foreach ( int id in rows[previous].Adjacent )
				{
					float h = Height( id, p, surfaces );
					if ( h > -200 && h < p.z && h > best ) { found = id; best = h; }
				}
				if ( found >= 0 ) return found;
			}
			for ( int id = rows.Length - 1; id >= 0; --id )
			{
				float h = Height( id, p, surfaces );
				if ( h > -200 && Math.Abs( h - p.z ) < Math.Abs( best - p.z ) )
				{
					found = id;
					best = h;
				}
			}
			return found;
		}
	}
}
