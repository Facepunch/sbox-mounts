using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace Prey.Formats;

using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// A recording of shapes that change in ways no skeleton could, corner by corner (.cax). Every tenth frame of it is whole, and only those are
/// read: what's between them goes smoothly from one to the next.
/// </summary>
internal sealed class ShapeRecording
{
	public sealed class Shape
	{
		public string Name { get; init; }
		public int[] Indices { get; internal set; }
		public int Corners { get; init; }

		/// <summary>Where on its picture each corner is.</summary>
		public Vector2[] Uvs { get; internal set; }

		/// <summary>Where the corners are, for each whole frame, as parts of the box that they're all in.</summary>
		internal readonly List<ushort[]> Frames = new();
		internal Vector3 Least, Size;
		internal ushort[] Hints;
	}

	public List<Shape> Shapes { get; } = new();

	/// <summary>When each of the whole frames is, in seconds.</summary>
	public List<float> Times { get; } = new();

	const int Header = 0x42, FrameSize = 20;

	static byte[] Unpack( byte[] data, ref int at )
	{
		int size = BitConverter.ToInt32( data, at ), packed = BitConverter.ToInt32( data, at + 4 );
		var result = new byte[size];
		using var stream = new DeflateStream( new MemoryStream( data, at + 8, packed ), CompressionMode.Decompress );
		int done = 0;
		while ( done < size && stream.Read( result, done, size - done ) is > 0 and var got )
			done += got;
		at += 8 + packed;
		return done == size ? result : throw new InvalidDataException( "A recorded shape ends too soon" );
	}

	static ushort[] Shorts( byte[] data, ref int at, int count )
	{
		var result = new ushort[count];
		Buffer.BlockCopy( data, at, result, 0, count * 2 );
		at += count * 2;
		return result;
	}

	public static ShapeRecording Read( byte[] data )
	{
		if ( data is null || data.Length < Header || BitConverter.ToUInt64( data, 0 ) != 0x4548434143584143 || BitConverter.ToUInt16( data, 0x18 ) != 1 )
			return null;
		var result = new ShapeRecording();
		int frames = BitConverter.ToInt32( data, 0x1e ), at = Header + frames * FrameSize;
		// First what hangs on what, which is nothing that moves in those that are of use here
		Unpack( data, ref at );
		var shapes = Unpack( data, ref at );
		at = 4;
		for ( int i = BitConverter.ToInt32( shapes, 0 ); i > 0; i-- )
		{
			int materials = BitConverter.ToUInt16( shapes, at + 6 ), name = BitConverter.ToInt32( shapes, at + 40 );
			float Number( int which ) => BitConverter.ToSingle( shapes, at + 16 + which * 4 );
			var least = new Vector3( Number( 0 ), Number( 1 ), Number( 2 ) );
			// Only those with nothing but triangles, and places in a picture, that stay the same
			if ( shapes[at] != 5 || shapes[at + 1] != 10 || materials != 1 )
				return null;
			result.Shapes.Add( new Shape
			{
				Name = System.Text.Encoding.UTF8.GetString( shapes, at + 52, Math.Max( name - 1, 0 ) ), Corners = BitConverter.ToInt32( shapes, at + 8 ),
				Least = least, Size = new Vector3( Number( 3 ), Number( 4 ), Number( 5 ) ) - least
			} );
			at += 52 + name + materials * 2;
		}
		foreach ( var shape in result.Shapes )
		{
			int count = BitConverter.ToInt32( shapes, at );
			at += 4;
			shape.Indices = Array.ConvertAll( Shorts( shapes, ref at, count ), x => (int)x );
			shape.Uvs = new Vector2[shape.Corners];
			for ( int i = 0; i < shape.Corners; i++, at += 4 )
				shape.Uvs[i] = new Vector2( BitConverter.ToInt16( shapes, at ), BitConverter.ToInt16( shapes, at + 2 ) ) / 512;
			count = BitConverter.ToInt32( shapes, at );
			at += 4;
			shape.Hints = Shorts( shapes, ref at, count );
		}

		for ( int i = 0; i < frames; i++ )
		{
			int its = Header + i * FrameSize;
			if ( BitConverter.ToInt32( data, its ) != 0 )
				continue;
			int from = (int)BitConverter.ToInt64( data, its + 8 );
			result.Times.Add( BitConverter.ToSingle( data, its + 16 ) );
			var frame = Unpack( data, ref from );
			at = 32;
			foreach ( var shape in result.Shapes )
			{
				at += 32;
				shape.Frames.Add( Places( shape, Shorts( frame, ref at, shape.Corners * 3 ) ) );
				// Which way they face is after that
				at = (at + 15 & ~15) + shape.Corners * 8;
				at = at + 15 & ~15;
			}
		}
		return result;
	}

	/// <summary>Each corner is written as how far it is from where those of the triangle beside it would have it.</summary>
	static ushort[] Places( Shape shape, ushort[] off )
	{
		int hint = 0;
		for ( int i = 0; i < shape.Corners; i++ )
		{
			int a = shape.Hints[hint++], b = 0, c = 0;
			bool alone = a == 0xffff;
			if ( !alone )
				(b, c) = (shape.Hints[hint++], shape.Hints[hint++]);
			for ( int k = 0; k < 3; k++ )
			{
				int near = alone ? i > 0 ? off[(i - 1) * 3 + k] : 0 : off[(i - a) * 3 + k] + off[(i - b) * 3 + k] - off[(i - c) * 3 + k];
				off[i * 3 + k] = (ushort)(off[i * 3 + k] + near);
			}
		}
		return off;
	}

	public float Length => Times.Count > 0 ? Times[^1] : 0;

	/// <summary>Where the corners of a shape are at some time.</summary>
	public void At( Shape shape, float time, Span<Vector3> to )
	{
		int last = Times.Count - 1, first = 0;
		time = Math.Clamp( time, Times[0], Times[last] );
		while ( first < last - 1 && Times[first + 1] <= time )
			first++;
		float t = last == 0 ? 0 : (time - Times[first]) / (Times[first + 1] - Times[first]);
		// A smooth way through four of them
		float a = ((2 - t) * t - 1) * t / 2, b = ((3 * t - 5) * t * t + 2) / 2, c = ((4 - 3 * t) * t + 1) * t / 2, d = (t - 1) * t * t / 2;
		var (p, q, r, s) = (shape.Frames[Math.Max( first - 1, 0 )], shape.Frames[first], shape.Frames[Math.Min( first + 1, last )], shape.Frames[Math.Min( first + 2, last )]);
		var size = shape.Size / 65535;
		for ( int i = 0, k = 0; i < shape.Corners; i++, k += 3 )
		{
			to[i] = shape.Least + size * new Vector3(
				p[k] * a + q[k] * b + r[k] * c + s[k] * d, p[k + 1] * a + q[k + 1] * b + r[k + 1] * c + s[k + 1] * d, p[k + 2] * a + q[k + 2] * b + r[k + 2] * c + s[k + 2] * d );
		}
	}
}
