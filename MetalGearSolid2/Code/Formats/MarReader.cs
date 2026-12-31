using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>A root position key (MGS2 space, mm) at a frame (30 a second).</summary>
public readonly record struct MarRootKey( int Frame, Vector3 Position );

/// <summary>A joint rotation key (relative to the parent joint) at a frame.</summary>
public readonly record struct MarBoneKey( int Frame, Quaternion Rotation );

/// <summary>One motion: its 16-bit name hash, its length in frames, root positions and a rotation track per joint.</summary>
public sealed record MarMotion( uint Name, int Frames, IReadOnlyList<MarRootKey> Root, IReadOnlyList<IReadOnlyList<MarBoneKey>> Bones );

/// <summary>
/// Reads a motion archive (assets/mar/&lt;locale&gt;/&lt;name&gt;.mar). Layout: docs/formats/mar.md. Motions that can't be
/// read are left out; data too short for the header gives none.
/// </summary>
public static class MarReader
{
	public const float FramesPerSecond = 30;

	public static IReadOnlyList<MarMotion> Read( ReadOnlySpan<byte> d )
	{
		var result = new List<MarMotion>();
		if ( d.Length < 16 || !d[..4].SequenceEqual( "MARa"u8 ) ) return result;
		uint count = U( d, 8 ), dataAt = U( d, 12 );
		for ( long i = 0; i < count; i++ )
		{
			long entry = 0x10 + i * 16;
			if ( entry + 16 > d.Length ) break;
			long at = (long)dataAt + U( d, (int)entry ), size = U( d, (int)entry + 8 );
			if ( at + size > d.Length || size < 0x30 ) continue;
			if ( Motion( d.Slice( (int)at, (int)size ) ) is { } m ) result.Add( m );
		}
		return result;
	}

	static MarMotion? Motion( ReadOnlySpan<byte> m )
	{
		uint name = U( m, 0 ), frames = U( m, 0x0C ), archive = U( m, 0x10 ), joints = U( m, 0x1C ), end = U( m, 0x20 );
		if ( frames == 0 || frames > 100000 || joints == 0 || joints > 256 || 0x30 + joints * 4 > m.Length || archive > m.Length ) return null;
		var arc = m[(int)archive..];
		var starts = new uint[joints];
		for ( int j = 0; j < joints; j++ ) starts[j] = U( m, 0x30 + j * 4 );

		// Root positions (half × 128, mm): a first key at frame 0, then (8-bit frame step, 3 × half, 48 bits unused) until the last frame.
		var root = new List<MarRootKey>();
		var rb = new Bits( Track( arc, 0, starts[0] ) );
		root.Add( new( 0, new Vector3( rb.Half(), rb.Half(), rb.Half() ) ) );
		for ( int frame = 0; frame < frames; )
		{
			if ( !rb.Has( 104 ) ) return null;
			frame += (int)rb.Read( 8 );
			root.Add( new( frame, new Vector3( rb.Half(), rb.Half(), rb.Half() ) ) );
			rb.Read( 48 );
		}

		// Joint rotations: (8-bit frame step, x y z w as signed 12-bit / 2047, 48 bits unused) until the last frame.
		var bones = new List<IReadOnlyList<MarBoneKey>>();
		for ( int j = 0; j < joints; j++ )
		{
			var b = new Bits( Track( arc, starts[j], j + 1 < joints ? starts[j + 1] : end ) );
			var keys = new List<MarBoneKey>();
			for ( int frame = 0; frame < frames; )
			{
				if ( !b.Has( 104 ) ) return null;
				frame += (int)b.Read( 8 );
				var q = new Quaternion( b.S12(), b.S12(), b.S12(), b.S12() );
				keys.Add( new( frame, q.LengthSquared() > 0 ? Quaternion.Normalize( q ) : Quaternion.Identity ) );
				b.Read( 48 );
			}
			bones.Add( keys );
		}
		return new MarMotion( name, (int)frames, root, bones );
	}

	/// <summary>The root position at <paramref name="frame"/>, blended between keys.</summary>
	public static Vector3 RootAt( MarMotion m, float frame )
	{
		var k = m.Root;
		for ( int i = 1; i < k.Count; i++ )
			if ( frame <= k[i].Frame )
			{
				float span = k[i].Frame - k[i - 1].Frame;
				return span <= 0 ? k[i].Position : Vector3.Lerp( k[i - 1].Position, k[i].Position, Math.Clamp( ( frame - k[i - 1].Frame ) / span, 0, 1 ) );
			}
		return k[^1].Position;
	}

	/// <summary>Joint <paramref name="bone"/>'s rotation at <paramref name="frame"/>, blended between keys.</summary>
	public static Quaternion BoneAt( MarMotion m, int bone, float frame )
	{
		if ( bone < 0 || bone >= m.Bones.Count || m.Bones[bone].Count == 0 ) return Quaternion.Identity;
		var k = m.Bones[bone];
		if ( frame <= k[0].Frame ) return k[0].Rotation;
		for ( int i = 1; i < k.Count; i++ )
			if ( frame <= k[i].Frame )
			{
				float span = k[i].Frame - k[i - 1].Frame;
				return span <= 0 ? k[i].Rotation : Quaternion.Slerp( k[i - 1].Rotation, k[i].Rotation, ( frame - k[i - 1].Frame ) / span );
			}
		return k[^1].Rotation;
	}

	/// <summary>Words <paramref name="from"/> to <paramref name="to"/> (16-bit) of the motion's data.</summary>
	static ReadOnlySpan<byte> Track( ReadOnlySpan<byte> arc, uint from, uint to ) =>
		from * 2L <= arc.Length && to >= from ? arc[(int)( from * 2 )..(int)Math.Min( to * 2L, arc.Length )] : default;

	static uint U( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( s[at..] );

	/// <summary>Reads bits least-significant first.</summary>
	ref struct Bits
	{
		readonly ReadOnlySpan<byte> _b;
		long _p;
		public Bits( ReadOnlySpan<byte> b ) { _b = b; _p = 0; }
		public bool Has( int n ) => _p + n <= _b.Length * 8L;
		public uint Read( int n )
		{
			uint v = 0;
			for ( int i = 0; i < n; i++, _p++ )
			{
				if ( _p >= _b.Length * 8L ) return v;
				v |= (uint)( ( _b[(int)( _p >> 3 )] >> (int)( _p & 7 ) ) & 1 ) << i;
			}
			return v;
		}
		public float Half() => (float)BitConverter.UInt16BitsToHalf( (ushort)Read( 16 ) ) * 128;
		public float S12() { int v = (int)Read( 12 ); return ( v >= 0x800 ? v - 0x1000 : v ) / 2047f; }
	}
}
