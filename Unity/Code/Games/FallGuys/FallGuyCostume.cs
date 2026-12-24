using Sandbox.Utility;
using System.Numerics;
using System.Text;

namespace Unity.FallGuys;

/// <summary>
/// Helper class to create a skinned costume asset to be bone-merged onto the character.
/// </summary>
internal sealed class CostumeLoader( ObjectRef costumeAsset, ObjectRef baseAsset, ResourceIndex.Kind baseKind ) : ResourceLoader<GameMount>
{
	sealed class Bone
	{
		public SceneNode Node;
		public int Parent;
		public string Name;
		public uint Hash;
		public Matrix4x4 Bind;
		public Transform Pose;
	}

	protected override object Load()
	{
		var baseSource = new ModelSource( Host, SceneNode.Read( baseAsset ), baseKind );
		var (baseBones, boneByHash) = BuildBaseBones( baseSource );

		for ( int i = 0; i < baseBones.Count; i++ )
			boneByHash[baseBones[i].Hash] = i;

		var builder = Model.Builder.WithName( Path );
		foreach ( var bone in baseBones )
			builder.AddBone( bone.Name, bone.Pose.Position, bone.Pose.Rotation, bone.Parent < 0 ? null : baseBones[bone.Parent].Name );

		var costumeSource = new ModelSource( Host, SceneNode.Read( costumeAsset ), ResourceIndex.Kind.Model );
		foreach ( var part in costumeSource.Parts )
		{
			var mesh = new MeshData( Host.Data, part.Mesh );
			if ( mesh.Skins is null || mesh.BoneNameHashes is null || mesh.BindPoses.Length != mesh.BoneNameHashes.Length )
				continue;

			var joints = mesh.BoneNameHashes
				.Select( h => boneByHash.TryGetValue( h, out int idx ) ? idx : 0 )
				.ToArray();

			for ( int i = 0; i < Math.Min( part.Renderer.Materials.Length, mesh.SubMeshes.Length ); i++ )
				AddMesh( builder, mesh, joints, baseBones, i, part.Renderer.Materials[i] );
		}

		return builder.Create();
	}

	(List<Bone> Bones, Dictionary<uint, int> BoneByHash) BuildBaseBones( ModelSource source )
	{
		var root = source.Root;
		var size = Matrix4x4.CreateScale( source.Scale.x, source.Scale.y, source.Scale.z );
		var nodes = new Dictionary<ObjectRef, SceneNode>();
		void FindTransforms( SceneNode node )
		{
			nodes[node.Component( ClassId.Transform )] = node;
			foreach ( var child in node.Children ) FindTransforms( child );
		}
		FindTransforms( root );

		var parts = source.Parts.Select( p => (p.Node, p.Renderer, Mesh: new MeshData( Host.Data, p.Mesh ),
			Bones: p.Renderer.Bones.Select( b => nodes.GetValueOrDefault( b, root ) ).ToArray()) ).ToList();

		var needed = new HashSet<SceneNode> { root };
		void Include( SceneNode node )
		{
			while ( node is not null && needed.Add( node ) ) node = node.Parent;
		}
		foreach ( var part in parts )
			foreach ( var bone in part.Mesh.Skins is not null && part.Bones.Length > 0 && part.Mesh.BindPoses.Length == part.Bones.Length ? part.Bones : [part.Node] )
				Include( bone );

		var bones = new List<Bone>();
		var indices = new Dictionary<SceneNode, int>();
		void AddBones( SceneNode node, int parent )
		{
			if ( !needed.Contains( node ) ) return;
			int index = bones.Count;
			var name = node.Name;
			for ( int i = 2; bones.Any( b => b.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ); i++ )
				name = $"{node.Name}_{i}";

			bones.Add( new()
			{
				Node = node,
				Parent = parent,
				Name = name,
				Hash = Crc32.FromBytes( Encoding.UTF8.GetBytes( name ) ),
				Bind = node.RelativeTo( root ) * size
			} );
			indices[node] = index;
			foreach ( var child in node.Children ) AddBones( child, index );
		}
		AddBones( root, -1 );

		foreach ( var bone in bones )
		{
			bone.Bind.TryDecompose( out var pose );
			bone.Pose = new( pose.Position, pose.Rotation );
		}

		var boneByHash = new Dictionary<uint, int>();
		foreach ( var part in parts )
		{
			if ( part.Mesh.BoneNameHashes is null || part.Mesh.BoneNameHashes.Length != part.Bones.Length )
				continue;
			for ( int i = 0; i < part.Bones.Length; i++ )
				if ( indices.TryGetValue( part.Bones[i], out int boneIndex ) )
					boneByHash[part.Mesh.BoneNameHashes[i]] = boneIndex;
		}

		return (bones, boneByHash);
	}

	void AddMesh( ModelBuilder builder, MeshData mesh, int[] joints, List<Bone> bones, int surface, ObjectRef material )
	{
		var part = mesh.SubMeshes[surface];
		if ( part.IndexCount == 0 ) return;

		var places = joints.Select( ( b, i ) => mesh.BindPoses[i] * bones[b].Bind ).ToArray();
		var vertices = new SkinnedVertex[part.VertexCount];
		var matrices = mesh.BlendShapes.Length > 0 ? new Matrix4x4[part.VertexCount] : null;

		for ( int i = 0; i < vertices.Length; i++ )
		{
			int from = part.FirstVertex + i;
			var skin = mesh.Skins[from];
			var matrix = places[skin.Bone0] * skin.Weights.x + places[skin.Bone1] * skin.Weights.y
				+ places[skin.Bone2] * skin.Weights.z + places[skin.Bone3] * skin.Weights.w;
			if ( matrices is not null ) matrices[i] = matrix;

			var vertex = Geometry.Vertex( mesh, from );
			var tangent = Geometry.Direction( matrix, (Vector3)vertex.Tangent );
			vertices[i] = new()
			{
				Position = matrix.Transform( vertex.Position ),
				Normal = Geometry.Direction( Geometry.NormalMatrix( matrix ), vertex.Normal ),
				Tangent = new( tangent.x, tangent.y, tangent.z, vertex.Tangent.w ),
				TexCoord = vertex.TexCoord,
				Color = vertex.Color,
				BlendIndices = new( (byte)joints[skin.Bone0], (byte)joints[skin.Bone1], (byte)joints[skin.Bone2], (byte)joints[skin.Bone3] ),
				BlendWeights = Weights( skin.Weights )
			};
		}

		var triangles = Geometry.Indices( mesh, part, places[0] );
		var result = new Mesh( Host.LoadMaterial( material ) ) { Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) ) };
		result.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		result.CreateIndexBuffer( triangles.Length, triangles.AsSpan() );

		foreach ( var shape in mesh.BlendShapes )
		{
			var deltas = new List<MorphDelta>();
			foreach ( var delta in shape.Deltas.Span )
			{
				int vertex = delta.Vertex - part.FirstVertex;
				if ( (uint)vertex >= (uint)part.VertexCount ) continue;
				var offset = matrices[vertex] with { Translation = default };
				deltas.Add( new( vertex, offset.Transform( Space.Position( delta.Position ) ), offset.Transform( Space.Direction( delta.Normal ) ) ) );
			}
			if ( deltas.Count > 0 ) result.AddMorph( shape.Name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan( deltas ) );
		}
		builder.AddMesh( result );
	}

	static Color32 Weights( Vector4 weights )
	{
		int y = (int)MathF.Round( weights.y * 255 ), z = (int)MathF.Round( weights.z * 255 ), w = (int)MathF.Round( weights.w * 255 );
		return new( (byte)Math.Clamp( 255 - y - z - w, 0, 255 ), (byte)y, (byte)z, (byte)w );
	}
}


