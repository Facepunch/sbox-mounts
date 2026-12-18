using System;

namespace Source1.Vtmb;

internal static class BspGeometry
{
	/// <summary>A displacement's base quad, rotated so its first corner is the one nearest the authored start position.</summary>
	internal static void GetDisplacementCorners( BspFile bsp, BspFace face, Span<Vector3> corners )
	{
		Span<Vector3> quad = stackalloc Vector3[4];
		int firstCorner = 0;
		float bestDist = float.MaxValue;
		for ( int i = 0; i < 4; i++ )
		{
			quad[i] = bsp.FaceVertex( face, i );
			float distance = Vector3.DistanceBetween( quad[i], bsp.DispInfos[face.DispInfo].StartPosition );
			if ( distance < bestDist )
			{
				bestDist = distance;
				firstCorner = i;
			}
		}

		for ( int i = 0; i < 4; i++ )
			corners[i] = quad[(i + firstCorner) & 3];
	}

	internal static Vector3 DisplacementBasePosition( ReadOnlySpan<Vector3> corners, float tx, float ty )
	{
		float sx = 1.0f - tx;
		float sy = 1.0f - ty;
		return ty * (sx * corners[1] + tx * corners[2]) + sy * (sx * corners[0] + tx * corners[3]);
	}

	internal static ReadOnlySpan<ushort> DisplacementTriangleTags( BspFile bsp, BspDispInfo disp )
	{
		int side = 1 << disp.Power;
		return bsp.DispTriTags.Length == 0 ? [] : bsp.DispTriTags.AsSpan( disp.DispTriStart, side * side * 2 );
	}

	/// <summary>Source's alternating displacement triangulation, without triangles VBSP tagged as removed.</summary>
	internal static void AddDisplacementIndices( List<int> indices, int vertBase, int size, ReadOnlySpan<ushort> tags )
	{
		int start = indices.Count;
		for ( int y = 0; y < size - 1; y++ )
		{
			for ( int x = 0; x < size - 1; x++ )
			{
				int tl = vertBase + x + y * size;
				int tr = tl + 1;
				int bl = tl + size;
				int br = bl + 1;
				if ( ((x + y) & 1) != 0 )
				{
					indices.Add( bl );
					indices.Add( tl );
					indices.Add( tr );
					indices.Add( bl );
					indices.Add( tr );
					indices.Add( br );
				}
				else
				{
					indices.Add( bl );
					indices.Add( tl );
					indices.Add( br );
					indices.Add( br );
					indices.Add( tl );
					indices.Add( tr );
				}
			}
		}

		const int DISPTRI_TAG_REMOVE = 1 << 5;
		int write = start;
		for ( int triangle = 0; triangle < tags.Length; triangle++ )
		{
			if ( (tags[triangle] & DISPTRI_TAG_REMOVE) != 0 )
				continue;
			int read = start + triangle * 3;
			indices[write++] = indices[read];
			indices[write++] = indices[read + 1];
			indices[write++] = indices[read + 2];
		}

		if ( !tags.IsEmpty )
			indices.RemoveRange( write, indices.Count - write );
	}

	internal static bool IsRenderable( BspFile bsp, BspFace face )
	{
		if ( face.TexInfo == -1 )
			return false;
		ref var info = ref bsp.TexInfos[face.TexInfo];
		const int hiddenFlags = BspSurfaceFlags.Sky2D | BspSurfaceFlags.Sky | BspSurfaceFlags.Trigger | BspSurfaceFlags.NoDraw
			| BspSurfaceFlags.Hint | BspSurfaceFlags.Skip;
		return info.TexData != -1 && (info.Flags & hiddenFlags) == 0;
	}

	internal static readonly string[] DefaultLightstyles =
	[
		"m",
		"mmnmmommommnonmmonqnmmo",
		"abcdefghijklmnopqrstuvwxyzyxwvutsrqponmlkjihgfedcba",
		"mmmmmaaaaammmmmaaaaaabcdefgabcdefg",
		"mamamamamama",
		"jklmnopqrstuvwxyzyxwvutsrqponmlkj",
		"nmonqnmomnmomomno",
		"mmmaaaabcdefgmmmmaaaammmaamm",
		"mmmaaammmaaammmabcdefaaaammmmabcdefmmmaaaa",
		"aaaaaaaazzzzzzzz",
		"mmamammmmammamamaaamammma",
		"abcdefghijklmnopqrrqponmlkjihgfedcba"
	];

	/// <summary>
	/// The pattern each light style starts with. Styles 1-11 animate; 32 and up are switchable lights, held at their
	/// authored pattern unless spawned off (<c>CLight::Spawn</c>: <c>START_OFF</c> gives <c>"a"</c>).
	/// </summary>
	internal static string[] BuildLightstylePatterns( BspFile bsp )
	{
		var patterns = new string[LightmapCodec.StyleCount];
		DefaultLightstyles.CopyTo( patterns, 0 );
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.ClassName is not ("light" or "light_spot" or "light_environment") || string.IsNullOrEmpty( entity.Get( "targetname" ) ) )
				continue;
			int style = entity.Integer( "style" );
			if ( style < 32 || style >= patterns.Length )
				continue;
			string pattern = entity.Get( "pattern" );
			patterns[style] = (entity.Integer( "spawnflags" ) & 1) != 0 ? "a" : string.IsNullOrEmpty( pattern ) ? "m" : pattern;
		}

		return patterns;
	}

	/// <summary>
	/// The named lights a map can switch, with the pattern each shows when on (<c>CLight::InputTurnOn</c>: its
	/// <c>pattern</c>, or <c>"m"</c>).
	/// </summary>
	internal static IEnumerable<(string Name, int Style, string OnPattern)> LightSwitches( BspFile bsp )
	{
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.ClassName is not ("light" or "light_spot" or "light_environment") )
				continue;
			string name = entity.Get( "targetname" );
			int style = entity.Integer( "style" );
			if ( string.IsNullOrEmpty( name ) || style < 32 || style >= LightmapCodec.StyleCount )
				continue;
			string pattern = entity.Get( "pattern" );
			yield return (name, style, string.IsNullOrEmpty( pattern ) ? "m" : pattern);
		}
	}
}
