using System;
using System.Runtime.InteropServices;
using SithEngine.Sith;

namespace SithEngine;

public sealed class Model3doLoader( GobEntry entry ) : ResourceLoader<SithMount>
{
	private readonly record struct MaterialKey( int MaterialIndex, bool Translucent, bool Fullbright, byte PartGroup );

	private const byte PartBody = 0;
	private const byte PartFallbackHand = 1;
	private const byte PartWeapon = 2;
	private const byte PartRightArm = 3;

	private sealed class MeshBatch
	{
		public readonly List<SkinnedVertex> SkinnedVertices = [];
		public readonly List<SimpleVertex> StaticVertices = [];
		public readonly List<int> Indices = [];
	}

	protected override object Load()
	{
		var model3do = Model3do.Parse( entry.ReadBytes(), entry.InternalPath );
		var builder = Model.Builder.WithName( Path );

		if ( model3do.GeoSets.Count == 0 )
			return builder.Create();

		var meshes = model3do.GeoSets[0];
		float scale = Host.UnitScale;

		// Precompute .MAT dimensions and S&box materials for every referenced material slot.
		var matUrls = new List<string>( model3do.Materials.Length + 4 );
		var matSizes = new List<(int Width, int Height)>( model3do.Materials.Length + 4 );
		foreach ( var matName in model3do.Materials )
		{
			matUrls.Add( Host.FindMaterialUrl( matName ) );
			matSizes.Add( Host.GetMaterialDimensions( matName ) );
		}

		bool hasHierarchy = model3do.HierarchyNodes.Length > 0;
		var boneNames = hasHierarchy
			? UniqueBoneNames( model3do.HierarchyNodes )
			: [];

		SithMatrix34[] jointTransforms = [];
		SithMatrix34[] meshTransforms = [];
		if ( hasHierarchy )
		{
			model3do.ComputeHierarchyTransforms( out jointTransforms, out meshTransforms );
		}

		var boneBounds = new BBox?[boneNames.Length];
		var batches = new Dictionary<MaterialKey, MeshBatch>();
		var tracePositions = new List<Vector3>();
		var traceIndices = new List<int>();
		var collisionPoints = new List<Vector3>();
		bool hasFallbackHand = false;
		bool hasWeaponGroup = false;
		bool hasRightArmGroup = false;

		if ( hasHierarchy )
		{
			BuildTopologicalOrder( model3do.HierarchyNodes, out var topoOrder, out var nodeToBoneIndex );

			// Identify toggleable weapon (joint 3) and right-arm (joint 5) subtrees from the model's .PUP for authentic AmputateJoint support.
			var stem = System.IO.Path.GetFileNameWithoutExtension( entry.FileName );
			bool isKyleRig = stem.StartsWith( "ky", StringComparison.OrdinalIgnoreCase );
			var weaponNodes = new HashSet<int>();
			var rightArmNodes = new HashSet<int>();
			if ( !isKyleRig && Host is not null )
			{
				var primaryPup = Host.GetPuppetsForModel( entry.FileName, model3do.HierarchyNodes.Length ).FirstOrDefault();
				if ( primaryPup is not null )
				{
					if ( primaryPup.Joints.TryGetValue( 3, out int weapRoot ) &&
						(uint)weapRoot < (uint)model3do.HierarchyNodes.Length &&
						model3do.HierarchyNodes[weapRoot]?.MeshIndex >= 0 )
					{
						CollectNodeSubtree( model3do.HierarchyNodes, weapRoot, weaponNodes );
					}

					if ( primaryPup.Joints.TryGetValue( 5, out int armRoot ) &&
						(uint)armRoot < (uint)model3do.HierarchyNodes.Length )
					{
						CollectNodeSubtree( model3do.HierarchyNodes, armRoot, rightArmNodes );
						rightArmNodes.ExceptWith( weaponNodes );
					}
				}
			}

			for ( int n = 0; n < model3do.HierarchyNodes.Length; n++ )
			{
				var node = model3do.HierarchyNodes[n];
				if ( node is null )
					continue;

				var mesh = (node.MeshIndex >= 0 && node.MeshIndex < meshes.Length) ? meshes[node.MeshIndex] : null;
				int boneIdx = nodeToBoneIndex[n];

				if ( mesh is not null && mesh.GeometryMode != 0 && mesh.Vertices.Length > 0 )
				{
					byte partGroup = weaponNodes.Contains( n )
						? PartWeapon
						: rightArmNodes.Contains( n )
							? PartRightArm
							: PartBody;
					if ( partGroup == PartWeapon ) hasWeaponGroup = true;
					if ( partGroup == PartRightArm ) hasRightArmGroup = true;

					AppendMesh(
						mesh,
						meshTransforms[n],
						jointTransforms[n],
						boneIndex: (byte)Math.Min( boneIdx, 255 ),
						skinned: true,
						scale,
						0,
						partGroup,
						matSizes,
						batches,
						tracePositions,
						traceIndices,
						collisionPoints,
						ref boneBounds[boneIdx] );
				}
				else if ( node.Name.Equals( "k_rhand", StringComparison.OrdinalIgnoreCase ) &&
					Host?.TryLoadModel3do( "fistg.3do" ) is { GeoSets.Count: > 0 } hand3do &&
					hand3do.GeoSets[0].Length > 0 &&
					hand3do.GeoSets[0][0] is { GeometryMode: not 0, Vertices.Length: > 0 } handMesh )
				{
					// Kyle-rigged .3DOs leave k_rhand empty for swappable weapons; attach fistg.3do into a toggleable body group.
					hasFallbackHand = true;
					int matOffset = matUrls.Count;
					foreach ( var handMat in hand3do.Materials )
					{
						matUrls.Add( Host.FindMaterialUrl( handMat ) );
						matSizes.Add( Host.GetMaterialDimensions( handMat ) );
					}

					AppendMesh(
						handMesh,
						meshTransforms[n],
						jointTransforms[n],
						boneIndex: (byte)Math.Min( boneIdx, 255 ),
						skinned: true,
						scale,
						matOffset,
						PartFallbackHand,
						matSizes,
						batches,
						tracePositions,
						traceIndices,
						collisionPoints,
						ref boneBounds[boneIdx] );
				}
			}

			for ( int b = 0; b < topoOrder.Length; b++ )
			{
				int n = topoOrder[b];
				var node = model3do.HierarchyNodes[n];
				var transform = SithMount.ToSboxTransform( jointTransforms[n], scale );
				string parentName = node is not null && node.ParentIndex >= 0 && node.ParentIndex < boneNames.Length && node.ParentIndex != n
					? boneNames[node.ParentIndex]
					: null;

				builder.AddBone( new ModelBuilder.Bone( boneNames[n], parentName, transform.Position, transform.Rotation )
				{
					Bounds = boneBounds[b]
				} );
			}

			AddPuppetAnimations( builder, model3do, topoOrder, scale );
		}
		else
		{
			for ( int m = 0; m < meshes.Length; m++ )
			{
				var mesh = meshes[m];
				if ( mesh is null || mesh.GeometryMode == 0 )
					continue;

				BBox? unusedBounds = null;
				AppendMesh(
					mesh,
					SithMatrix34.Identity,
					SithMatrix34.Identity,
					boneIndex: 0,
					skinned: false,
					scale,
					0,
					PartBody,
					matSizes,
					batches,
					tracePositions,
					traceIndices,
					collisionPoints,
					ref unusedBounds );
			}
		}

		var fallbackMaterial = Material.Load( "materials/default.vmat" );
		foreach ( var (key, batch) in batches )
		{
			if ( batch.Indices.Count < 3 )
				continue;

			Material mat = null;
			if ( key.MaterialIndex >= 0 && key.MaterialIndex < matUrls.Count && matUrls[key.MaterialIndex] is { } url )
				mat = Material.Load( url );

			mat ??= fallbackMaterial;
			if ( (key.Translucent || key.Fullbright) && mat is not null && mat != fallbackMaterial )
			{
				mat = mat.CreateCopy();
				if ( key.Translucent )
				{
					mat.SetFeature( "F_TRANSLUCENT", 1 );
					mat.Attributes.Set( "translucent", 1 );
					mat.Set( "g_flOpacityScale", 0.55f );
				}
				if ( key.Fullbright )
				{
					mat.Set( "SelfIllum", 1.5f );
				}
			}

			var renderMesh = new Mesh( mat );
			if ( hasHierarchy )
			{
				renderMesh.Bounds = BBox.FromPoints( batch.SkinnedVertices.Select( v => v.Position ) );
				renderMesh.CreateVertexBuffer( batch.SkinnedVertices.Count, batch.SkinnedVertices );
			}
			else
			{
				renderMesh.Bounds = BBox.FromPoints( batch.StaticVertices.Select( v => v.position ) );
				renderMesh.CreateVertexBuffer( batch.StaticVertices.Count, batch.StaticVertices );
			}

			renderMesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			if ( hasFallbackHand || hasWeaponGroup || hasRightArmGroup )
			{
				string groupName = key.PartGroup switch
				{
					PartFallbackHand => "rhand",
					PartWeapon => "weapon",
					PartRightArm => "rarm",
					_ => "body"
				};
				builder.AddMesh( renderMesh, groupName, 0 );
			}
			else
			{
				builder.AddMesh( renderMesh );
			}
		}

		if ( traceIndices.Count >= 3 )
			builder.AddTraceMesh( tracePositions, traceIndices );

		if ( collisionPoints.Count >= 4 )
			builder.AddCollisionHull( collisionPoints );
		else if ( model3do.Radius > 0f )
			builder.AddCollisionSphere( model3do.Radius * scale );

		return builder.Create();
	}

	private static void AppendMesh(
		Model3doMesh mesh,
		in SithMatrix34 meshTransform,
		in SithMatrix34 boneTransform,
		byte boneIndex,
		bool skinned,
		float scale,
		int materialOffset,
		byte partGroup,
		List<(int Width, int Height)> matSizes,
		Dictionary<MaterialKey, MeshBatch> batches,
		List<Vector3> tracePositions,
		List<int> traceIndices,
		List<Vector3> collisionPoints,
		ref BBox? boneBounds )
	{
		var blendIndices = new Color32( boneIndex, 0, 0, 0 );
		var blendWeights = new Color32( 255, 0, 0, 0 );

		for ( int i = 0; i < mesh.Vertices.Length; i++ )
		{
			var worldPos = SithMount.ToSboxPoint( meshTransform.TransformPoint( mesh.Vertices[i] ), scale );
			collisionPoints.Add( worldPos );

			// Bone-local bounds relative to the un-pivoted bone transform.
			var boneLocal = SithMount.ToSboxTransform( boneTransform, scale ).PointToLocal( worldPos );
			boneBounds = boneBounds?.AddPoint( boneLocal ) ?? new BBox( boneLocal, boneLocal );
		}

		foreach ( var face in mesh.Faces )
		{
			if ( face is null || face.GeometryMode == 0 || face.VertexIndices.Length < 3 )
				continue;

			bool doubleSided = (face.Type & 0x01) != 0;
			bool translucent = (face.Type & 0x02) != 0;
			bool fullbright = mesh.LightingMode == 0 || face.LightingMode == 0 || face.ExtraLight > 0.05f;
			bool textured = face.GeometryMode == 4 && face.MaterialIndex >= 0;

			int resolvedMatIdx = face.MaterialIndex >= 0 ? materialOffset + face.MaterialIndex : -1;
			var (texW, texH) = (resolvedMatIdx >= 0 && resolvedMatIdx < matSizes.Count)
				? matSizes[resolvedMatIdx]
				: (64, 64);
			float invW = 1f / Math.Max( 1, texW );
			float invH = 1f / Math.Max( 1, texH );

			var key = new MaterialKey( resolvedMatIdx, translucent, fullbright, partGroup );
			if ( !batches.TryGetValue( key, out var batch ) )
				batches[key] = batch = new MeshBatch();

			int count = face.VertexIndices.Length;
			Span<Vector3> polyPos = count <= 32 ? stackalloc Vector3[count] : new Vector3[count];
			Span<Vector3> polyNorm = count <= 32 ? stackalloc Vector3[count] : new Vector3[count];
			Span<Vector2> polyUv = count <= 32 ? stackalloc Vector2[count] : new Vector2[count];

			var faceNormalSbox = SithMount.ToSboxDirection( meshTransform.TransformDirection( face.Normal ) ).Normal;

			for ( int i = 0; i < count; i++ )
			{
				int vi = face.VertexIndices[i];
				var rawPos = (uint)vi < mesh.Vertices.Length ? mesh.Vertices[vi] : Vector3.Zero;
				polyPos[i] = SithMount.ToSboxPoint( meshTransform.TransformPoint( rawPos ), scale );

				Vector3 rawNorm = ((uint)vi < mesh.VertexNormals.Length && mesh.VertexNormals[vi].LengthSquared > 1e-6f)
					? mesh.VertexNormals[vi]
					: face.Normal;
				var nrm = SithMount.ToSboxDirection( meshTransform.TransformDirection( rawNorm ) );
				polyNorm[i] = nrm.LengthSquared > 1e-6f ? nrm.Normal : Vector3.Up;

				int uvi = i < face.UvIndices.Length ? face.UvIndices[i] : -1;
				if ( textured && (uint)uvi < mesh.TexCoords.Length )
				{
					var uv = mesh.TexCoords[uvi];
					polyUv[i] = new Vector2( uv.x * invW, uv.y * invH );
				}
				else
				{
					polyUv[i] = Vector2.Zero;
				}
			}

			// Verify polygon winding against authored face normal using Newell's method (CCW front-face in Source 2).
			bool flipWinding = false;
			if ( faceNormalSbox.LengthSquared > 1e-6f )
			{
				var geoNormal = SithMount.ComputeNewellNormal( polyPos );
				if ( geoNormal.LengthSquared > 1e-10f && Vector3.Dot( geoNormal, faceNormalSbox ) < 0f )
					flipWinding = true;
			}

			EmitPolygon( batch, polyPos, polyNorm, polyUv, skinned, blendIndices, blendWeights, flipWinding );
			if ( doubleSided )
			{
				for ( int i = 0; i < count; i++ )
					polyNorm[i] = -polyNorm[i];

				EmitPolygon( batch, polyPos, polyNorm, polyUv, skinned, blendIndices, blendWeights, !flipWinding );
			}

			int traceBase = tracePositions.Count;
			for ( int i = 0; i < count; i++ )
				tracePositions.Add( polyPos[i] );

			for ( int i = 1; i < count - 1; i++ )
			{
				traceIndices.Add( traceBase );
				traceIndices.Add( traceBase + (flipWinding ? i + 1 : i) );
				traceIndices.Add( traceBase + (flipWinding ? i : i + 1) );
			}
		}
	}

	private static void EmitPolygon(
		MeshBatch batch,
		ReadOnlySpan<Vector3> positions,
		ReadOnlySpan<Vector3> normals,
		ReadOnlySpan<Vector2> uvs,
		bool skinned,
		Color32 blendIndices,
		Color32 blendWeights,
		bool reverseWinding )
	{
		if ( skinned )
		{
			int baseIdx = batch.SkinnedVertices.Count;
			for ( int i = 0; i < positions.Length; i++ )
				batch.SkinnedVertices.Add( new SkinnedVertex( positions[i], normals[i], uvs[i], blendIndices, blendWeights ) );

			for ( int i = 1; i < positions.Length - 1; i++ )
			{
				batch.Indices.Add( baseIdx );
				batch.Indices.Add( baseIdx + (reverseWinding ? i + 1 : i) );
				batch.Indices.Add( baseIdx + (reverseWinding ? i : i + 1) );
			}
		}
		else
		{
			int baseIdx = batch.StaticVertices.Count;
			var tangent = SithMount.ComputeTangent( positions[0], positions[1], positions[2], uvs[0], uvs[1], uvs[2], normals[0] );
			for ( int i = 0; i < positions.Length; i++ )
				batch.StaticVertices.Add( new SimpleVertex( positions[i], normals[i], tangent, uvs[i] ) );

			for ( int i = 1; i < positions.Length - 1; i++ )
			{
				batch.Indices.Add( baseIdx );
				batch.Indices.Add( baseIdx + (reverseWinding ? i + 1 : i) );
				batch.Indices.Add( baseIdx + (reverseWinding ? i : i + 1) );
			}
		}
	}

	private static string[] UniqueBoneNames( Model3doHierarchyNode[] nodes )
	{
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var names = new string[nodes.Length];

		for ( int i = 0; i < nodes.Length; i++ )
		{
			var raw = string.IsNullOrWhiteSpace( nodes[i]?.Name ) ? $"node_{i}" : nodes[i].Name;
			var candidate = raw;
			int suffix = 1;
			while ( !used.Add( candidate ) )
				candidate = $"{raw}_{suffix++}";

			names[i] = candidate;
		}

		return names;
	}

	private static void CollectNodeSubtree( Model3doHierarchyNode[] nodes, int rootIdx, HashSet<int> result )
	{
		if ( (uint)rootIdx >= (uint)nodes.Length || !result.Add( rootIdx ) )
			return;

		for ( int i = 0; i < nodes.Length; i++ )
		{
			if ( nodes[i] is { } n && n.ParentIndex == rootIdx && i != rootIdx )
				CollectNodeSubtree( nodes, i, result );
		}
	}

	private static void BuildTopologicalOrder( Model3doHierarchyNode[] nodes, out int[] topoOrder, out int[] nodeToBoneIndex )
	{
		int count = nodes.Length;
		var order = new List<int>( count );
		var state = new byte[count]; // 0 = unvisited, 1 = visiting, 2 = visited

		void Visit( int index )
		{
			if ( state[index] != 0 )
				return;

			state[index] = 1;
			var node = nodes[index];
			if ( node is not null && node.ParentIndex >= 0 && node.ParentIndex < count && node.ParentIndex != index )
				Visit( node.ParentIndex );

			state[index] = 2;
			order.Add( index );
		}

		for ( int i = 0; i < count; i++ )
			Visit( i );

		topoOrder = [.. order];
		nodeToBoneIndex = new int[count];
		for ( int b = 0; b < topoOrder.Length; b++ )
			nodeToBoneIndex[topoOrder[b]] = b;
	}

	private void AddPuppetAnimations( ModelBuilder builder, Model3do model3do, int[] topoOrder, float scale )
	{
		if ( Host is null || topoOrder.Length == 0 )
			return;

		var addedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var frameTransforms = new Transform[topoOrder.Length];

		var puppets = Host.GetPuppetsForModel( entry.FileName, model3do.HierarchyNodes.Length );
		foreach ( var pup in puppets )
		{
			foreach ( var sub in pup.Submodes )
			{
				var clipName = sub.Mode == 0 ? sub.Submode : $"m{sub.Mode}_{sub.Submode}";
				if ( !addedNames.Add( clipName ) )
					continue;

				var key = Host.TryLoadKeyframe( sub.KeyframeName );
				if ( key is null || key.FrameCount <= 0 || key.Nodes.Length == 0 )
					continue;

				var anim = builder.AddAnimation( clipName, ResolvePlaybackFps( sub, key ) ).WithLooping( sub.IsLooping );
				for ( int f = 0; f < key.FrameCount; f++ )
				{
					EvaluateKeyFramePose( model3do, key, f, topoOrder, scale, frameTransforms );
					anim.AddFrame( frameTransforms );
				}
			}
		}

		foreach ( var extra in Host.GetExtraPuppetAnimationsForModel( entry.FileName, model3do.HierarchyNodes.Length ) )
		{
			if ( !addedNames.Add( extra.ClipName ) )
				continue;

			var key = Host.TryLoadKeyframe( extra.KeyFileName );
			if ( key is null || key.FrameCount <= 0 || key.Nodes.Length == 0 )
				continue;

			float extraFps = extra.ClipName.Contains( "strafe", StringComparison.OrdinalIgnoreCase )
				? 0.45f * 280f
				: (key.Fps > 0f ? key.Fps : 15f);
			var anim = builder.AddAnimation( extra.ClipName, extraFps ).WithLooping( extra.Loop );
			for ( int f = 0; f < key.FrameCount; f++ )
			{
				EvaluateKeyFramePose( model3do, key, f, topoOrder, scale, frameTransforms );
				anim.AddFrame( frameTransforms );
			}
		}

		foreach ( var pov in Host.GetPovAnimationsForModel( entry.FileName ) )
		{
			if ( !addedNames.Add( pov.ClipName ) )
				continue;

			var key = Host.TryLoadKeyframe( pov.KeyFileName );
			if ( key is null || key.FrameCount <= 0 || key.Nodes.Length == 0 )
				continue;

			if ( pov.HoldLastFrameOnly )
			{
				var anim = builder.AddAnimation( pov.ClipName, key.Fps > 0f ? key.Fps : 15f ).WithLooping( true );
				EvaluateKeyFramePose( model3do, key, key.FrameCount - 1, topoOrder, scale, frameTransforms );
				anim.AddFrame( frameTransforms );
				anim.AddFrame( frameTransforms );
			}
			else
			{
				var anim = builder.AddAnimation( pov.ClipName, key.Fps > 0f ? key.Fps : 15f ).WithLooping( pov.Loop );
				for ( int f = 0; f < key.FrameCount; f++ )
				{
					EvaluateKeyFramePose( model3do, key, f, topoOrder, scale, frameTransforms );
					anim.AddFrame( frameTransforms );
				}
			}
		}
	}

	private static void EvaluateKeyFramePose( Model3do model3do, KeyFile key, int frameIndex, int[] topoOrder, float scale, Transform[] frameTransforms )
	{
		for ( int b = 0; b < topoOrder.Length; b++ )
		{
			int n = topoOrder[b];
			var node = model3do.HierarchyNodes[n];
			var bindPos = node?.Position ?? Vector3.Zero;
			var bindRot = node?.Rotation ?? Vector3.Zero;
			var (pos, rot) = key.EvaluateNode( n, frameIndex, bindPos, bindRot );
			frameTransforms[b] = SithMount.ToSboxTransform( SithMatrix34.Build( rot, pos ), scale );
		}
	}

	private static float ResolvePlaybackFps( PupSubmode sub, KeyFile key )
	{
		if ( (sub.Flags & 0x01) == 0 )
			return key.Fps;

		// Locomotion submodes with flag 0x01 advance at |vel_jku| * 280 frames/sec in Sith Engine.
		if ( sub.Submode.Equals( "run", StringComparison.OrdinalIgnoreCase ) )
			return 1.1f * 280f;
		if ( sub.Submode.StartsWith( "crouch", StringComparison.OrdinalIgnoreCase ) )
			return 0.35f * 280f;
		if ( sub.Submode.StartsWith( "turn", StringComparison.OrdinalIgnoreCase ) )
			return 0.045f * 280f;

		return 0.45f * 280f;
	}
}

[StructLayout( LayoutKind.Sequential )]
public struct SkinnedVertex( Vector3 position, Vector3 normal, Vector2 texcoord, Color32 blendIndices, Color32 blendWeights )
{
	[VertexLayout.Position]
	public Vector3 Position = position;

	[VertexLayout.Normal]
	public Vector3 Normal = normal;

	[VertexLayout.TexCoord]
	public Vector2 Texcoord = texcoord;

	[VertexLayout.BlendIndices]
	public Color32 BlendIndices = blendIndices;

	[VertexLayout.BlendWeight]
	public Color32 BlendWeights = blendWeights;
}
