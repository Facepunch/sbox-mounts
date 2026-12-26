using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal readonly record struct Link( int Target, float Length, int Flags );
	internal sealed record Waypoint( Vector3 Position, Link[] Links );
	internal sealed record Hunter( Rig Rig, Vector3 Start, float Radius, float Height, Waypoint[] Graph );

	void ReadHunterClips( Troop actor, Rig rig, PcPictures pictures = null )
	{
		int first = (actor.PoseNode - Pointer( header + 20 )) / 72;
		foreach ( var motion in Chains( actor.Index, actor.Offset, 140 ) )
		{
			Move move = actor.Index == -4 ? motion.Tag switch
			{
				0x42435348 => Move.Die, 0x42485432 => Move.HurtAir, 0x42484954 => Move.Hurt,
				0x42464c4d => Move.Flame, 0x424d4953 => Move.Missile, 0x42534854 => Move.Attack,
				0x424c4e44 => Move.Land, 0x42485652 => Move.Hover, 0x4246414c => Move.Fall,
				0x42525345 => Move.Rise, 0x424f4646 => Move.TakeOff, 0x42535444 => Move.Idle,
				_ => throw new System.IO.InvalidDataException()
			} : motion.Tag switch
			{
				0x49444945 => Move.Die, 0x49484954 => Move.Hurt, 0x4941494d => Move.Aim,
				0x4946414c => Move.Fall, 0x494c4e44 => Move.Land, 0x49525345 => Move.Rise,
				0x494f4646 => Move.TakeOff, 0x49534854 => Move.Attack, 0x49464c4d => Move.Flame,
				0x49535444 => Move.Idle, 0x49574c4b => Move.Walk, _ => throw new System.IO.InvalidDataException()
			};
			var keys = new Vector3[rig.Bones.Length][];
			var path = new Vector3[motion.Frames];
			foreach ( var track in ReadTracks( motion ) )
			{
				int index = track.Node - first;
				Require( (uint)index < keys.Length );
				var angles = keys[index] = new Vector3[motion.Frames];
				int channel = objectOrigin + track.Offset;
				var shared = index == 0 && motion.Tag == 0x42435348 ?
					pictures.Heights( Big( channel + 96 ), 0, motion.Frames ) : null;
				float Axis( int field, int frame ) => field == 96 && shared != null ? shared[frame].z / PcMeshes.Scale :
					Big( channel + field ) == 0
					? BitConverter.Int32BitsToSingle( Big( channel + field + 12 ) )
					: Sample( motion, Big( channel + field ), frame );
				for ( int j = 0; j < motion.Frames; j++ )
				{
					angles[j] = Keys( motion, track, j );
					if ( index == 0 ) path[j] = new Vector3( Axis( 92, j ), Axis( 96, j ), Axis( 100, j ) ) * PcMeshes.Scale;
				}
			}
			// DATA15 BSTD omits joint 14. Its D065 bind rotation is identity.
			if ( motion.Tag == 0x42535444 && keys[14] == null ) keys[14] = new Vector3[motion.Frames];
			Require( keys[0] != null );
			rig.Clips.Add( move, keys );
			rig.Heights.Add( move, path );
		}
	}

	internal Hunter ReadHunter( PcMeshes meshes, string rigPath = "sote/junk/ig88", Action<Model> preview = null )
	{
		var groups = ReadGroups();
		var group = groups.Single( g => g.Type == 0x426f7373 );
		Require( group.Count == 1 && group.Stride == 1992 );
		int p = objectOrigin + group.Offset;
		Require( Big( p + 116 ) == 0x49473838 );
		int link = Big( p + 112 );
		var owner = Resolve( groups, link );
		Require( owner.Type == Dfob && Big( objectOrigin + link + 148 ) == group.Offset &&
			Big( objectOrigin + link + 128 ) == Big( p + 172 ) );
		var start = Position( p + 76, true );
		var root = ReadRoot( Big( p + 172 ), start );
		var actor = new Troop( -2, group.Offset, owner.Index, start, root, ReadRoot( Big( p + 120 ), start ).Node );
		var rig = BuildSkeleton( actor, meshes, rigPath, -2, 1 );
		ReadHunterClips( actor, rig );
		Require( rig.Clips.Count == 11 );
		preview?.Invoke( rig.Preview( meshes, rigPath + "/preview", ReadPose( actor ), false, false ) );

		int count = Big( p + 1968 );
		Require( count == 148 );
		int graph = Payload( Big( p + 1972 ), count * 108 ) - 4;
		var points = new Waypoint[count];
		for ( int i = 0; i < count; ++i )
		{
			int a = graph + i * 108;
			int n = 0;
			while ( n < 8 && Big( a + 4*n ) != 9999 ) ++n;
			var links = new Link[n];
			var origin = Position( a + 96, true );
			for ( int j = 0; j < n; ++j )
			{
				int target = Big( a + j*4 );
				float length = BitConverter.Int32BitsToSingle( Big( a + 32 + j*4 ) );
				Require( (uint)target < count && float.IsFinite( length ) && length > 0 );
				links[j] = new( target, length, Big( a + 64 + j*4 ) );
			}
			points[i] = new( origin, links );
		}
		return new( rig, start, ActorValue( actor, 92 ), ActorValue( actor, 104 ), points );
	}
}
