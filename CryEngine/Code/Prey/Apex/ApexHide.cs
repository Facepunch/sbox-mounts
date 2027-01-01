using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Prey.Formats;
using Prey.Textures;

namespace Prey.Apex;

using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// What all of an Apex is covered with. It's the game's cloth of strands with holes between them, and all of it hangs on sheets that would be black
/// boxes without the holes. This also has the game's own arms, for growing more like them.
/// </summary>
internal static class ApexHide
{
	const string Bumps = "Objects/Characters/Aliens/Phantom/Textures/Phantom_rework2_ddna.dds";

	/// <summary>Strands cut out of one of the game's pictures, with their holes in the last channel. They're wet, and lit from one side. Null if they aren't there.</summary>
	/// <param name="test">How much of it has to be there.</param>
	public static Pixels Strands( Func<string, byte[]> read, string from, float test )
	{
		if ( ApexShape.Strands( DdsFile.Read( read, from, 1024 ), test ) is not { } cut || DdsFile.Read( read, Bumps, 1024 ) is not { Format: DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed } file )
			return null;
		var bumps = Pixels.Surface( file, null, 0 );
		var result = new Pixels( cut.Width, cut.Height );
		var sun = Vector3.Normalize( new Vector3( -0.5f, -0.35f, 0.75f ) );
		var half = Vector3.Normalize( sun + Vector3.UnitZ );
		for ( int y = 0; y < result.Height; y++ )
		{
			for ( int x = 0; x < result.Width; x++ )
			{
				Vector3 Way( int a, int b )
				{
					int at = (b % bumps.Height * bumps.Width + a % bumps.Width) * 4;
					return new Vector3( bumps.Data[at], bumps.Data[at + 1], bumps.Data[at + 2] ) / 127.5f - Vector3.One;
				}
				float u = (x + 0.5f) * bumps.Width / result.Width, v = (y + 0.5f) * bumps.Height / result.Height;
				int left = (int)u, top = (int)v;
				var normal = Vector3.Normalize( Vector3.Lerp( Vector3.Lerp( Way( left, top ), Way( left + 1, top ), u - left ), Vector3.Lerp( Way( left, top + 1 ), Way( left + 1, top + 1 ), u - left ), v - top ) );
				int its = (y * cut.Width + x) * 4, to = its;
				// Its edges are round
				float edge = cut.Data[its] / 158f, lit = MathF.Max( Vector3.Dot( normal, sun ), 0 ) / sun.Z, wet = MathF.Pow( MathF.Max( Vector3.Dot( normal, half ), 0 ), 40 ), steep = 1 - normal.Z;
				float all = (0.17f * lit * lit + 0.9f * MathF.Pow( steep, 0.8f ) * lit) * edge * edge * edge + 0.12f * wet;
				(result.Data[to], result.Data[to + 1], result.Data[to + 2], result.Data[to + 3]) = (ToByte( all * 0.92f ), ToByte( all * 0.98f ), ToByte( all * 1.08f ), cut.Data[its + 3]);
			}
		}
		return result;
	}

	/// <summary>
	/// The web of its gold on those strands: how much there is of it is in the last channel. What shines there is the light that goes over the gold of its body.
	/// </summary>
	public static Pixels Web( Pixels strands, Pixels nerves )
	{
		var result = new Pixels( strands.Width, strands.Height );
		for ( int y = 0; y < result.Height; y++ )
		{
			for ( int x = 0; x < result.Width; x++ )
			{
				int to = (y * result.Width + x) * 4, u = x * nerves.Width / result.Width, v = y * nerves.Height / result.Height;
				// Only its brightest lines: its body is black but for its throat, and so are its arms but for these
				float there = nerves.Data[(v * nerves.Width + u) * 4 + 3] / 255f, its = Math.Clamp( (there - 0.45f) * 2, 0, 1 );
				result.Data[to] = result.Data[to + 1] = result.Data[to + 2] = 255;
				result.Data[to + 3] = strands.Data[to + 3] >= 128 ? ToByte( its ) : (byte)0;
			}
		}
		return result;
	}

	static byte ToByte( float x ) => (byte)(Math.Clamp( x, 0, 1 ) * 255 + 0.5f);

	/// <summary>One of the game's shapes made straight: how far along it each corner is, up to 1, and how far to its two sides, as a part of its length.</summary>
	public sealed record Limb( Vector3[] Places, Vector3[] Normals, Vector2[] Uvs, int[] Indices );

	/// <summary>One of its arms, which is five that are wound around each other, and each of those.</summary>
	public sealed record Limbs( Limb Arm, Limb[] Strands );

	public static Limbs Read( ShapeRecording recording )
	{
		if ( recording.Shapes.Count < 6 )
			return null;
		// They stand up straight before they move
		static Limb One( ShapeRecording recording, IEnumerable<ShapeRecording.Shape> shapes )
		{
			var places = new List<Vector3>();
			var uvs = new List<Vector2>();
			var indices = new List<int>();
			foreach ( var shape in shapes )
			{
				var its = new Vector3[shape.Corners];
				recording.At( shape, 0, its );
				indices.AddRange( shape.Indices.Select( x => x + places.Count ).ToArray() );
				places.AddRange( its );
				uvs.AddRange( shape.Uvs );
			}
			return Straighten( places.ToArray(), uvs.ToArray(), indices.ToArray(), Vector3.UnitY );
		}
		var arm = recording.Shapes.Skip( 1 ).Take( 5 ).ToArray();
		return new( One( recording, arm ), arm.Select( x => One( recording, new[] { x } ) ).ToArray() );
	}

	static Limb Straighten( Vector3[] places, Vector2[] uvs, int[] indices, Vector3 way )
	{
		const int slices = 14;
		float least = places.Min( x => Vector3.Dot( x, way ) ), length = places.Max( x => Vector3.Dot( x, way ) ) - least;
		float Along( Vector3 at ) => (Vector3.Dot( at, way ) - least) / length;
		// Its middle, which may be bent
		var middles = new Vector3[slices];
		var counts = new int[slices];
		foreach ( var place in places )
		{
			int slice = Math.Min( (int)(Along( place ) * slices), slices - 1 );
			middles[slice] += place;
			counts[slice]++;
		}
		for ( int i = 0; i < slices; i++ )
			middles[i] = counts[i] > 0 ? middles[i] / counts[i] : i > 0 ? middles[i - 1] : places[0];
		for ( int n = 0; n < 3; n++ )
			middles = middles.Select( ( x, i ) => (middles[Math.Max( i - 1, 0 )] + x * 2 + middles[Math.Min( i + 1, slices - 1 )]) / 4 ).ToArray();
		var side = Vector3.Normalize( Vector3.Cross( way, Vector3.UnitZ ) );
		var up = Vector3.Cross( way, side );

		var normals = new Vector3[places.Length];
		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			var normal = Vector3.Cross( places[indices[i + 1]] - places[indices[i]], places[indices[i + 2]] - places[indices[i]] );
			for ( int c = 0; c < 3; c++ )
				normals[indices[i + c]] += normal;
		}
		Vector3 Turned( Vector3 x ) => new( Vector3.Dot( x, way ), Vector3.Dot( x, side ), Vector3.Dot( x, up ) );
		var straight = new Vector3[places.Length];
		for ( int i = 0; i < places.Length; i++ )
		{
			float along = Along( places[i] ), at = Math.Clamp( along * slices - 0.5f, 0, slices - 1.001f );
			var off = Turned( places[i] - Vector3.Lerp( middles[(int)at], middles[(int)at + 1], at - (int)at ) ) / length;
			straight[i] = off with { X = along };
			normals[i] = normals[i].LengthSquared() > 1e-8f ? Vector3.Normalize( Turned( normals[i] ) ) : Vector3.UnitZ;
			if ( normals[i].Y * off.Y + normals[i].Z * off.Z < 0 )
				normals[i] = -normals[i];
		}
		return new( straight, normals, uvs, indices );
	}
}
