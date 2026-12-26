using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>A bone's transform relative to its parent (MGS2 space, mm).</summary>
public readonly record struct BonePose( Vector3 Position, Quaternion Rotation );

/// <summary>
/// The Tanker soldier as one skinned mesh: his body with his eyes and gear bound to bones, standing on the origin
/// (bind pose: the .kms rest pose, lifted so the soles touch y = 0). Every vertex follows exactly one bone.
/// </summary>
public sealed record SoldierRigData( KmsBone[] Bones, CmdlMesh Mesh, int[] VertexBone, Vector3[] BindWorld );

/// <summary>Builds the soldier rig and poses it with his motions (docs/formats/mar.md).</summary>
public static class SoldierRig
{
	public const string MotionFile = "assets/mar/us/gbs.mar";

	/// <summary>The motions the mount uses, by name hash: standing at the ready, walking (2.7 m in 95 frames), running.</summary>
	public const uint StandName = 0xd66b, WalkName = 0xf041, RunName = 0xa600;

	public const int HipsBone = 0, ChestBone = 2, RightHandBone = 6, HeadBone = 12, RightThighBone = 13;

	/// <summary>
	/// The parts bound to one bone each. Which bone isn't in the files; these were chosen by eye in the stand and the
	/// walk: the rifle sits in both hands at the ready, the backpack and sling on the back and shoulder, the holster at the right hip.
	/// </summary>
	public static readonly (string Path, int Bone)[] Gear =
	{
		("assets/kms/us/_win/gbs_eye0.cmdl", HeadBone),
		("assets/kms/us/_win/aks.cmdl", RightHandBone),
		("assets/kms/us/_win/gbs_sling.cmdl", ChestBone),
		("assets/kms/us/_win/gbs_bp.cmdl", ChestBone),
		("assets/kms/us/_win/gbs_hlst.cmdl", RightThighBone),
	};

	/// <summary>The rig, or null when the soldier model is missing or doesn't line up with its skeleton.</summary>
	public static SoldierRigData? Load( IFileSource fs, TextureCatalog catalog, Action<string>? warn = null )
	{
		var body = StageProps.SoldierModel;
		if ( !fs.FileExists( body ) ) return null;
		var bones = KmsReader.ReadBones( fs.ReadAllBytes( ModelLoader.KmsPathFor( body ) ) );
		var groupBones = ModelLoader.GroupBones( fs, body );
		if ( bones.Length <= RightThighBone || groupBones is null ) { warn?.Invoke( $"{body}: no usable skeleton; soldiers stay rigid" ); return null; }

		var mesh = ModelLoader.Load( fs, body, catalog, warn );   // rest pose
		float lift = -mesh.BoundsMin.Y;
		var rest = RestWorld( bones );
		var parts = new List<CmdlMesh> { mesh };
		var vertexBone = new List<int>( VertexBones( mesh, groupBones ) );
		foreach ( var (path, bone) in Gear )
		{
			if ( !fs.FileExists( path ) ) continue;
			var part = ModelLoader.Load( fs, path, catalog, warn );
			part = part with { Positions = part.Positions.Select( p => p + rest[bone] ).ToArray() };
			parts.Add( part );
			vertexBone.AddRange( Enumerable.Repeat( bone, part.Positions.Length ) );
		}
		var all = LevelPieces.Combine( parts );
		var up = new Vector3( 0, lift, 0 );
		all = all with { Positions = all.Positions.Select( p => p + up ).ToArray(), BoundsMin = all.BoundsMin + up, BoundsMax = all.BoundsMax + up };
		return new SoldierRigData( bones, all, vertexBone.ToArray(), rest.Select( r => r + up ).ToArray() );
	}

	/// <summary>Each bone's rest position in model space: its offset plus all its ancestors'.</summary>
	public static Vector3[] RestWorld( KmsBone[] bones )
	{
		var w = new Vector3[bones.Length];
		for ( int b = 0; b < bones.Length; b++ )
			for ( int k = b, n = 0; k >= 0 && k < bones.Length && n <= bones.Length; k = bones[k].Parent, n++ ) w[b] += bones[k].Offset;
		return w;
	}

	static int[] VertexBones( CmdlMesh mesh, int[] groupBones )
	{
		var vb = new int[mesh.Positions.Length];
		for ( int g = 0; g < mesh.Submeshes.Length && g < groupBones.Length; g++ )
		{
			var s = mesh.Submeshes[g];
			for ( int i = s.IndexStart; i < s.IndexStart + s.IndexCount && i < mesh.Indices.Length; i++ ) vb[mesh.Indices[i]] = Math.Max( 0, groupBones[g] );
		}
		return vb;
	}

	/// <summary>The bind pose, bone by bone, relative to each parent: the hips at their rest height, no rotation.</summary>
	public static BonePose[] Bind( SoldierRigData rig ) => rig.Bones.Select( ( b, i ) =>
		new BonePose( b.Parent < 0 ? rig.BindWorld[i] : b.Offset, Quaternion.Identity ) ).ToArray();

	/// <summary>
	/// Motion <paramref name="m"/> at <paramref name="frame"/>, bone by bone relative to each parent. With
	/// <paramref name="inPlace"/>, the root's steady forward travel (z) is taken out, so the body stays over its origin
	/// and whatever moves it supplies the travel.
	/// </summary>
	public static BonePose[] Pose( SoldierRigData rig, MarMotion m, float frame, bool inPlace )
	{
		var result = new BonePose[rig.Bones.Length];
		for ( int b = 0; b < result.Length; b++ )
		{
			var rot = MarReader.BoneAt( m, b, frame );
			if ( rig.Bones[b].Parent >= 0 ) { result[b] = new( rig.Bones[b].Offset, rot ); continue; }
			var root = MarReader.RootAt( m, frame );
			if ( inPlace )
			{
				float z0 = MarReader.RootAt( m, 0 ).Z, z1 = MarReader.RootAt( m, m.Frames ).Z;
				root.Z -= z0 + ( z1 - z0 ) * frame / m.Frames;
				root.X = 0;
			}
			result[b] = new( root, rot );
		}
		return result;
	}

	/// <summary>Model-space transforms from parent-relative ones.</summary>
	public static BonePose[] World( SoldierRigData rig, BonePose[] local )
	{
		var w = new BonePose[local.Length];
		for ( int b = 0; b < local.Length; b++ )
		{
			int p = rig.Bones[b].Parent;
			w[b] = p < 0 || p >= b
				? local[b]
				: new( w[p].Position + Vector3.Transform( local[b].Position, w[p].Rotation ), Quaternion.Normalize( w[p].Rotation * local[b].Rotation ) );
		}
		return w;
	}

	/// <summary>The mesh's vertices in a pose (model space), each moved rigidly with its bone.</summary>
	public static Vector3[] Skin( SoldierRigData rig, BonePose[] world ) =>
		rig.Mesh.Positions.Select( ( p, i ) => { var b = world[rig.VertexBone[i]]; return b.Position + Vector3.Transform( p - rig.BindWorld[rig.VertexBone[i]], b.Rotation ); } ).ToArray();
}
