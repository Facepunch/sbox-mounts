using System;
using System.Collections.Generic;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>A vertex that follows one bone fully: position, normal, tangent, texture coordinate, bone and weight.</summary>
internal struct SkinnedVertex
{
	public Vector3 Position;
	public Vector3 Normal;
	public Vector3 Tangent;
	public Vector2 TexCoord;
	public Color32 BlendIndices;
	public Color32 BlendWeights;

	public static readonly VertexAttribute[] Layout =
	{
		new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3, 0 ),
		new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3, 0 ),
		new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 3, 0 ),
		new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2, 0 ),
		new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4, 0 ),
		new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4, 0 ),
	};
}

/// <summary>
/// The Tanker soldier as an animated s&amp;box model: his 21 bones, his body with eyes and gear (<see cref="SoldierRig"/>)
/// and his "stand" and "walk" motions from gbs.mar, both played in place and looping.
/// </summary>
internal static class SoldierModel
{
	public const string Stand = "stand", Walk = "walk", Hit = "hit", Fall = "fall", Aim = "aim";

	internal static Model? Build( Mgs2TankerMount mount, Action<string> warn )
	{
		var rig = SoldierRig.Load( mount.Files!, mount.Catalog!, warn );
		if ( rig is null || !mount.Files!.FileExists( SoldierRig.MotionFile ) ) return null;
		var motions = MarReader.Read( mount.Files.ReadAllBytes( SoldierRig.MotionFile ) );
		var src = rig.Mesh;
		int n = src.Positions.Length;
		var normals = MeshFixups.RecomputeMissingNormals( src );
		var verts = new List<SkinnedVertex>( n );
		for ( int i = 0; i < n; i++ )
		{
			var nrm = ToVec( Units.NormalToSbox( normals[i] ) );
			verts.Add( new SkinnedVertex
			{
				Position = ToVec( Units.ToSbox( src.Positions[i] ) ),
				Normal = nrm,
				Tangent = ModelFactory.TangentFor( nrm ),
				TexCoord = new Vector2( src.Uvs[i].X, src.Uvs[i].Y ),
				BlendIndices = new Color32( (byte)rig.VertexBone[i], 0, 0, 0 ),
				BlendWeights = new Color32( 255, 0, 0, 0 ),
			} );
		}
		var idx = MeshFixups.RenderIndices( src.Indices );
		var subs = src.Submeshes.Where( s => s.IndexCount > 0 && !s.Hidden ).ToArray();
		if ( subs.Length == 0 ) return null;

		var builder = Model.Builder.WithName( "mgs2tanker/soldier" );
		for ( int b = 0; b < rig.Bones.Length; b++ )
		{
			int p = rig.Bones[b].Parent;
			builder.AddBone( BoneName( b ), ToVec( Units.ToSbox( rig.BindWorld[b] ) ), Rotation.Identity, p >= 0 ? BoneName( p ) : null );   // model space, whatever the docs say: parent-relative ones scatter the parts
		}
		// Keep one material per draw. The rig has more submeshes than the
		// runtime material table can address in a single skinned mesh.
		foreach ( var batch in subs.GroupBy( s => s.TextureName ) )
		{
			var triangles = new List<int>();
			var remap = new Dictionary<int, int>();
			var local = new List<SkinnedVertex>();
			foreach ( var part in batch )
			for ( int i = part.IndexStart; i < part.IndexStart + part.IndexCount; i++ )
			{
				int source = idx[i];
				if ( !remap.TryGetValue( source, out int slot ) )
				{
					remap[source] = slot = local.Count;
					local.Add( verts[source] );
				}
				triangles.Add( slot );
			}
			var mesh = new Mesh( ModelFactory.MaterialFor( mount, batch.Key ), MeshPrimitiveType.Triangles );
			mesh.CreateVertexBuffer( local.Count, SkinnedVertex.Layout, local );
			mesh.CreateIndexBuffer( triangles.Count, triangles );
			mesh.Bounds = BBox.FromPoints( verts.Select( v => v.Position ) );
			builder.AddMesh( mesh );
		}

		foreach ( var (name, hash) in new[] { (Stand, SoldierRig.StandName), (Walk, SoldierRig.WalkName),
			(Hit, 0x9fdfu), (Fall, 0xdf7fu), (Aim, 0xdf22u) } )
		{
			var m = motions.FirstOrDefault( x => x.Name == hash );
			if ( m is null ) { warn( $"{SoldierRig.MotionFile}: no motion {hash:x6} ({name})" ); continue; }
			var anim = builder.AddAnimation( name, MarReader.FramesPerSecond ).WithLooping( name != Hit && name != Fall );
			for ( int f = 0; f < m.Frames; f++ )
				anim.AddFrame( SoldierRig.Pose( rig, m, f, inPlace: true )
					.Select( p => new Transform( ToVec( Units.ToSbox( p.Position ) ), ToRot( Units.QuatToSbox( p.Rotation ) ) ) ).ToArray() );
		}

		// Blocks like a person: a capsule from ankles to head.
		builder.AddCollisionCapsule( new Vector3( 0, 0, 12 ), new Vector3( 0, 0, 60 ), 12 );
		return builder.Create();
	}

	static string BoneName( int b ) => $"bone{b}";
	static Vector3 ToVec( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
	static Rotation ToRot( System.Numerics.Quaternion q ) => new( q.X, q.Y, q.Z, q.W );
}
