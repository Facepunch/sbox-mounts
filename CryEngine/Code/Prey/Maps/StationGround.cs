using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey.Maps;

/// <summary>The earth and the pools of the Arboretum. The other areas have nothing that grows.</summary>
internal static class StationGround
{
	/// <summary>How many of the game's squares go into one model each way, and how many times finer they're cut.</summary>
	const int Squares = 8, Finer = 4;

	/// <summary>Has models made of an area's ground and water, and gives where they go in the area's own space, in metres.</summary>
	public static IEnumerable<(ModelKey Model, Numerics.Vector3 At, bool Solid)> Make( StationModels models, LevelFile level, CryXml data, string area )
	{
		foreach ( var (pool, i) in level.Pools.Select( ( x, i ) => (x.Outline, i) ).Where( x => x.Outline.Length > 2 ) )
		{
			var vertices = pool.Select( x => Make( x - pool[0], Numerics.Vector3.UnitZ, x ) ).ToArray();
			// Its corners go around one way or the other
			float turn = 0;
			for ( int k = 0, j = pool.Length - 1; k < pool.Length; j = k++ )
				turn += pool[j].X * pool[k].Y - pool[k].X * pool[j].Y;
			var indices = Enumerable.Range( 1, pool.Length - 2 ).SelectMany( k => turn > 0 ? new[] { 0, k, k + 1 } : new[] { 0, k + 1, k } ).ToArray();
			var key = new ModelKey( $"{area}|pool_{i}", StationMaterials.Water );
			models.Provide( key, vertices, indices, false );
			yield return (key, pool[0], false);
		}

		if ( level.Ground is null || level.Plants.Count == 0 )
			yield break;

		var kinds = (data.Child( "SurfaceTypes" )?.Children ?? new()).Select( x => models.Materials.Find( x["DetailMaterial"], null ) ).ToArray();
		// The rest of it are hills that nobody gets to see
		int Edge( Func<LevelFile.Plant, float> along, float part, int more )
		{
			var sorted = level.Plants.Select( along ).OrderBy( x => x ).ToArray();
			return Math.Clamp( (int)(sorted[(int)((sorted.Length - 1) * part)] / level.GroundUnit) + more, 0, level.GroundSize - 2 );
		}
		int left = Edge( x => x.Position.X, 0.02f, -6 ), right = Edge( x => x.Position.X, 0.98f, 8 ), near = Edge( x => x.Position.Y, 0.02f, -6 ), far = Edge( x => x.Position.Y, 0.98f, 8 );
		for ( int y = near; y < far; y += Squares )
		{
			for ( int x = left; x < right; x += Squares )
			{
				var origin = new Numerics.Vector3( x, y, 0 ) * level.GroundUnit;
				foreach ( var (kind, vertices, indices) in Patch( level, x, y, origin, kinds.Length ) )
				{
					if ( kinds[kind] is not { } material )
						continue;
					var key = new ModelKey( $"{area}|ground_{x}_{y}_{kind}", material );
					models.Provide( key, vertices, indices, true );
					yield return (key, origin, true);
				}
			}
		}
	}

	static StationModels.Vertex Make( Numerics.Vector3 at, Numerics.Vector3 normal, Numerics.Vector3 cover ) => new()
	{
		Position = Space.Point( at ),
		Normal = Space.Direction( normal ),
		Tangent = new Vector4( Space.Direction( Numerics.Vector3.UnitX ), 1 ),
		TexCoord = new Vector4( cover.X, cover.Y, 0, 0 ),
		Color = new Color32( 255, 255, 255, 255 ),
	};

	/// <summary>A piece of ground, apart for each thing it's made of. Where two of those meet is somewhat ragged.</summary>
	static IEnumerable<(int Kind, StationModels.Vertex[] Vertices, int[] Indices)> Patch( LevelFile level, int left, int near, Numerics.Vector3 origin, int kinds )
	{
		int across = level.GroundSize;
		float unit = level.GroundUnit;
		float High( int x, int y ) => level.Ground[Math.Clamp( y, 0, across - 1 ) * across + Math.Clamp( x, 0, across - 1 )];
		int Raw( int x, int y ) => level.GroundKinds[Math.Clamp( y, 0, across - 1 ) * across + Math.Clamp( x, 0, across - 1 )];
		// Ground of no kind in particular looks like what's next to it
		int Kind( int x, int y )
		{
			int its = Raw( x, y );
			for ( int far = 1; its == LevelFile.AnyGround && far < 8; far++ )
				for ( int i = -far; i <= far; i++ )
					foreach ( int next in new[] { Raw( x + i, y - far ), Raw( x + i, y + far ), Raw( x - far, y + i ), Raw( x + far, y + i ) } )
						if ( its == LevelFile.AnyGround && next < kinds )
							its = next;
			return its == LevelFile.AnyGround ? 0 : its;
		}
		Numerics.Vector3 Upright( int x, int y ) => new( High( x - 1, y ) - High( x + 1, y ), High( x, y - 1 ) - High( x, y + 1 ), 2 * unit );

		var made = new Dictionary<int, (List<StationModels.Vertex> Vertices, List<int> Indices, Dictionary<(int, int), int> Known)>();
		var weights = new float[kinds];
		for ( int y = near; y < near + Squares; y++ )
		{
			for ( int x = left; x < left + Squares; x++ )
			{
				if ( Kind( x, y ) >= kinds )
					continue;
				for ( int fy = 0; fy < Finer; fy++ )
				{
					for ( int fx = 0; fx < Finer; fx++ )
					{
						Array.Clear( weights );
						float u = (fx + 0.5f) / Finer, v = (fy + 0.5f) / Finer;
						foreach ( var (cx, cy, share) in new[] { (x, y, (1 - u) * (1 - v)), (x + 1, y, u * (1 - v)), (x, y + 1, (1 - u) * v), (x + 1, y + 1, u * v) } )
						{
							if ( Kind( cx, cy ) is var its && its < kinds )
								weights[its] += share;
						}
						int most = Kind( x, y );
						float best = 0;
						for ( int k = 0; k < kinds; k++ )
						{
							float worth = weights[k] <= 0 ? 0 : weights[k] + 0.35f * Noise( x * Finer + fx, y * Finer + fy, k );
							if ( worth > best )
								(most, best) = (k, worth);
						}

						if ( !made.TryGetValue( most, out var part ) )
							made[most] = part = (new(), new(), new());
						int Corner( int gx, int gy )
						{
							var key = (x * Finer + gx, y * Finer + gy);
							if ( part.Known.TryGetValue( key, out int known ) )
								return known;
							float s = (float)gx / Finer, t = (float)gy / Finer;
							float height = (High( x, y ) * (1 - s) + High( x + 1, y ) * s) * (1 - t) + (High( x, y + 1 ) * (1 - s) + High( x + 1, y + 1 ) * s) * t;
							var normal = (Upright( x, y ) * (1 - s) + Upright( x + 1, y ) * s) * (1 - t) + (Upright( x, y + 1 ) * (1 - s) + Upright( x + 1, y + 1 ) * s) * t;
							var at = new Numerics.Vector3( (x + s) * unit, (y + t) * unit, height );
							part.Vertices.Add( StationGround.Make( at - origin, Numerics.Vector3.Normalize( normal ), at ) );
							return part.Known[key] = part.Vertices.Count - 1;
						}
						int a = Corner( fx, fy ), b = Corner( fx + 1, fy ), c = Corner( fx + 1, fy + 1 ), d = Corner( fx, fy + 1 );
						part.Indices.AddRange( new[] { a, b, c, a, c, d } );
					}
				}
			}
		}
		return made.Select( x => (x.Key, x.Value.Vertices.ToArray(), x.Value.Indices.ToArray()) );
	}

	static float Noise( int x, int y, int z )
	{
		uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647);
		h = (h ^ (h >> 13)) * 1274126177;
		return ((h ^ (h >> 16)) & 0xffff) / 65535f;
	}
}
