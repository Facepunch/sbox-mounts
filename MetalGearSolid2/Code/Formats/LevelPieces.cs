using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>
/// A walkable level = a stage's core architecture pieces, "&lt;stage&gt;" or "&lt;stage&gt;&lt;digits&gt;" (e.g. w01d0, w01d1, w01d2),
/// combined into one mesh. Doors, breakables, lights and "_stage_" cutscene copies stay separate props.
/// Each piece is stored re-centred; it goes back to its stage position by its .kms origin, plus any offset the stage
/// script gives it (<see cref="StageProps.LevelPlacements"/>).
/// </summary>
public static class LevelPieces
{
	public static IReadOnlyList<string> For( IFileSource fs, string stageId )
	{
		if ( !TankerStages.IsTanker( stageId ) || !fs.DirectoryExists( FileIndex.ModelDir ) ) return Array.Empty<string>();
		var core = new Regex( "^" + Regex.Escape( stageId ) + @"[0-9]*\.cmdl$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );
		return fs.FindFiles( FileIndex.ModelDir, "*.cmdl", false )
			.Where( p => core.IsMatch( p[(p.LastIndexOf( '/' ) + 1)..] ) )
			.Select( p => $"{FileIndex.ModelDir}/{p[(p.LastIndexOf( '/' ) + 1)..]}" )
			.OrderBy( p => p, StringComparer.Ordinal )
			.ToList();
	}

	/// <summary>The stage's pieces at their stage positions, combined. Unreadable pieces are reported and skipped.</summary>
	public static CmdlMesh Load( IFileSource fs, string stageId, TextureCatalog catalog, Action<string>? warn = null )
	{
		var parts = new List<CmdlMesh>();
		var placed = StageProps.LevelPlacements( fs, stageId );
		foreach ( var p in For( fs, stageId ) )
		{
			try
			{
				var mesh = ModelLoader.Load( fs, p, catalog, warn );
				var origin = ModelLoader.Origin( fs, p, warn );
				// Once at its origin, or wherever the stage script puts it (w03a repeats its corridor piece three times).
				foreach ( var at in placed.TryGetValue( p, out var list ) ? list : new List<Vector3> { Vector3.Zero } )
					parts.Add( Translate( mesh, origin + at ) );
			}
			catch ( Exception e ) { warn?.Invoke( $"Level {stageId}: skipping piece {p}: {e.Message}" ); }
		}
		return Combine( parts );
	}

	/// <summary>A copy of <paramref name="m"/> moved by <paramref name="by"/>.</summary>
	public static CmdlMesh Translate( CmdlMesh m, Vector3 by ) =>
		by == Vector3.Zero ? m : m with { Positions = m.Positions.Select( p => p + by ).ToArray(), BoundsMin = m.BoundsMin + by, BoundsMax = m.BoundsMax + by };

	/// <summary>Concatenates meshes: vertices appended, indices and submesh ranges offset.</summary>
	public static CmdlMesh Combine( IReadOnlyCollection<CmdlMesh> parts )
	{
		var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>();
		var idx = new List<int>(); var subs = new List<CmdlSubmesh>();
		Vector3 min = new( float.MaxValue ), max = new( float.MinValue );
		foreach ( var p in parts )
		{
			int vBase = pos.Count, iBase = idx.Count;
			pos.AddRange( p.Positions ); nrm.AddRange( p.Normals ); uv.AddRange( p.Uvs );
			idx.AddRange( p.Indices.Select( i => i + vBase ) );
			subs.AddRange( p.Submeshes.Select( s => s with { IndexStart = s.IndexStart + iBase } ) );
			min = Vector3.Min( min, p.BoundsMin ); max = Vector3.Max( max, p.BoundsMax );
		}
		if ( parts.Count == 0 ) { min = Vector3.Zero; max = Vector3.Zero; }
		return new CmdlMesh( pos.ToArray(), nrm.ToArray(), uv.ToArray(), idx.ToArray(), subs.ToArray(), min, max );
	}

	/// <summary>Headroom a player needs above a spawn floor, in inches.</summary>
	const float Headroom = 80f;

	/// <summary>
	/// Where to start a player on a level, in s&amp;box space: just above the centre of the largest upward-facing
	/// triangle (of visible groups) with <see cref="Headroom"/> clear above it. Null when there is none.
	/// With <paramref name="floorY"/> (MGS2 mm, see <see cref="StageProps.FloorHeight"/>), floors within 50 mm of that
	/// height come first. <paramref name="obstacles"/> (MGS2 space, e.g. <see cref="StageProps.WorldMesh"/>) also
	/// block headroom. Floors within <see cref="KeepAway"/> of any of <paramref name="people"/> (MGS2 mm, at their
	/// feet; soldiers) are passed over, so a player doesn't start shoulder to shoulder with one.
	/// With <paramref name="walkable"/> (MGS2 mm: route points, soldier starts, item boxes; see
	/// <see cref="StageProps.WalkablePoints"/>), a spot on a floor on or around one of them comes before any other floor:
	/// the biggest floor alone can be a roof, or the gap between two rooms' walls. Those spots also keep
	/// <see cref="WallGap"/> from walls.
	/// </summary>
	public static Vector3? FindSpawn( CmdlMesh level, float? floorY = null, CmdlMesh? obstacles = null, IReadOnlyList<Vector3>? people = null,
		IReadOnlyList<Vector3>? walkable = null )
	{
		var near = ( people ?? Array.Empty<Vector3>() ).Select( Units.ToSbox ).ToArray();
		var op = obstacles is null ? Array.Empty<Vector3>() : obstacles.Positions.Select( Units.ToSbox ).ToArray();
		var oidx = obstacles is null ? Array.Empty<int>() : MeshFixups.VisibleIndices( obstacles.Indices, obstacles.Submeshes );
		var p = new Vector3[level.Positions.Length];
		for ( int i = 0; i < p.Length; i++ ) p[i] = Units.ToSbox( level.Positions[i] );
		var idx = MeshFixups.VisibleIndices( MeshFixups.RenderIndices( level.Indices ), level.Submeshes );

		var floors = new List<(float Area, Vector3 Centre)>();
		for ( int t = 0; t + 2 < idx.Length; t += 3 )
		{
			var a = p[idx[t]]; var b = p[idx[t + 1]]; var c = p[idx[t + 2]];
			var cross = Vector3.Cross( b - a, c - a );
			float len = cross.Length();
			if ( len < 1e-3f || cross.Z / len < 0.9f ) continue;   // rendered winding: cross points out of the visible side
			floors.Add( (len / 2, (a + b + c) / 3) );
		}

		if ( walkable is { Count: > 0 } && NearWalkable( walkable ) is { } nearby ) return nearby;

		if ( floorY is { } y )
		{
			float z = Units.ToSbox( new Vector3( 0, y, 0 ) ).Z, tolerance = 50 * Units.Scale;
			if ( Pick( floors.Where( f => MathF.Abs( f.Centre.Z - z ) <= tolerance ) ) is { } at ) return at;
		}
		return Pick( floors );

		Vector3? Pick( IEnumerable<(float Area, Vector3 Centre)> candidates )
		{
			foreach ( var f in candidates.OrderByDescending( f => f.Area ).Take( 200 ) )
				if ( !Crowded( f.Centre ) && !Blocked( f.Centre, p, idx ) && !Blocked( f.Centre, op, oidx ) ) return f.Centre + new Vector3( 0, 0, 8 );
			return null;
		}

		Vector3? NearWalkable( IReadOnlyList<Vector3> points )
		{
			// Up-facing floor triangles with their area; spots on and around each walkable point, landed on the floor
			// under them within a step's height. Bigger floors first, then the point itself before its rings.
			var tris = new List<(Vector3 A, Vector3 B, Vector3 C, float Area)>();
			for ( int t = 0; t + 2 < idx.Length; t += 3 )
			{
				var a = p[idx[t]]; var b = p[idx[t + 1]]; var c = p[idx[t + 2]];
				var cross = Vector3.Cross( b - a, c - a );
				float len = cross.Length();
				if ( len < 1e-3f || cross.Z / len < 0.9f ) continue;
				tris.Add( (a, b, c, len / 2) );
			}
			var spots = new List<(Vector3 At, float Area, int Ring)>();
			foreach ( var w in points.Select( Units.ToSbox ) )
				for ( int ring = 0; ring < SpawnRings.Length; ring++ )
					for ( int k = 0; k < (ring == 0 ? 1 : 8); k++ )
					{
						float r = SpawnRings[ring] * Units.Scale, ang = k * MathF.PI / 4;
						float x = w.X + r * MathF.Cos( ang ), yy = w.Y + r * MathF.Sin( ang );
						foreach ( var f in tris )
							if ( HeightAt( f.A, f.B, f.C, x, yy ) is { } z && MathF.Abs( z - w.Z ) <= WalkStep * Units.Scale )
								spots.Add( (new Vector3( x, yy, z ), f.Area, ring) );
					}
			foreach ( var s in spots.OrderBy( s => s.Ring ).ThenByDescending( s => s.Area ) )
				if ( !Crowded( s.At ) && !Blocked( s.At, p, idx ) && !Blocked( s.At, op, oidx ) && !Walled( s.At, p, idx ) && !Walled( s.At, op, oidx ) )
					return s.At + new Vector3( 0, 0, 8 );
			return null;
		}

		bool Crowded( Vector3 at ) => near.Any( n => MathF.Abs( n.Z - at.Z ) < KeepAway * Units.Scale
			&& new Vector2( n.X - at.X, n.Y - at.Y ).Length() < KeepAway * Units.Scale );
	}

	/// <summary>Rings (mm) around a walkable point where a spawn is tried: the point, then around it.</summary>
	static readonly float[] SpawnRings = { 0, 1500, 3000 };

	/// <summary>How far across (mm) a spawn can be from the walkable point it was found by.</summary>
	public const float WalkReach = 3000;

	/// <summary>How far up or down (mm) a floor can be from a walkable point and still count as its floor.</summary>
	public const float WalkStep = 600;

	/// <summary>Height of triangle abc at (x, y), or null when (x, y) is outside it.</summary>
	static float? HeightAt( Vector3 a, Vector3 b, Vector3 c, float x, float y )
	{
		float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
		if ( MathF.Abs( d ) < 1e-6f ) return null;
		float u = ((b.Y - c.Y) * (x - c.X) + (c.X - b.X) * (y - c.Y)) / d;
		float v = ((c.Y - a.Y) * (x - c.X) + (a.X - c.X) * (y - c.Y)) / d;
		if ( u < 0 || v < 0 || u + v > 1 ) return null;
		return u * a.Z + v * b.Z + (1 - u - v) * c.Z;
	}

	/// <summary>How far (mm) below the bottom of the whole map a body has fallen out of it: overboard, or through a gap.</summary>
	public const float FallDepth = 10000;

	/// <summary>
	/// The height (mm, MGS2 Y) below which a body has left the map: <see cref="FallDepth"/> under the lowest point of
	/// <paramref name="everything"/> (level and props together), so no drop between floors reaches it. Null when empty.
	/// </summary>
	public static float? FallLimit( CmdlMesh everything ) =>
		everything.Positions.Length == 0 ? null : everything.Positions.Min( p => p.Y ) - FallDepth;

	/// <summary>How far (mm, across and up) a spawn keeps from people.</summary>
	public const float KeepAway = 2000;

	/// <summary>How far (mm) a spawn near a walkable point keeps from walls, at any height up to <see cref="Headroom"/>.</summary>
	public const float WallGap = 500;

	/// <summary>
	/// Whether a wall (any triangle not facing mostly up or down) comes within <see cref="WallGap"/> of a body standing at
	/// <paramref name="at"/>: checked at knee, chest and eye height.
	/// </summary>
	static bool Walled( Vector3 at, Vector3[] p, int[] idx )
	{
		float gap = WallGap * Units.Scale, gap2 = gap * gap;
		for ( int t = 0; t + 2 < idx.Length; t += 3 )
		{
			var a = p[idx[t]]; var b = p[idx[t + 1]]; var c = p[idx[t + 2]];
			// Quick reject on the triangle's box, then the exact distance.
			if ( MathF.Min( a.X, MathF.Min( b.X, c.X ) ) > at.X + gap || MathF.Max( a.X, MathF.Max( b.X, c.X ) ) < at.X - gap ) continue;
			if ( MathF.Min( a.Y, MathF.Min( b.Y, c.Y ) ) > at.Y + gap || MathF.Max( a.Y, MathF.Max( b.Y, c.Y ) ) < at.Y - gap ) continue;
			if ( MathF.Min( a.Z, MathF.Min( b.Z, c.Z ) ) > at.Z + Headroom || MathF.Max( a.Z, MathF.Max( b.Z, c.Z ) ) < at.Z + 10 ) continue;
			var n = Vector3.Cross( b - a, c - a );
			float len = n.Length();
			if ( len < 1e-3f || MathF.Abs( n.Z / len ) > 0.7f ) continue;   // floors, ceilings and steps aren't walls
			foreach ( var h in WallHeights )
				if ( Vector3.DistanceSquared( at + new Vector3( 0, 0, h ), Closest( at + new Vector3( 0, 0, h ), a, b, c ) ) < gap2 ) return true;
		}
		return false;
	}

	static readonly float[] WallHeights = { 20, 40, 64 };

	/// <summary>The point of triangle abc nearest q (Ericson, Real-Time Collision Detection, 5.1.5).</summary>
	static Vector3 Closest( Vector3 q, Vector3 a, Vector3 b, Vector3 c )
	{
		Vector3 ab = b - a, ac = c - a, ap = q - a;
		float d1 = Vector3.Dot( ab, ap ), d2 = Vector3.Dot( ac, ap );
		if ( d1 <= 0 && d2 <= 0 ) return a;
		Vector3 bp = q - b; float d3 = Vector3.Dot( ab, bp ), d4 = Vector3.Dot( ac, bp );
		if ( d3 >= 0 && d4 <= d3 ) return b;
		float vc = d1 * d4 - d3 * d2;
		if ( vc <= 0 && d1 >= 0 && d3 <= 0 ) return a + ab * (d1 / (d1 - d3));
		Vector3 cp = q - c; float d5 = Vector3.Dot( ab, cp ), d6 = Vector3.Dot( ac, cp );
		if ( d6 >= 0 && d5 <= d6 ) return c;
		float vb = d5 * d2 - d1 * d6;
		if ( vb <= 0 && d2 >= 0 && d6 <= 0 ) return a + ac * (d2 / (d2 - d6));
		float va = d3 * d6 - d5 * d4;
		if ( va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0 ) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
		float denom = 1 / (va + vb + vc);
		return a + ab * (vb * denom) + ac * (vc * denom);
	}

	/// <summary>Whether any triangle lies above <paramref name="at"/> within <see cref="Headroom"/>.</summary>
	static bool Blocked( Vector3 at, Vector3[] p, int[] idx )
	{
		for ( int t = 0; t + 2 < idx.Length; t += 3 )
		{
			var a = p[idx[t]]; var b = p[idx[t + 1]]; var c = p[idx[t + 2]];
			// Barycentric test in the XY plane, then the triangle's height at that point.
			float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
			if ( MathF.Abs( d ) < 1e-6f ) continue;
			float u = ((b.Y - c.Y) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Y)) / d;
			float v = ((c.Y - a.Y) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Y)) / d;
			if ( u < 0 || v < 0 || u + v > 1 ) continue;
			float z = u * a.Z + v * b.Z + (1 - u - v) * c.Z;
			if ( z > at.Z + 1 && z < at.Z + Headroom ) return true;
		}
		return false;
	}
}
