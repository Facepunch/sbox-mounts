using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>Values at some frames, with everything between them worked out.</summary>
public sealed class AnimKeys<T>( int[] frames, T[] values ) where T : struct
{
	public int Count => values.Length;
	public T this[int index] => values[index];

	/// <summary>The two values around a frame and how far it is from the first to the second.</summary>
	public (T From, T To, float Share) At( float frame )
	{
		int next = Array.FindIndex( frames, x => x > frame );
		if ( next == 0 ) return (values[0], values[0], 0);
		if ( next < 0 ) return (values[^1], values[^1], 0);
		return (values[next - 1], values[next], (frame - frames[next - 1]) / (frames[next] - frames[next - 1]));
	}
}

/// <summary>How one bone moves.</summary>
/// <param name="Rotations">By its parent, instead of its own. Null if it doesn't turn.</param>
/// <param name="Offsets">What's added to its own offset. Null if it stays there.</param>
public sealed record AnimTrack( string Bone, AnimKeys<Quat> Rotations, AnimKeys<Vec3> Offsets )
{
	public Quat RotationAt( float frame )
	{
		var (a, b, share) = Rotations.At( frame );
		float sign = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W < 0 ? -share : share, rest = 1 - share;
		float x = a.X * rest + b.X * sign, y = a.Y * rest + b.Y * sign, z = a.Z * rest + b.Z * sign, w = a.W * rest + b.W * sign;
		float size = MathF.Sqrt( x * x + y * y + z * z + w * w );
		return size > 0 ? new( x / size, y / size, z / size, w / size ) : Quat.Identity;
	}

	public Vec3 OffsetAt( float frame )
	{
		var (a, b, share) = Offsets.At( frame );
		return a * (1 - share) + b * share;
	}
}

/// <summary>One of the game's animations.</summary>
public sealed class GameAnimation : IGameClip
{
	const int Version = 14, SmallFrames = 256;

	public string Name { get; private init; }
	public bool Looping { get; private init; }
	public float FrameRate { get; private init; }
	/// <summary>The number of the last frame, which is the same as the first when it goes round.</summary>
	public int LastFrame { get; private init; }
	public AnimTrack[] Tracks { get; private init; }
	/// <summary>Things that happen on the way, such as steps, in seconds.</summary>
	public (string Name, float Time)[] Notes { get; private init; }
	(string Name, float Time)[] IGameClip.Moments => Notes;
	AnimKeys<Vec3> _way;
	/// <summary>Where the whole body has got to by some time, from where it began.</summary>
	public Vec3 WayAt( float seconds )
	{
		if ( _way is null ) return default;
		var (a, b, share) = _way.At( seconds * FrameRate );
		return a * (1 - share) + b * share + _way[0] * -1;
	}

	/// <summary>How far the whole body goes.</summary>
	public Vec3 Distance { get; private init; }

	public float Duration => LastFrame / FrameRate;
	/// <summary>How fast someone goes who moves like this.</summary>
	public float Speed => Duration > 0 ? MathF.Sqrt( Distance.X * Distance.X + Distance.Y * Distance.Y + Distance.Z * Distance.Z ) / Duration : 0;

	public static GameAnimation Read( string name, byte[] file )
	{
		var reader = new ByteReader( file ).Expect( Version );
		int frames = reader.U16(), parts = reader.U16(), flags = reader.U8(), rate = reader.U16();
		bool looping = (flags & 1) != 0;
		int total = looping ? frames + 1 : frames;

		AnimKeys<Vec3> way = null;
		if ( (flags & 2) != 0 )
		{
			ReadRotations( reader, total, frames, true );
			way = ReadOffsets( reader, total, frames );
		}
		int bytes = (parts + 7) / 8;
		// The first bits say which rotations were turned around, which makes no difference
		reader.Take( bytes );
		var flat = reader.Take( bytes ).ToArray();
		var names = new string[parts];
		for ( int i = 0; i < parts; i++ ) names[i] = reader.Text().ToLowerInvariant();
		var tracks = new AnimTrack[parts];
		for ( int i = 0; i < parts; i++ ) tracks[i] = new( names[i], ReadRotations( reader, total, frames, (flat[i / 8] >> (i % 8) & 1) != 0 ), ReadOffsets( reader, total, frames ) );

		var notes = new (string, float)[reader.U8()];
		for ( int i = 0; i < notes.Length; i++ ) notes[i] = (reader.Text(), reader.U16() / (float)Math.Max( 1, rate ));
		return new()
		{
			Name = name,
			Looping = looping,
			FrameRate = Math.Max( 1, rate ),
			LastFrame = Math.Max( 0, total - 1 ),
			Tracks = tracks,
			Notes = notes,
			_way = way,
			Distance = way is null ? default : way[way.Count - 1] + way[0] * -1
		};
	}

	static int[] ReadFrames( ByteReader reader, int count, int total, int frames )
	{
		var list = new int[count];
		for ( int i = 0; i < count; i++ ) list[i] = count == 1 || count >= total ? i : frames <= SmallFrames ? reader.U8() : reader.U16();
		return list;
	}

	/// <param name="flat">It only turns around the upright axis.</param>
	static AnimKeys<Quat> ReadRotations( ByteReader reader, int total, int frames, bool flat )
	{
		int count = reader.U16();
		if ( count == 0 ) return null;
		var at = ReadFrames( reader, count, total, frames );
		var values = new Quat[count];
		for ( int i = 0; i < count; i++ ) values[i] = flat ? Quat.From( 0, 0, reader.I16() ) : Quat.From( reader.I16(), reader.I16(), reader.I16() );
		return new( at, values );
	}

	static AnimKeys<Vec3> ReadOffsets( ByteReader reader, int total, int frames )
	{
		int count = reader.U16();
		if ( count == 0 ) return null;
		var at = ReadFrames( reader, count, total, frames );
		var values = new Vec3[count];
		for ( int i = 0; i < count; i++ ) values[i] = reader.Vec();
		return new( at, values );
	}
}
