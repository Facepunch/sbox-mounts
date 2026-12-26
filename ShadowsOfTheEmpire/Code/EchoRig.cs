using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal enum Move { Idle, Walk, Attack, Die, Hurt, Aim, Fall, Land, Rise, TakeOff, Flame, Hover, Missile, HurtAir }
	internal sealed class Rig
	{
		internal readonly record struct Joint( int Parent, Vector3 Offset, Vector3 Scale, Model Model );
		internal readonly Joint[] Bones;
		internal readonly Dictionary<Move, Vector3[][]> Clips = new();
		internal readonly Dictionary<Move, Vector3[]> Heights = new();
		internal Dictionary<Move, Vector3[][]> Translations;
		internal int Kind;
		internal Rotation Orient( int index, Vector3 angles ) =>
			index == 0 && Kind == 4 ? Rotation.FromYaw( 180 ) * Rotate( angles ) : Rotate( angles );
		internal readonly Vector3 Muzzle;
		internal Rig( Joint[] bones, Vector3 muzzle ) => (Bones, Muzzle) = (bones, muzzle);

		// A remount may replace the shared models while a menu actor is alive.
		// Check the entire skeleton before changing any part of its current pose.
		internal bool Rebind( Rig next, GameObject[] joints )
		{
			if ( next == null || Kind != next.Kind || next.Bones.Length != joints.Length ||
				(Translations == null) != (next.Translations == null) ) return false;
			for ( int i = 0; i < joints.Length; ++i )
			{
				if ( !joints[i].IsValid() || Bones[i].Parent != next.Bones[i].Parent ||
					next.Bones[i].Model != null && !joints[i].GetComponent<ModelRenderer>( true ).IsValid() ) return false;
			}
			for ( int i = 0; i < joints.Length; ++i )
			{
				var joint = joints[i];
				var bone = next.Bones[i];
				joint.LocalScale = bone.Scale;
				if ( i > 0 && Translations == null ) joint.LocalPosition = bone.Offset;
				if ( joint.GetComponent<ModelRenderer>( true ) is {} renderer ) renderer.Model = bone.Model;
			}
			return true;
		}

		internal GameObject[] Attach( GameObject root, bool menu, bool patrol = false )
		{
			bool walker = !Clips.ContainsKey( Move.Idle );
			var joints = new GameObject[Bones.Length];
			for ( int i = 0; i < joints.Length; i++ )
			{
				var bone = Bones[i];
				if ( patrol && i > 0 && bone.Model == null ) continue;
				var parent = bone.Parent < 0 ? root : joints[bone.Parent];
				string name = patrol ? $"Patrol joint {i}" : walker ? $"AT-ST joint {i}" : $"Joint {i}";
				var joint = joints[i] = new GameObject( true, name );
				if ( menu ) joint.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				joint.Parent = parent;
				joint.LocalPosition = bone.Offset;
				joint.LocalScale = bone.Scale;
				if ( bone.Model != null ) joint.AddComponent<ModelRenderer>().Model = bone.Model;
			}
			return joints;
		}

		// Sandbox unions renderer-local bounds without composing child transforms.
		// Bake only the first frame into one menu mesh per kind. Keep the pose
		// matrices local to this build and never attach the reader to a prefab.
		internal Model Preview( PcMeshes meshes, string name, ActorPose pose, bool walker, bool beast )
		{
			var action = walker ? Move.Attack : Move.Idle;
			var matrices = new Basis[Bones.Length];
			for ( int i = 0; i < Bones.Length; i++ )
			{
				var bone = Bones[i];
				var angles = Clips[action][i]?[0] ?? Vector3.Zero;
				if ( beast && i == 9 ) angles.y += 20;
				var rotation = Orient( i, angles );
				// Humanoid idle poses look down local -Y. Face the prefab camera
				// in the baked preview only, leaving gameplay and muzzle axes alone.
				if ( i == 0 && Kind is 0 or -4 ) rotation = Rotation.FromYaw( 135 ) * rotation;
				var pos = i == 0 ? Heights[action][0].WithY( 0 ) : Translations?[action][i]?[0] ?? bone.Offset;
				var local = new Basis( rotation.Forward * bone.Scale.x, rotation.Left * bone.Scale.y,
					rotation.Up * bone.Scale.z, pos / PcMeshes.Scale );
				matrices[i] = bone.Parent < 0 ? local : matrices[bone.Parent].Compose( local );
			}
			var parts = pose.Parts.Select( p => new Part( p.Record, matrices[p.Joint] ) );
			return meshes.BuildModel( name, parts );
		}

		// Windows 4062C1-40639E. Correct adjacent Euler samples per axis,
		// keeping the authored sign at exactly 180 degrees. Translation
		// (40627F) and blending between two clips (405EAA) are linear.
		static float SampleAngle( float a, float b, float t )
		{
			float delta = b - a;
			if ( delta > 180 ) a += 360;
			else if ( delta < -180 ) b += 360;
			float angle = a + (b - a) * t;
			return angle > 180 ? angle - 360 : angle < -180 ? angle + 360 : angle;
		}

		internal static Vector3 BlendAngles( Vector3 a, Vector3 b, float t ) => new(
			SampleAngle( a.x, b.x, t ), SampleAngle( a.y, b.y, t ), SampleAngle( a.z, b.z, t ) );

		internal static Vector3 BlendAngles( Vector3[] keys, float frame )
		{
			int i = (int)frame;
			return i == keys.Length - 1 ? keys[i] : BlendAngles( keys[i], keys[i+1], frame - i );
		}

		internal static Vector3 Blend( Vector3[] keys, float frame )
		{
			int a = (int)frame;
			return keys[a] + (keys[Math.Min( a + 1, keys.Length - 1 )] - keys[a]) * (frame - a);
		}

		internal static Rotation Rotate( Vector3 v ) => Rotation.FromYaw( v.x ) *
			Rotation.FromAxis( Vector3.Forward, v.y ) * Rotation.FromAxis( Vector3.Left, v.z );
	}

	internal int TroopKind( Troop actor ) => Big( objectOrigin + actor.Offset + 112 ) & 15;

	internal bool IsWampa( Troop actor )
	{
		int kind = TroopKind( actor );
		Require( kind is 0 or 2 );
		return kind == 2;
	}

	internal float ActorValue( Troop actor, int field ) =>
		BitConverter.Int32BitsToSingle( Big( objectOrigin + actor.Offset + field ) );

	internal Vector3 Keys( Motion motion, Track track, int frame )
	{
		float Channel( int offset, int field ) => offset == 0 ?
			BitConverter.Int32BitsToSingle( Big( objectOrigin + track.Offset + field ) ) : Sample( motion, offset, frame );
		return new Vector3( Channel( track.A, 80 ), Channel( track.B, 84 ), Channel( track.C, 88 ) );
	}

	internal Model BuildBolt( PcMeshes meshes, string name )
	{
		var bolts = ReadGroups().Find( g => g.Type == 0x426c7374 );
		Require( bolts.Stride == 184 );
		var records = new HashSet<int>();
		int count = 0;
		for ( int i = 0; i < bolts.Count; i++ )
		{
			int p = objectOrigin + bolts.Offset + i * bolts.Stride;
			if ( Big( p + 92 ) != 0 ) continue;
			count++;
			records.UnionWith( ModelGeometry( ReadRoot( Big( p + 140 ), default ) ) );
		}
		Require( count == 19 && records.Count == 1 && Picture( records.First() ) == 636 );
		return meshes.BuildEffect( name, records.Select( id => new Part( id, Basis.Identity ) ) );
	}

	// The two full-detail rifle shapes have different bore positions on joint 6.
	Vector3 RifleTip( ActorPose pose )
	{
		int gun = pose.Parts.Single( p => p.Joint == 6 && Picture( p.Record ) == 1059 ).Record;
		var vertices = new HashSet<Vector3>();
		ReadFaces( gun, f =>
		{
			vertices.Add( f.A );
			vertices.Add( f.B );
			vertices.Add( f.C );
			if ( f.Corners == 4 ) vertices.Add( f.D );
		} );
		float end = vertices.Min( v => v.x );
		var rim = vertices.Where( v => v.x - end < .001f ).ToArray();
		Require( rim.Length == 4 );
		return (rim[0] + rim[1] + rim[2] + rim[3]) * (PcMeshes.Scale / 4);
	}

	Rig BuildSkeleton( Troop actor, PcMeshes meshes, string name, int kind, float modelScale, int? selectors = null )
	{
		var bones = new Dictionary<int, Rig.Joint>();
		var pose = WalkPose( actor, (joint, parent, local) =>
		{
			Require( (uint)joint < (kind == -4 ? 19 : 18) && parent < joint );
			var scale = new Vector3( local.X.Length, local.Y.Length, local.Z.Length );
			var offset = local.Origin;
			if ( joint == 0 )
			{
				scale *= modelScale;
				offset = Vector3.Zero;
			}
			bones.Add( joint, new( parent, offset * PcMeshes.Scale, scale, null ) );
		}, selectors );
		Require( kind == -4 ? bones.Count == 19 : kind == -2 ? bones.Count == 18 : kind == -1 ? bones.Count == 13 : kind == 2 ? bones.Count == 14 : kind is 3 or 4 ? bones.Count == 15 : bones.Count is 17 or 18 );
		var ordered = new Rig.Joint[bones.Count];
		for ( int i = 0; i < ordered.Length; ++i ) ordered[i] = bones[i];
		var rig = new Rig( ordered, kind == 0 ? RifleTip( pose ) : Vector3.Zero ) { Kind = kind };
		foreach ( var group in pose.Parts.GroupBy( p => p.Joint ) )
		{
			var parts = group.Select( p => new Part( p.Record, Basis.Identity ) );
			string path = $"{name}/joint{group.Key}";
			var model = meshes?.BuildModel( path, parts );
			rig.Bones[group.Key] = rig.Bones[group.Key] with { Model = model };
		}
		return rig;
	}

	internal Rig BuildRig( Troop actor, PcPictures bank, PcMeshes meshes, string name )
	{
		bool walker = actor.Index == -1;
		int kind = walker ? -1 : TroopKind( actor );
		bool beast = kind == 2;
		bool droid = kind is 3 or 4;
		Require( walker || kind == 0 || beast || droid );
		var motions = (walker ? Chains( -1, actor.Offset, 140 ) : ReadMotions( actor )).ToArray();
		// 4A1DFC divides the evaluated translation by the active motion scale.
		float scaleFactor = walker ? 1 : BitConverter.Int32BitsToSingle( Big( objectOrigin + motions[0].Offset + 8 ) );
		if ( !walker ) Require( scaleFactor == (kind == 3 ? 8 : 4) &&
			motions.All( m => BitConverter.Int32BitsToSingle( Big( objectOrigin + m.Offset + 8 ) ) == scaleFactor ) );
		// The static D064 node scales rendered geometry independently of the motion.
		float modelScale = 1;
		if ( !walker )
		{
			int parent = Pointer( Pointer( actor.Root.Node + 16 ) );
			Require( NodeInfo( parent ) == (24, 1) && Pointer( Pointer( parent + 16 ) ) == actor.PoseNode );
			modelScale = Position( parent + 20 ).x;
			Require( modelScale == .25f && Position( parent + 32 ).y == modelScale && Position( parent + 44 ).z == modelScale );
		}
		return DecodeRig( actor, bank, meshes, name, kind, motions, scaleFactor, modelScale );
	}

	Rig DecodeRig( Troop actor, PcPictures bank, PcMeshes meshes, string name, int kind,
		Motion[] motions, float scaleFactor, float modelScale, bool scout = false )
	{
		bool walker = kind == -1;
		var rig = BuildSkeleton( actor, meshes, name, kind, modelScale, scout ? 8 : null );
		int start = (actor.PoseNode - Pointer( header + 20 )) / 72;
		foreach ( var motion in motions )
		{
			Move move = scout ? motion.Tag switch
			{
				0x66646774 => Move.Attack, 0x63646564 => Move.Die, 0x63686b6e => Move.Walk,
				_ => throw new System.IO.InvalidDataException()
			} : (motion.Tag & 65535) switch
			{
				0x4945 when walker => Move.Die, 0x4754 when walker => Move.Attack,
				0x4c4b when walker => Move.Walk, 0x5374 => Move.Idle, 0x5472 => Move.Walk, 0x5368 => Move.Attack,
				0x4469 => Move.Die, 0x4f75 => Move.Hurt, _ => throw new System.IO.InvalidDataException()
			};
			var clip = new Vector3[rig.Bones.Length][];
			Vector3[][] translations = null;
			if ( kind == 4 )
			{
				rig.Translations ??= new();
				rig.Translations.Add( move, translations = new Vector3[clip.Length][] );
			}
			foreach ( var track in ReadTracks( motion ) )
			{
				int index = track.Node - start;
				Require( (uint)index < clip.Length );
				if ( index == 0 )
				{
					int p = objectOrigin + track.Offset;
					if ( walker || kind is 3 or 4 or -3 )
					{
						var path = new Vector3[motion.Frames];
						float Value( int k, int j ) => Big( p + k ) != 0 ? Sample( motion, Big( p + k ), j )
							: BitConverter.Int32BitsToSingle( Big( p + k + 12 ) );
						for ( int j = 0; j < path.Length; j++ )
							path[j] = new Vector3( walker ? Value( 92, j ) : 0, walker ? Value( 96, j ) : 0, Value( 100, j ) ) * (PcMeshes.Scale * scaleFactor * modelScale);
						rig.Heights.Add( move, path );
					}
					else rig.Heights.Add( move, bank.Heights( Big( p + 100 ),
						BitConverter.Int32BitsToSingle( Big( p + 112 ) ), motion.Frames ) );
				}
				if ( index > 0 && translations != null )
				{
					int p = objectOrigin + track.Offset;
					float Axis( int field, int j ) => Big( p + field ) != 0 ? Sample( motion, Big( p + field ), j )
						: BitConverter.Int32BitsToSingle( Big( p + field + 12 ) );
					var series = new Vector3[motion.Frames];
					for ( int j = 0; j < series.Length; ++j )
						series[j] = new Vector3( Axis( 92, j ), Axis( 96, j ), Axis( 100, j ) ) * (scaleFactor * PcMeshes.Scale);
					translations[index] = series.All( point => point == series[0] ) ? [series[0]] : series;
				}
				var keys = clip[index] = new Vector3[motion.Frames];
				for ( int j = 0; j < keys.Length; j++ ) keys[j] = Keys( motion, track, j );
			}
			rig.Clips.Add( move, clip );
		}
		Require( rig.Clips.Count == (walker ? 3 : kind is 2 or 4 or -3 ? 4 : 5) );
		return rig;
	}
}
