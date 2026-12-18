using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Source1.Vtmb;

internal sealed partial class SourceModelBuilder
{
	/// <summary>Blend indices are 8-bit, so a skinned vertex can only reference the first 256 bones.</summary>
	private const int MaxSkinnedBones = 256;

	private BBox?[] AddGeometry( ModelBuilder builder, MdlFile mdl, VtxFile vtx, MaterialSlots materials,
		BBox viewBounds, string[] bodyGroupNames, string[] flexNames )
	{
		var boneBounds = new BBox?[mdl.BoneCount];
		if ( vtx == null )
			return boneBounds;

		// Cinematic rigs (models/cinematic/**) carry one skeleton per actor, past what blend indices address. Only their
		// skeleton and animation are used, to drive the actors, so they load without a mesh.
		if ( mdl.BoneCount > MaxSkinnedBones && SkinsBeyondLimit( mdl, vtx ) )
		{
			Log.Trace( $"{FullPath}: vertices address bones past {MaxSkinnedBones}; loaded as skeleton and animation only." );

			// A model without a mesh is swapped for the error model, so it gets one triangle with no area, which draws nothing.
			var placeholder = new Mesh( materials.Get( mdl.GetMesh( 0, 0, 0 ).Material, 0 ) );
			var corner = new SkinnedVertex( Vector3.Zero, Vector3.Up, new Vector4( 1, 0, 0, 1 ), Vector2.Zero, new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 ) );
			placeholder.CreateVertexBuffer<SkinnedVertex>( 3, new[] { corner, corner, corner } );
			placeholder.CreateIndexBuffer( 3, new[] { 0, 1, 2 } );
			placeholder.Bounds = viewBounds;
			builder.AddMesh( placeholder, 0, bodyGroupNames.Length > 0 ? bodyGroupNames[0] : null, 0 );
			return boneBounds;
		}
		for ( var lod = 0; lod < vtx.RenderLodCount; lod++ )
		{
			builder.WithLodDistance( lod, vtx.GetLodSwitchPoint( lod ) );
			AddLodGeometry( builder, mdl, vtx, materials, viewBounds, bodyGroupNames, flexNames, lod, boneBounds );
		}
		return boneBounds;
	}

	private static bool SkinsBeyondLimit( MdlFile mdl, VtxFile vtx )
	{
		for ( int bodyPartIndex = 0; bodyPartIndex < mdl.BodyPartCount; bodyPartIndex++ )
		{
			var bodyPart = mdl.GetBodyPart( bodyPartIndex );
			for ( int modelIndex = 0; modelIndex < bodyPart.NumModels; modelIndex++ )
			{
				var model = mdl.GetModel( bodyPartIndex, modelIndex );
				for ( int meshIndex = 0; meshIndex < model.NumMeshes; meshIndex++ )
				{
					if ( mdl.GetMesh( bodyPartIndex, modelIndex, meshIndex ).NumVertices == 0 )
						continue;
					var vertices = vtx.GetVertices( bodyPartIndex, modelIndex, 0, meshIndex );
					for ( var v = 0; v < vertices.Length; v++ )
					{
						var weights = vertices[v].BoneWeights;
						for ( var i = 0; i < weights.NumBones; i++ )
						{
							if ( weights.GetBone( i ) >= MaxSkinnedBones )
								return true;
						}
					}
				}
			}
		}
		return false;
	}

	private void AddLodGeometry( ModelBuilder builder, MdlFile mdl, VtxFile vtx, MaterialSlots materials,
		BBox viewBounds, string[] bodyGroupNames, string[] flexNames, int lod, BBox?[] boneBounds )
	{
		for ( int bodyPartIndex = 0; bodyPartIndex < mdl.BodyPartCount; bodyPartIndex++ )
		{
			var bodyPart = mdl.GetBodyPart( bodyPartIndex );
			for ( int modelIndex = 0; modelIndex < bodyPart.NumModels; modelIndex++ )
			{
				var model = mdl.GetModel( bodyPartIndex, modelIndex );
				for ( int meshIndex = 0; meshIndex < model.NumMeshes; meshIndex++ )
				{
					var mesh = mdl.GetMesh( bodyPartIndex, modelIndex, meshIndex );
					if ( mesh.NumVertices == 0 )
						continue;
					var indexCount = vtx.GetIndexCount( bodyPartIndex, modelIndex, lod, meshIndex );

					if ( indexCount < 3 )
						continue;

					var vertices = vtx.GetVertices( bodyPartIndex, modelIndex, lod, meshIndex );
					var indices = new int[indexCount];
					vtx.GetIndices( bodyPartIndex, modelIndex, lod, meshIndex, indices );
					var meshTangents = vtx.GetTangents( bodyPartIndex, modelIndex, lod, meshIndex );

					var vertexCount = 0;
					var originalToOutput = new int[Math.Min( mesh.NumVertices, ushort.MaxValue + 1 )];
					Array.Fill( originalToOutput, -1 );

					for ( int i = 0; i < indices.Length; i++ )
					{
						var vertexIndex = indices[i];
						var mapped = originalToOutput[vertexIndex];
						if ( mapped == -1 )
						{
							mapped = vertexCount++;
							originalToOutput[vertexIndex] = mapped;
						}
						indices[i] = mapped;
					}

					var uniqueVerts = new SkinnedVertex[vertexCount];
					var sourceVertexCount = Math.Min( vertices.Length, originalToOutput.Length );
					var missingNormals = false;
					for ( var vertexIndex = 0; vertexIndex < sourceVertexCount; vertexIndex++ )
					{
						var mapped = originalToOutput[vertexIndex];
						if ( mapped < 0 )
							continue;
						var src = vertices[vertexIndex];

						var pos = src.Position;
						if ( !IsFinite( pos ) )
							throw new InvalidDataException( "Model vertex contains a non-finite position." );
						var norm = src.Normal;
						missingNormals |= norm.LengthSquared < 1e-12f;
						var tangent = !meshTangents.IsEmpty ? meshTangents[vertexIndex] : default;

						GetBlendWeights( src.BoneWeights, mdl.Bones.Length, out var blendIndices, out var blendWeights );
						uniqueVerts[mapped] = new SkinnedVertex( pos, norm, tangent, new Vector2( src.TexCoordX, src.TexCoordY ), blendIndices, blendWeights );
					}

					for ( int i = 0; i < indices.Length; i += 3 )
						(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

					if ( missingNormals )
						FillMissingNormals( uniqueVerts, indices );

					var material = materials.Get( mesh.Material, lod );
					var renderMesh = new Mesh( material );
					var morphBounds = mesh.NumFlexes > 0
						? AddMeshMorphs( mdl, mesh, originalToOutput, flexNames, renderMesh, uniqueVerts.Length )
						: null;
					AddBoneBounds( mdl, uniqueVerts, morphBounds, boneBounds );
					if ( lod == 0 )
					{
						var tracePositions = new Vector3[uniqueVerts.Length];
						for ( var i = 0; i < tracePositions.Length; i++ )
							tracePositions[i] = uniqueVerts[i].position;
						builder.AddTraceMesh( tracePositions, indices );
					}
					if ( materials.UsesShader( mesh.Material, lod, "shaders/source1/teeth.shader" ) )
					{
						if ( mesh.MaterialType == 1 )
							throw new NotSupportedException( $"{FullPath}: Teeth requires an MDL mouth mesh, not an eye mesh." );
						var teethVertices = CreateTeethVertices( uniqueVerts, mdl );
						renderMesh.CreateVertexBuffer<TeethVertex>( teethVertices.Length, teethVertices );
					}
					else if ( mesh.MaterialType == 1 )
					{
						var eye = mdl.GetEyeball( bodyPartIndex, modelIndex, mesh.MaterialParam );
						var sourceLighting = material.ShaderName.EndsWith( "eyes.shader", StringComparison.OrdinalIgnoreCase )
							&& material.GetFeature( "F_SOURCE_EYE_REFRACT" ) == 0;
						var eyeVertices = CreateEyeVertices( uniqueVerts, eye, mdl.Bones[eye.Bone].PoseToBone, sourceLighting );
						renderMesh.CreateVertexBuffer<EyeVertex>( eyeVertices.Length, eyeVertices );
					}
					else
					{
						renderMesh.CreateVertexBuffer<SkinnedVertex>( uniqueVerts.Length, uniqueVerts );
					}
					renderMesh.CreateIndexBuffer( indices.Length, indices );
					renderMesh.Bounds = viewBounds;

					builder.AddMesh( renderMesh, lod, bodyGroupNames[bodyPartIndex], modelIndex );
				}
			}
		}
	}

	/// <summary>
	/// A few shipped vertices store a zero normal. Those take the area-weighted normal of their
	/// faces instead.
	/// </summary>
	private static void FillMissingNormals( SkinnedVertex[] vertices, int[] indices )
	{
		var accumulated = new Vector3[vertices.Length];
		for ( var i = 0; i + 2 < indices.Length; i += 3 )
		{
			var a = indices[i];
			var b = indices[i + 1];
			var c = indices[i + 2];
			var face = Vector3.Cross( vertices[b].position - vertices[a].position, vertices[c].position - vertices[a].position );
			accumulated[a] += face;
			accumulated[b] += face;
			accumulated[c] += face;
		}
		for ( var i = 0; i < vertices.Length; i++ )
		{
			if ( vertices[i].normal.LengthSquared >= 1e-12f )
				continue;
			vertices[i].normal = accumulated[i].LengthSquared > 1e-20f ? accumulated[i].Normal : Vector3.Up;
		}
	}

	private readonly record struct VertexTransform( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Position )
	{
		public Vector3 Direction( Vector3 value ) => X * value.x + Y * value.y + Z * value.z;
		public Vector3 Point( Vector3 value ) => Direction( value ) + Position;
	}

	private static SkinnedVertex TransformVertex( SkinnedVertex vertex, VertexTransform transform )
	{
		vertex.position = transform.Point( vertex.position );
		vertex.normal = transform.Direction( vertex.normal );
		vertex.tangent = new Vector4( transform.Direction( new Vector3( vertex.tangent.x, vertex.tangent.y, vertex.tangent.z ) ), vertex.tangent.w );
		return vertex;
	}

	private static void GetBlendWeights( StudioBoneWeight weights, int boneCount, out Color32 indices, out Color32 blend )
	{
		var count = (int)weights.NumBones;
		if ( count > 4 )
			throw new InvalidDataException( "MDL vertex has more than four bone influences." );
		for ( var i = 0; i < count; i++ )
		{
			var bone = weights.GetBone( i );
			if ( bone >= boneCount )
				throw new InvalidDataException( "MDL vertex references an invalid bone." );
			if ( bone >= MaxSkinnedBones )
				throw new NotSupportedException( $"MDL vertex references bone {bone}; skinned models can address only {MaxSkinnedBones} bones." );
		}

		if ( count <= 1 )
		{
			indices = new Color32( count == 1 ? (byte)weights.Bone0 : (byte)0, 0, 0, 0 );
			blend = new Color32( 255, 0, 0, 0 );
			return;
		}

		// Quantize to bytes that sum to exactly 255, giving the remainder to the largest fractions.
		Span<double> scaled = stackalloc double[4];
		Span<int> quantized = stackalloc int[4];
		double total = 0;
		for ( var i = 0; i < count; i++ )
		{
			var weight = weights.GetWeight( i );
			if ( !float.IsFinite( weight ) || weight < 0 )
				throw new InvalidDataException( "MDL vertex has invalid bone weights." );
			total += weight;
		}
		if ( total <= 0 )
			throw new InvalidDataException( "MDL vertex has invalid bone weights." );
		var remainder = 255;
		for ( var i = 0; i < count; i++ )
		{
			scaled[i] = weights.GetWeight( i ) / total * 255;
			quantized[i] = (int)scaled[i];
			scaled[i] -= quantized[i];
			remainder -= quantized[i];
		}
		while ( remainder-- > 0 )
		{
			var best = 0;
			for ( var i = 1; i < count; i++ )
				if ( scaled[i] > scaled[best] )
					best = i;
			quantized[best]++;
			scaled[best] = -1;
		}

		indices = new Color32( (byte)weights.Bone0, (byte)weights.Bone1,
			count > 2 ? (byte)weights.Bone2 : (byte)0, count > 3 ? (byte)weights.Bone3 : (byte)0 );
		blend = new Color32( (byte)quantized[0], (byte)quantized[1], (byte)quantized[2], (byte)quantized[3] );
	}

	[StructLayout( LayoutKind.Sequential )]
	public struct SkinnedVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Color32 blendIndices, Color32 blendWeights )
	{
		[VertexLayout.Position]
		public Vector3 position = position;

		[VertexLayout.Normal]
		public Vector3 normal = normal;

		[VertexLayout.Tangent]
		public Vector4 tangent = tangent;

		[VertexLayout.TexCoord]
		public Vector2 texcoord = texcoord;

		[VertexLayout.BlendIndices]
		public Color32 blendIndices = blendIndices;

		[VertexLayout.BlendWeight]
		public Color32 blendWeights = blendWeights;

		public static readonly VertexAttribute[] Layout =
		[
			new ( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ),
			new ( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ),
			new ( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 4 ),
			new ( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ),
			new ( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ),
			new ( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 )
		];
	}
}
