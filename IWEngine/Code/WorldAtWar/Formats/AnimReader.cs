using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IWEngine.WorldAtWar.Formats;

// s&box has a Vector3 of its own that would be used otherwise
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

/// <summary>Where an animation is and what it moves. The keys are only unpacked when it's needed.</summary>
public sealed class ZoneAnimation : IGameClip
{
	string IGameClip.Name => Name;
	bool IGameClip.Looping => Looping;
	(string Name, float Time)[] IGameClip.Moments => Events;
	// Bodies fall over by themselves in this game, and those at windows have a way that starts there
	Vec3 IGameClip.WayAt( float seconds ) => default;

	public string Name;
	/// <summary>The last frame, so there is one more frame than this.</summary>
	public int LastFrame;
	public float FrameRate;
	public bool Looping, MovesRoot;
	public string[] Bones = [];
	/// <summary>Named moments, such as when a swing lands, in seconds.</summary>
	public (string Name, float Time)[] Events = [];
	/// <summary>How far the character travels from the first to the last frame. The bones themselves stay in place.</summary>
	public float Distance;
	/// <summary>Where the character is by the frame, for those who act at windows and what they act with. It starts at the window, not at themselves.</summary>
	public (int Frame, Vector3 At)[] Way = [];
	public float Duration => FrameRate > 0 ? LastFrame / FrameRate : 0;
	public float Speed => Duration > 0 ? Distance / Duration : 0;
	/// <summary>Where its keys are and how many bones store them in each way.</summary>
	internal AnimPools Pools;
	internal byte[] Groups;
}

/// <summary>Numbers shared by all bones of an animation, read from start to end.</summary>
struct AnimPool( ZonePtr? at, int count, int size )
{
	int _next;
	public readonly int Left => count - _next;

	public ZonePtr Take( int items = 1 )
	{
		if ( at is not { } start || items > Left ) throw new InvalidDataException( "Animation data ends too early" );
		var result = start.At( _next * size );
		_next += items;
		return result;
	}
}

struct AnimPools
{
	public AnimPool Bytes, Shorts, Ints, KeyBytes, KeyShorts, Frames;
	public readonly int Left => Bytes.Left + Shorts.Left + Ints.Left + KeyBytes.Left + KeyShorts.Left + Frames.Left;
}

/// <summary>Values at some frames, blended in between.</summary>
public sealed class AnimKeys<T>( int[] frames, T[] values )
{
	public int Count => values.Length;

	/// <summary>The keys around a frame and how far it is from the first to the second.</summary>
	public (T From, T To, float Amount) At( float frame )
	{
		int last = frames.Length - 1;
		if ( frame <= frames[0] ) return (values[0], values[0], 0);
		if ( frame >= frames[last] ) return (values[last], values[last], 0);
		int next = Array.BinarySearch( frames, (int)MathF.Floor( frame ) );
		next = next < 0 ? ~next : next + 1;
		while ( frames[next] <= frame ) next++;
		return (values[next - 1], values[next], (frame - frames[next - 1]) / (frames[next] - frames[next - 1]));
	}
}

/// <summary>
/// One bone's movement. The rotation replaces the bone's rotation relative to its parent; no keys means
/// none at all. The offset is added to the bone's position in the bind pose.
/// </summary>
public sealed class AnimTrack
{
	public string Bone;
	public AnimKeys<Quaternion> Rotation;
	public AnimKeys<Vector3> Offset;

	public Quaternion RotationAt( float frame )
	{
		if ( Rotation is null ) return Quaternion.Identity;
		var (from, to, amount) = Rotation.At( frame );
		if ( Quaternion.Dot( from, to ) < 0 ) to = -to;
		return Quaternion.Normalize( Quaternion.Lerp( from, to, amount ) );
	}

	public Vector3 OffsetAt( float frame )
	{
		if ( Offset is null ) return Vector3.Zero;
		var (from, to, amount) = Offset.At( frame );
		return Vector3.Lerp( from, to, amount );
	}
}

/// <summary>
/// Unpacks an animation. Bones are grouped by how their keys are stored, and each group reads on from
/// where the last one stopped in a few shared pools of numbers.
/// </summary>
public sealed class AnimReader
{
	readonly Zone _zone;
	readonly bool _byteFrames;
	AnimPools _pools;

	AnimReader( Zone zone, ZoneAnimation animation )
	{
		_zone = zone;
		_byteFrames = animation.LastFrame < 256;
		_pools = animation.Pools;
	}

	/// <summary>Read what an animation is without unpacking its keys.</summary>
	internal static ZoneAnimation ReadHeader( Zone zone, ZonePtr at )
	{
		var animation = new ZoneAnimation
		{
			Name = zone.String( at ),
			LastFrame = zone.U16( at.At( 14 ) ),
			Looping = zone.U8( at.At( 16 ) ) != 0,
			MovesRoot = zone.U8( at.At( 17 ) ) != 0,
			FrameRate = zone.F32( at.At( 40 ) ),
			Groups = zone.Bytes( at.At( 18 ), 9 ).ToArray()
		};
		// The header is gone once the zone is loaded, so note where everything is now
		animation.Pools = new()
		{
			Bytes = new( zone.Pointer( at.At( 52 ) ), zone.U16( at.At( 4 ) ), 1 ),
			Shorts = new( zone.Pointer( at.At( 56 ) ), zone.U16( at.At( 6 ) ), 2 ),
			Ints = new( zone.Pointer( at.At( 60 ) ), zone.U16( at.At( 8 ) ), 4 ),
			KeyShorts = new( zone.Pointer( at.At( 64 ) ), (int)zone.U32( at.At( 32 ) ), 2 ),
			KeyBytes = new( zone.Pointer( at.At( 68 ) ), zone.U16( at.At( 10 ) ), 1 ),
			Frames = new( zone.Pointer( at.At( 76 ) ), (int)zone.U32( at.At( 36 ) ), animation.LastFrame < 256 ? 1 : 2 )
		};
		animation.Distance = ReadDistance( zone, at );
		if ( WindowWords.Any( animation.Name.Contains ) ) animation.Way = ReadWay( zone, at, animation.LastFrame );
		if ( zone.Pointer( at.At( 80 ) ) is { } events )
		{
			animation.Events = new (string, float)[zone.U8( at.At( 28 ) )];
			for ( int i = 0; i < animation.Events.Length; i++ )
			{
				int name = zone.U16( events.At( i * 8 ) );
				animation.Events[i] = (name < zone.ScriptStrings.Length ? zone.ScriptStrings[name] : "", zone.F32( events.At( i * 8 + 4 ) ) * animation.Duration);
			}
		}
		if ( zone.Pointer( at.At( 48 ) ) is { } names )
		{
			animation.Bones = new string[zone.U8( at.At( 27 ) )];
			for ( int i = 0; i < animation.Bones.Length; i++ )
			{
				int name = zone.U16( names.At( i * 2 ) );
				animation.Bones[i] = name < zone.ScriptStrings.Length ? zone.ScriptStrings[name] : "";
			}
		}
		return animation;
	}

	static readonly string[] WindowWords = ["boardtear_aligned", "barricade_enter", "o_zombie_board_", "zombie_traverse_", "zombie_jump_", "_crawl_jump_", "_crawl_traverse_", "vaultover_", "zombie_climb_", "_crawl_climb_"];

	static (int, Vector3)[] ReadWay( Zone zone, ZonePtr at, int lastFrame )
	{
		if ( zone.Pointer( at.At( 84 ) ) is not { } delta || zone.Pointer( delta ) is not { } move ) return [];
		var lowest = new Vector3( zone.F32( move.At( 4 ) ), zone.F32( move.At( 8 ) ), zone.F32( move.At( 12 ) ) );
		int last = zone.U16( move );
		if ( last == 0 || zone.Pointer( move.At( 28 ) ) is not { } keys ) return [(0, lowest)];
		bool bytes = zone.U8( move.At( 2 ) ) != 0;
		var step = new Vector3( zone.F32( move.At( 16 ) ), zone.F32( move.At( 20 ) ), zone.F32( move.At( 24 ) ) );
		var way = new (int, Vector3)[last + 1];
		for ( int i = 0; i <= last; i++ )
		{
			var key = keys.At( i * (bytes ? 3 : 6) );
			var raw = bytes ? new Vector3( zone.U8( key ), zone.U8( key.At( 1 ) ), zone.U8( key.At( 2 ) ) ) : new Vector3( zone.U16( key ), zone.U16( key.At( 2 ) ), zone.U16( key.At( 4 ) ) );
			way[i] = (lastFrame < 256 ? zone.U8( move.At( 32 + i ) ) : zone.U16( move.At( 32 + i * 2 ) ), lowest + step * raw);
		}
		return way;
	}

	/// <summary>The straight distance between the first and last key of the root's movement.</summary>
	static float ReadDistance( Zone zone, ZonePtr at )
	{
		if ( zone.Pointer( at.At( 84 ) ) is not { } delta || zone.Pointer( delta ) is not { } move ) return 0;
		int last = zone.U16( move );
		if ( last == 0 || zone.Pointer( move.At( 28 ) ) is not { } keys ) return 0;

		bool bytes = zone.U8( move.At( 2 ) ) != 0;
		var step = new Vector3( zone.F32( move.At( 16 ) ), zone.F32( move.At( 20 ) ), zone.F32( move.At( 24 ) ) );
		Vector3 Key( int key ) => bytes
			? new( zone.U8( keys.At( key * 3 ) ), zone.U8( keys.At( key * 3 + 1 ) ), zone.U8( keys.At( key * 3 + 2 ) ) )
			: new( zone.U16( keys.At( key * 6 ) ), zone.U16( keys.At( key * 6 + 2 ) ), zone.U16( keys.At( key * 6 + 4 ) ) );
		return ((Key( last ) - Key( 0 )) * step).Length();
	}

	public static AnimTrack[] Read( Zone zone, ZoneAnimation animation )
	{
		var tracks = new AnimTrack[animation.Bones.Length];
		for ( int i = 0; i < tracks.Length; i++ ) tracks[i] = new() { Bone = animation.Bones[i] };
		new AnimReader( zone, animation ).Unpack( tracks, animation.Groups );
		return tracks;
	}

	void Unpack( AnimTrack[] tracks, byte[] groups )
	{
		int rotations = 0, offsets = 0;
		for ( int i = 0; i < 9; i++ )
		{
			if ( i < 5 ) rotations += groups[i];
			else offsets += groups[i];
		}
		if ( rotations != tracks.Length || offsets != tracks.Length ) throw new InvalidDataException( "Animation bone counts don't add up" );

		// Rotations, in bone order: none, keyed around the up axis, keyed, fixed around the up axis, fixed
		int bone = groups[0];
		for ( int group = 1; group < 5; group++ )
		{
			bool upOnly = group is 1 or 3, keyed = group < 3;
			for ( int i = 0; i < groups[group]; i++ )
			{
				var frames = keyed ? Frames( _zone.U16( _pools.Shorts.Take() ) + 1 ) : [0];
				var values = new Quaternion[frames.Length];
				for ( int k = 0; k < values.Length; k++ )
				{
					var at = keyed ? _pools.KeyShorts.Take( upOnly ? 2 : 4 ) : _pools.Shorts.Take( upOnly ? 2 : 4 );
					var q = upOnly ? new Quaternion( 0, 0, Short( at ), Short( at.At( 2 ) ) )
						: new Quaternion( Short( at ), Short( at.At( 2 ) ), Short( at.At( 4 ) ), Short( at.At( 6 ) ) );
					values[k] = q.LengthSquared() > 0.0001f ? Quaternion.Normalize( q ) : Quaternion.Identity;
				}
				tracks[bone++].Rotation = new( frames, values );
			}
		}

		// Offsets name their bone: keyed in bytes, keyed in shorts, fixed, none
		var done = new bool[tracks.Length];
		for ( int group = 5; group < 9; group++ )
		{
			for ( int i = 0; i < groups[group]; i++ )
			{
				int index = _zone.U8( _pools.Bytes.Take() );
				if ( index >= tracks.Length || done[index] ) throw new InvalidDataException( $"Bad animation bone {index}" );
				done[index] = true;
				if ( group == 8 ) continue;
				if ( group == 7 )
				{
					tracks[index].Offset = new( [0], [Vector()] );
					continue;
				}

				int keys = _zone.U16( _pools.Shorts.Take() ) + 1;
				Vector3 lowest = Vector(), step = Vector();
				var frames = Frames( keys );
				var values = new Vector3[keys];
				for ( int k = 0; k < keys; k++ )
				{
					Vector3 raw;
					if ( group == 5 )
					{
						var at = _pools.KeyBytes.Take( 3 );
						raw = new( _zone.U8( at ), _zone.U8( at.At( 1 ) ), _zone.U8( at.At( 2 ) ) );
					}
					else
					{
						var at = _pools.KeyShorts.Take( 3 );
						raw = new( _zone.U16( at ), _zone.U16( at.At( 2 ) ), _zone.U16( at.At( 4 ) ) );
					}
					values[k] = lowest + step * raw;
				}
				tracks[index].Offset = new( frames, values );
			}
		}

		// Every number belongs to some bone, so anything left over means it was misread
		if ( _pools.Left != 0 )
			throw new InvalidDataException( "Animation has data left over" );
	}

	float Short( ZonePtr at ) => (short)_zone.U16( at ) / 32767f;

	Vector3 Vector()
	{
		var at = _pools.Ints.Take( 3 );
		return new( _zone.F32( at ), _zone.F32( at.At( 4 ) ), _zone.F32( at.At( 8 ) ) );
	}

	/// <summary>The frame each key is on.</summary>
	int[] Frames( int keys )
	{
		var frames = new int[keys];
		// Long lists get a pool of their own, with every 256th one repeated in the usual place to search faster
		bool separate = !_byteFrames && keys > 64;
		var at = separate ? _pools.Frames.Take( keys ) : _byteFrames ? _pools.Bytes.Take( keys ) : _pools.Shorts.Take( keys );
		if ( separate ) _pools.Shorts.Take( (keys - 2) / 256 + 2 );
		for ( int i = 0; i < keys; i++ )
		{
			frames[i] = _byteFrames ? _zone.U8( at.At( i ) ) : _zone.U16( at.At( i * 2 ) );
			if ( i > 0 && frames[i] <= frames[i - 1] ) throw new InvalidDataException( "Animation keys are out of order" );
		}
		return frames;
	}
}
