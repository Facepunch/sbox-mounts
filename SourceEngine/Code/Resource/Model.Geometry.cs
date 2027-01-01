using System;
using System.Runtime.InteropServices;

namespace Source1;

internal sealed partial class SourceModelBuilder
{
	private BBox?[] AddGeometry( ModelBuilder builder, MdlFile mdl, VtxFile vtx, MaterialSlots materials,
		BBox viewBounds, string[] bodyGroupNames, string[] flexNames, VertexTransform[] skinTransforms, StaticPropLighting lighting = null,
		bool retainBoneSurfaces = false, bool unskinned = false )
	{
		var boneBounds = new BBox?[mdl.BoneCount];
		if ( vtx == null )
			return boneBounds;
		var surfaces = retainBoneSurfaces ? new Dictionary<int, List<SourceModelBoneSurfaceData.Sample>>() : null;
		for ( var lod = 0; lod < vtx.RenderLodCount; lod++ )
		{
			builder.WithLodDistance( lod, vtx.GetLodSwitchPoint( lod ) );
			AddLodGeometry( builder, mdl, vtx, materials, viewBounds, bodyGroupNames, flexNames, lod, boneBounds, skinTransforms, lighting, surfaces, unskinned );
		}
		// Respawn trees author coarse LODs above 200 (e.g. LOD3 at 320); ModelBuilder's default empty-slot
		// distances (50, 100, ...) would shadow them, so keep unused slots past every authored switch point.
		if ( mdl.IsRespawn && vtx.RenderLodCount > 0 )
		{
			const int MaxModelLods = 8;
			for ( var lod = vtx.RenderLodCount; lod < MaxModelLods; lod++ )
				builder.WithLodDistance( lod, 1e9f );
		}
		if ( surfaces?.Count > 0 )
		{
			builder.WithData( surfaces.OrderBy( entry => entry.Key ).Select( entry =>
			{
				var points = entry.Value.DistinctBy( point => (point.Position, point.TexCoord) ).ToArray();
				// Retain useful spatial coverage without duplicating the complete mesh in metadata.
				var count = Math.Min( 48, points.Length );
				return new SourceModelBoneSurfaceData
				{
					Bone = mdl.GetBoneName( entry.Key ),
					Samples = Enumerable.Range( 0, count ).Select( i => points[i * points.Length / count] ).ToArray()
				};
			} ).ToArray() );
		}
		return boneBounds;
	}

	private void AddLodGeometry( ModelBuilder builder, MdlFile mdl, VtxFile vtx, MaterialSlots materials,
		BBox viewBounds, string[] bodyGroupNames, string[] flexNames, int lod, BBox?[] boneBounds, VertexTransform[] skinTransforms,
		StaticPropLighting lighting, Dictionary<int, List<SourceModelBoneSurfaceData.Sample>> surfaces, bool unskinned = false )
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
					if ( mesh.NumVertices == 0 || !Host.IncludeModelMesh( FullPath, mdl, mesh.Material ) )
						continue;
					if ( materials.IsHidden( mesh.Material, lod ) )
						continue;
					var indexCount = vtx.GetIndexCount( bodyPartIndex, modelIndex, lod, meshIndex );

					if ( indexCount < 3 )
						continue;

					var vertices = vtx.GetVertices( bodyPartIndex, modelIndex, lod, meshIndex );
					var indices = new int[indexCount];
					vtx.GetIndices( bodyPartIndex, modelIndex, lod, meshIndex, indices );
					var meshTangents = vtx.GetTangents( bodyPartIndex, modelIndex, lod, meshIndex );
					var meshColors = vtx.GetVertexColors( bodyPartIndex, modelIndex, lod, meshIndex );

					var vertexCount = 0;
					bool invalidPositions = false;
					var originalToOutput = new int[Math.Min( mesh.NumVertices, ushort.MaxValue + 1 )];
					Array.Fill( originalToOutput, -1 );

					for ( int i = 0; i < indices.Length; i++ )
					{
						var vertexIndex = indices[i];
						var mapped = originalToOutput[vertexIndex];
						if ( mapped == -1 )
						{
							mapped = IsFinite( vertices[vertexIndex].Position ) ? vertexCount++ : -2;
							invalidPositions |= mapped < 0;
							originalToOutput[vertexIndex] = mapped;
						}
						indices[i] = mapped;
					}

					if ( invalidPositions )
					{
						int written = 0;
						for ( int i = 0; i < indices.Length; i += 3 )
						{
							if ( indices[i] < 0 || indices[i + 1] < 0 || indices[i + 2] < 0 ) continue;
							Array.Copy( indices, i, indices, written, 3 );
							written += 3;
						}
						if ( written == 0 ) continue;
						Array.Resize( ref indices, written );
					}
					var uniqueVerts = new SkinnedVertex[vertexCount];
					var vertexTransforms = skinTransforms is null ? null : new VertexTransform[vertexCount];
					var sourceVertexCount = Math.Min( vertices.Length, originalToOutput.Length );
					for ( var vertexIndex = 0; vertexIndex < sourceVertexCount; vertexIndex++ )
					{
						var mapped = originalToOutput[vertexIndex];
						if ( mapped < 0 )
							continue;
						var src = vertices[vertexIndex];

						var boneWeights = src.BoneWeights;
						var pos = new Vector3( src.Position.x, src.Position.y, src.Position.z );
						var norm = new Vector3( src.Normal.x, src.Normal.y, src.Normal.z );
						var tangent = !meshTangents.IsEmpty ? meshTangents[vertexIndex] : default;

						GetBlendWeights( boneWeights, mdl.Bones.Length, out var blendIndices, out var blendWeights );
						if ( vertexTransforms is not null )
							vertexTransforms[mapped] = GetVertexTransform( boneWeights, skinTransforms );

						uniqueVerts[mapped] = new SkinnedVertex( pos, norm, tangent, new Vector2( src.TexCoordX, src.TexCoordY ), blendIndices, blendWeights );
						if ( lod == 0 && surfaces is not null )
						{
							var bone = blendWeights.r >= 243 ? blendIndices.r : blendWeights.g >= 243 ? blendIndices.g
								: blendWeights.b >= 243 ? blendIndices.b : -1;
							if ( bone >= 0 )
							{
								var vertex = vertexTransforms is null ? uniqueVerts[mapped] : TransformVertex( uniqueVerts[mapped], vertexTransforms[mapped] );
								if ( !surfaces.TryGetValue( bone, out var samples ) ) surfaces.Add( bone, samples = [] );
								samples.Add( new( vertex.position, vertex.normal, vertex.texcoord ) );
							}
						}
					}

					for ( int i = 0; i < indices.Length; i += 3 )
						(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);

					var lightingKey = (bodyPartIndex, modelIndex, lod, meshIndex);
					var material = materials.GetForMesh( mesh.Material, lod, lightingKey );
					var renderMesh = new Mesh( material );
					if ( unskinned )
					{
						if ( vertexTransforms is not null )
							for ( var i = 0; i < uniqueVerts.Length; i++ )
								uniqueVerts[i] = TransformVertex( uniqueVerts[i], vertexTransforms[i] );
						var rigidVertices = new Vertex[uniqueVerts.Length];
						for ( var i = 0; i < uniqueVerts.Length; i++ )
						{
							var v = uniqueVerts[i];
							rigidVertices[i] = new Vertex( v.position, v.normal, Vector3.Zero, new Vector4( v.texcoord.x, v.texcoord.y, 0, 0 ) )
							{
								Tangent = v.tangent,
								Color = Color32.White
							};
						}
						if ( !meshColors.IsEmpty )
						{
							for ( var original = 0; original < originalToOutput.Length; original++ )
							{
								var mapped = originalToOutput[original];
								if ( mapped >= 0 && original < meshColors.Length )
									rigidVertices[mapped].Color = meshColors[original];
							}
						}
						renderMesh.CreateVertexBuffer( rigidVertices.Length, rigidVertices );
					}
					else
					{
						var morphBounds = mesh.NumFlexes > 0
							? AddMeshMorphs( mdl, mesh, originalToOutput, flexNames, renderMesh, uniqueVerts.Length, vertexTransforms )
							: null;
						AddBoneBounds( mdl, uniqueVerts, morphBounds, boneBounds );
						if ( lod == 0 )
						{
							var tracePositions = new Vector3[uniqueVerts.Length];
							for ( var i = 0; i < tracePositions.Length; i++ )
								tracePositions[i] = vertexTransforms is not null
									? vertexTransforms[i].Point( uniqueVerts[i].position ) : uniqueVerts[i].position;
							builder.AddTraceMesh( tracePositions, indices );
						}
						if ( materials.UsesShader( mesh.Material, lod, "shaders/source1/teeth.shader" ) )
						{
							if ( mesh.MaterialType == 1 )
								throw new NotSupportedException( $"{FullPath}: Teeth requires an MDL mouth mesh, not an eye mesh." );
							var teethVertices = CreateTeethVertices( uniqueVerts, mdl, vertexTransforms, skinTransforms );
							renderMesh.CreateVertexBuffer<TeethVertex>( teethVertices.Length, teethVertices );
						}
						else if ( mesh.MaterialType == 1 )
						{
							var eye = mdl.GetEyeball( bodyPartIndex, modelIndex, mesh.MaterialParam );
							var eyeVertices = CreateEyeVertices( uniqueVerts, eye, mdl.Bones[eye.Bone].PoseToBone, mdl.GetModel( bodyPartIndex, modelIndex ).EyeBallIndex + mesh.MaterialParam, vertexTransforms );
							renderMesh.CreateVertexBuffer<EyeVertex>( eyeVertices.Length, eyeVertices );
						}
						else if ( !meshColors.IsEmpty )
						{
							var coloredVertices = new ColoredSkinnedVertex[uniqueVerts.Length];
							for ( var original = 0; original < originalToOutput.Length; original++ )
							{
								var mapped = originalToOutput[original];
								if ( mapped < 0 ) continue;
								var vertex = uniqueVerts[mapped];
								if ( vertexTransforms is not null )
									vertex = TransformVertex( vertex, vertexTransforms[mapped] );
								coloredVertices[mapped] = new ColoredSkinnedVertex( vertex, original < meshColors.Length ? meshColors[original] : Color32.White );
							}
							renderMesh.CreateVertexBuffer<ColoredSkinnedVertex>( coloredVertices.Length, coloredVertices );
						}
						else
						{
							if ( vertexTransforms is not null )
								for ( var i = 0; i < uniqueVerts.Length; i++ )
									uniqueVerts[i] = TransformVertex( uniqueVerts[i], vertexTransforms[i] );
							if ( lighting is not null )
							{
								var litVertices = new StaticPropVertex[uniqueVerts.Length];
								for ( var original = 0; original < originalToOutput.Length; original++ )
								{
									var mapped = originalToOutput[original];
									if ( mapped < 0 ) continue;
									var vertex = uniqueVerts[mapped];
									litVertices[mapped] = new StaticPropVertex( vertex,
										lighting.GetColor( lightingKey, original, vertex.position, vertex.normal ) );
								}
								renderMesh.CreateVertexBuffer<StaticPropVertex>( litVertices.Length, litVertices );
							}
							else
								renderMesh.CreateVertexBuffer<SkinnedVertex>( uniqueVerts.Length, uniqueVerts );
						}
					}
					// Reflecting the viewmodel reverses its visible winding. Keep the trace mesh in model space.
					if ( mirrored )
					{
						for ( int i = 0; i < indices.Length; i += 3 )
							(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
					}
					renderMesh.CreateIndexBuffer( indices.Length, indices );
					renderMesh.Bounds = viewBounds;

					builder.AddMesh( renderMesh, lod, bodyGroupNames[bodyPartIndex], modelIndex );
				}
			}
		}
	}

	private readonly record struct VertexTransform( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Position )
	{
		public Vector3 Direction( Vector3 value ) => X * value.x + Y * value.y + Z * value.z;
		public Vector3 Point( Vector3 value ) => Direction( value ) + Position;
	}

	private static VertexTransform GetVertexTransform( StudioBoneWeight weights, VertexTransform[] transforms )
	{
		var x = Vector3.Zero;
		var y = Vector3.Zero;
		var z = Vector3.Zero;
		var position = Vector3.Zero;
		for ( var i = 0; i < Math.Max( 1, (int)weights.NumBones ); i++ )
		{
			var bone = weights.NumBones == 0 ? 0 : i switch { 0 => weights.Bone0, 1 => weights.Bone1, _ => weights.Bone2 };
			var weight = weights.NumBones <= 1 ? 1 : i switch { 0 => weights.Weight0, 1 => weights.Weight1, _ => weights.Weight2 };
			var transform = transforms[bone];
			x += transform.X * weight;
			y += transform.Y * weight;
			z += transform.Z * weight;
			position += transform.Position * weight;
		}
		return new VertexTransform( x, y, z, position );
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
		if ( weights.NumBones > 3
			|| (weights.NumBones > 0 && weights.Bone0 >= boneCount)
			|| (weights.NumBones > 1 && weights.Bone1 >= boneCount)
			|| (weights.NumBones > 2 && weights.Bone2 >= boneCount) )
			throw new InvalidDataException( "VVD vertex references an invalid bone." );

		if ( weights.NumBones <= 1 )
		{
			if ( weights.NumBones == 1 && (!float.IsFinite( weights.Weight0 ) || weights.Weight0 <= 0) )
				throw new InvalidDataException( "VVD vertex has invalid bone weights." );
			indices = new Color32( weights.NumBones == 1 ? weights.Bone0 : (byte)0, 0, 0, 0 );
			blend = new Color32( 255, 0, 0, 0 );
			return;
		}

		double a = weights.Weight0;
		double b = weights.Weight1;
		double c = weights.NumBones > 2 ? weights.Weight2 : 0;
		var total = a + b + c;
		if ( a < 0 || b < 0 || c < 0 || !double.IsFinite( total ) || total <= 0 )
			throw new InvalidDataException( "VVD vertex has invalid bone weights." );

		var scaled0 = a / total * 255;
		var scaled1 = b / total * 255;
		var scaled2 = c / total * 255;
		var w0 = (int)scaled0;
		var w1 = (int)scaled1;
		var w2 = (int)scaled2;
		var remainder = 255 - w0 - w1 - w2;
		var fraction0 = scaled0 - w0;
		var fraction1 = scaled1 - w1;
		var fraction2 = scaled2 - w2;
		while ( remainder-- > 0 )
		{
			if ( fraction0 >= fraction1 && fraction0 >= fraction2 )
			{
				w0++;
				fraction0 = -1;
			}
			else if ( fraction1 >= fraction2 )
			{
				w1++;
				fraction1 = -1;
			}
			else
			{
				w2++;
				fraction2 = -1;
			}
		}

		indices = new Color32( weights.Bone0, weights.Bone1, weights.NumBones > 2 ? weights.Bone2 : (byte)0, 0 );
		blend = new Color32( (byte)w0, (byte)w1, (byte)w2, 0 );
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

	[StructLayout( LayoutKind.Sequential )]
	private struct ColoredSkinnedVertex( SkinnedVertex vertex, Color32 color )
	{
		[VertexLayout.Position]
		public Vector3 Position = vertex.position;
		[VertexLayout.Normal]
		public Vector3 Normal = vertex.normal;
		[VertexLayout.Tangent]
		public Vector4 Tangent = vertex.tangent;
		[VertexLayout.TexCoord]
		public Vector2 TexCoord = vertex.texcoord;
		[VertexLayout.BlendIndices]
		public Color32 BlendIndices = vertex.blendIndices;
		[VertexLayout.BlendWeight]
		public Color32 BlendWeights = vertex.blendWeights;
		[VertexLayout.Color]
		public Color32 Color = color;
	}
}
