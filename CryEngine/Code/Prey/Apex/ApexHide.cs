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
/// What the game's own Apex is covered with. It's one cloth of strands with holes between them, over which gold runs, and all of it hangs on
/// sheets that would be black boxes without the holes.
/// </summary>
internal static class ApexHide
{
	const string Cut = "Objects/Cutscenes/ApexArrival/Textures/Apex_Tentacle_diff.dds", Bumps = "Objects/Characters/Aliens/Phantom/Textures/Phantom_rework2_ddna.dds",
		Gold = "Objects/Characters/Aliens/ApexTentacle/Textures/Apex_Coral_diff.dds";

	/// <summary>How much of that has to be there, and how much more often it's repeated than the rest, both as the game has it.</summary>
	const float Test = 0.5f;
	const int Repeats = 2;

	/// <summary>How fast its gold runs along it and the strands themselves do, in pictures a second.</summary>
	public const float GoldRuns = 0.6f, Crawls = 0.02f;

	/// <summary>The strands that its arms and its trunk are covered with.</summary>
	public static Pixels Strands( Func<string, byte[]> read ) => Strands( read, Cut, Test, Repeats );

	/// <summary>Strands cut out of one of the game's pictures, with their holes in the last channel. They're wet, and lit from one side. Null if they aren't there.</summary>
	/// <param name="test">How much of it has to be there.</param>
	/// <param name="repeats">How often that picture is repeated in this one.</param>
	public static Pixels Strands( Func<string, byte[]> read, string from, float test, int repeats )
	{
		if ( ApexShape.Strands( DdsFile.Read( read, from, 1024 ), test ) is not { } cut || DdsFile.Read( read, Bumps, 1024 ) is not { Format: DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed } file )
			return null;
		var bumps = Pixels.Surface( file, null, 0 );
		var result = new Pixels( cut.Width * repeats, cut.Height * repeats );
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
				int its = (y % cut.Height * cut.Width + x % cut.Width) * 4, to = (y * result.Width + x) * 4;
				// Its edges are round
				float edge = cut.Data[its] / 158f, lit = MathF.Max( Vector3.Dot( normal, sun ), 0 ) / sun.Z, wet = MathF.Pow( MathF.Max( Vector3.Dot( normal, half ), 0 ), 40 ), steep = 1 - normal.Z;
				float all = (0.17f * lit * lit + 0.9f * MathF.Pow( steep, 0.8f ) * lit) * edge * edge * edge + 0.12f * wet;
				(result.Data[to], result.Data[to + 1], result.Data[to + 2], result.Data[to + 3]) = (ToByte( all * 0.92f ), ToByte( all * 0.98f ), ToByte( all * 1.08f ), cut.Data[its + 3]);
			}
		}
		return result;
	}

	/// <summary>The gold that runs over them. Null if it isn't there.</summary>
	public static Pixels Glints( Func<string, byte[]> read )
	{
		if ( Pixels.From( DdsFile.Read( read, Gold, 1024 ) ) is not { } gold )
			return null;
		// The game has it dark, and shines seven times as bright
		for ( int i = 0; i < gold.Data.Length; i += 4 )
		{
			float red = gold.Data[i] / 115f, green = gold.Data[i + 1] / 115f, there = MathF.Pow( Math.Clamp( red, 0, 1 ), 0.8f );
			(gold.Data[i], gold.Data[i + 1], gold.Data[i + 2]) = (ToByte( there ), ToByte( there * Math.Clamp( 0.42f + green * 0.6f, 0, 0.78f ) ), ToByte( there * there * 0.16f ));
		}
		// And its lines are too thin to be seen from as far as this one is
		var wide = new Pixels( gold.Width, gold.Height );
		for ( int i = 0; i < wide.Data.Length; i++ )
		{
			int row = i / (gold.Width * 4) * gold.Width * 4, along = i - row;
			wide.Data[i] = Math.Max( gold.Data[i], Math.Max( gold.Data[row + (along + 4) % (gold.Width * 4)], gold.Data[row + (along + gold.Width * 4 - 4) % (gold.Width * 4)] ) );
		}
		return wide;
	}

	static byte ToByte( float x ) => (byte)(Math.Clamp( x, 0, 1 ) * 255 + 0.5f);

	/// <summary>One of the game's shapes made straight: how far along it each corner is, up to 1, and how far to its two sides, as a part of its length.</summary>
	public sealed record Limb( Vector3[] Places, Vector3[] Normals, Vector2[] Uvs, int[] Indices );

	/// <summary>One of its arms, which is five that are wound around each other, each of those, and all of the body that swims up from afar, its head first.</summary>
	public sealed record Limbs( Limb Arm, Limb[] Strands, Limb Trunk );

	public static Limbs Read( ShapeRecording recording )
	{
		if ( recording.Shapes.Count < 6 )
			return null;
		// They stand up straight before they move, and it's stretched out while it swims
		Limb One( IEnumerable<ShapeRecording.Shape> shapes, float time, Vector3 way )
		{
			var places = new List<Vector3>();
			var uvs = new List<Vector2>();
			var indices = new List<int>();
			foreach ( var shape in shapes )
			{
				var its = new Vector3[shape.Corners];
				recording.At( shape, time, its );
				indices.AddRange( shape.Indices.Select( x => x + places.Count ).ToArray() );
				places.AddRange( its );
				uvs.AddRange( shape.Uvs );
			}
			return Straighten( places.ToArray(), uvs.ToArray(), indices.ToArray(), way );
		}
		var arm = recording.Shapes.Skip( 1 ).Take( 5 ).ToArray();
		return new( One( arm, 0, Vector3.UnitY ), arm.Select( x => One( new[] { x }, 0, Vector3.UnitY ) ).ToArray(), One( recording.Shapes.Take( 1 ), 6.3f, -Vector3.UnitX ) );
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
