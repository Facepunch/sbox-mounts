using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal static class SkeletalMeshBuilder
{
	// Tower Unite's skeletal meshes face -Y after the Y mirror into sbox space; rotate them to face +X.
	static readonly Rotation Orientation = Rotation.FromYaw( 90f );

	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	public static Model Build( TowerUniteMount host, string packagePath, string modelPath, UeSkeletalMeshData? parsed = null )
	{
		var package = host.ReadPackage( packagePath ) ?? throw new InvalidDataException( $"Missing skeletal mesh package {packagePath}" );
		var mesh = parsed ?? UeSkeletalMesh.Parse( package );
		if ( mesh.Sections.Count == 0 || mesh.NumVertices == 0 || mesh.Bones.Count == 0 )
			throw new InvalidDataException( $"Skeletal mesh {packagePath} has no usable geometry or bones" );

		var vertexSection = new int[mesh.NumVertices];
		Array.Fill( vertexSection, -1 );
		for ( var s = 0; s < mesh.Sections.Count; s++ )
		{
			var section = mesh.Sections[s];
			var start = checked( (int)section.BaseVertexIndex );
			var count = section.NumVertices;
			if ( start < 0 || count < 0 || start + count > mesh.NumVertices )
				throw new InvalidDataException( $"Section vertex range {start}+{count} exceeds {mesh.NumVertices} in {packagePath}" );
			for ( var i = start; i < start + count; i++ )
				if ( vertexSection[i] < 0 ) vertexSection[i] = s;
		}

		var boneNames = BuildBoneNames( mesh );
		var bindSampleLocals = new Transform[mesh.Bones.Count];
		for ( var i = 0; i < mesh.Bones.Count; i++ )
			bindSampleLocals[i] = ToLocalTransform( mesh.Bones[i].BindPose, mesh.Bones[i].Parent < 0 );
		var worldScaled = new Transform[mesh.Bones.Count];
		var rigidWorld = new Transform[mesh.Bones.Count];
		ComposeRigidPose( mesh.Bones, bindSampleLocals, worldScaled, rigidWorld, null );
		var idleWorld = ComputeIdlePose( host, mesh, bindSampleLocals ) ?? rigidWorld;
		var hasIdlePose = !ReferenceEquals( idleWorld, rigidWorld );

		var vertices = new Vertex[mesh.NumVertices];
		var sectionBounds = new BBox?[mesh.Sections.Count];
		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var sectionIndex = vertexSection[i];
			var section = sectionIndex >= 0 ? mesh.Sections[sectionIndex] : mesh.Sections[0];
			ResolveWeights( mesh, section, i, out var bones, out var weights );
			var position = Orientation * Ue4Convert.Point( mesh.Positions[i] );
			var normal = Orientation * Ue4Convert.Vector( mesh.Normals.Length > i ? mesh.Normals[i] : new UeVector3( 0, 0, 1 ) );
			if ( hasIdlePose ) SkinVertex( bones, weights, rigidWorld, idleWorld, ref position, ref normal );
			var vertex = new Vertex
			{
				Position = position,
				Normal = normal,
				Uv = mesh.Uvs.Length > i ? Ue4Convert.Uv( mesh.Uvs[i] ) : default,
				Bones = bones,
				Weights = weights
			};
			vertices[i] = vertex;
			min = new Vector3( MathF.Min( min.x, position.x ), MathF.Min( min.y, position.y ), MathF.Min( min.z, position.z ) );
			max = new Vector3( MathF.Max( max.x, position.x ), MathF.Max( max.y, position.y ), MathF.Max( max.z, position.z ) );
			if ( sectionIndex >= 0 )
			{
				var sectionBox = sectionBounds[sectionIndex] ?? BBox.FromPositionAndSize( position, 0 );
				sectionBounds[sectionIndex] = sectionBox.AddPoint( position );
			}
		}

		var bounds = new BBox { Mins = min, Maxs = max };
		var allIndices = new List<int>( mesh.Sections.Sum( s => s.Indices.Length ) );
		foreach ( var section in mesh.Sections )
		{
			if ( section.Disabled || section.NumTriangles <= 0 || section.Indices.Length == 0 ) continue;
			allIndices.AddRange( section.Indices );
		}
		ComputeTangents( vertices, allIndices );

		var builder = Model.Builder.WithName( modelPath );

		AddBones( builder, mesh, boneNames, idleWorld );
		AddEmbeddedAnimations( host, builder, mesh, bindSampleLocals, rigidWorld );

		var meshCount = 0;
		for ( var s = 0; s < mesh.Sections.Count; s++ )
		{
			var section = mesh.Sections[s];
			if ( section.Disabled || section.NumTriangles <= 0 || section.Indices.Length == 0 ) continue;
			var material = ResolveMaterial( host, mesh, section.MaterialIndex );
			var sectionMesh = new Mesh( material ) { Bounds = sectionBounds[s] ?? bounds };
			sectionMesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			sectionMesh.CreateIndexBuffer( section.Indices.Length, section.Indices );
			builder.AddMesh( sectionMesh );
			meshCount++;
		}
		if ( meshCount == 0 ) throw new InvalidDataException( $"Skeletal mesh {packagePath} has no non-empty sections" );

		var tracePositions = new Vector3[vertices.Length];
		for ( var i = 0; i < vertices.Length; i++ ) tracePositions[i] = vertices[i].Position;
		var traceIndices = allIndices.ToArray();
		builder.AddTraceMesh( tracePositions, traceIndices );
		if ( !BuildRagdollPhysics( host, builder, mesh, boneNames, idleWorld ) )
		{
			var height = bounds.Maxs.z - bounds.Mins.z;
			var radius = Math.Clamp( height * 0.16f, 4f, 12f );
			var center = new Vector3( ( bounds.Mins.x + bounds.Maxs.x ) * 0.5f, ( bounds.Mins.y + bounds.Maxs.y ) * 0.5f, 0f );
			if ( height > radius * 2f )
				builder.AddCollisionCapsule( center + new Vector3( 0, 0, bounds.Mins.z + radius ), center + new Vector3( 0, 0, bounds.Maxs.z - radius ), radius );
			else
				builder.AddCollisionSphere( radius, center + new Vector3( 0, 0, height * 0.5f ) );
		}
		builder.WithViewBounds( bounds );
		builder.WithHullBounds( bounds );
		return builder.Create();
	}

	static string[] BuildBoneNames( UeSkeletalMeshData mesh )
	{
		var names = new string[mesh.Bones.Count];
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < names.Length; i++ )
		{
			var name = string.IsNullOrWhiteSpace( mesh.Bones[i].Name ) ? $"bone_{i}" : mesh.Bones[i].Name;
			while ( !used.Add( name ) ) name += "_";
			names[i] = name;
		}
		return names;
	}

	static void AddBones( ModelBuilder builder, UeSkeletalMeshData mesh, string[] names, Transform[] world )
	{
		for ( var i = 0; i < mesh.Bones.Count; i++ )
		{
			var parent = mesh.Bones[i].Parent;
			builder.AddBone( names[i], world[i].Position, world[i].Rotation, parent >= 0 && parent < names.Length ? names[parent] : null );
		}
	}

	static void ComputeTangents( Vertex[] vertices, List<int> indices )
	{
		var accum = new Vector3[vertices.Length];
		var bitangent = new Vector3[vertices.Length];
		for ( var t = 0; t + 2 < indices.Count; t += 3 )
		{
			var ia = indices[t];
			var ib = indices[t + 1];
			var ic = indices[t + 2];
			if ( (uint)ia >= (uint)vertices.Length || (uint)ib >= (uint)vertices.Length || (uint)ic >= (uint)vertices.Length ) continue;
			var p0 = vertices[ia].Position;
			var e1 = vertices[ib].Position - p0;
			var e2 = vertices[ic].Position - p0;
			var du1 = vertices[ib].Uv - vertices[ia].Uv;
			var du2 = vertices[ic].Uv - vertices[ia].Uv;
			var denom = du1.x * du2.y - du2.x * du1.y;
			if ( MathF.Abs( denom ) < 1e-10f ) continue;
			var r = 1f / denom;
			var sdir = ( e1 * du2.y - e2 * du1.y ) * r;
			var tdir = ( e2 * du1.x - e1 * du2.x ) * r;
			accum[ia] += sdir; accum[ib] += sdir; accum[ic] += sdir;
			bitangent[ia] += tdir; bitangent[ib] += tdir; bitangent[ic] += tdir;
		}
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var n = vertices[i].Normal;
			if ( n.LengthSquared < 1e-12f ) n = Vector3.Up;
			var tangent = accum[i] - n * Vector3.Dot( n, accum[i] );
			if ( tangent.LengthSquared < 1e-12f )
			{
				var axis = MathF.Abs( n.z ) < 0.9f ? Vector3.Up : Vector3.Right;
				tangent = Vector3.Cross( axis, n );
			}
			tangent = tangent.Normal;
			var sign = Vector3.Dot( Vector3.Cross( n, tangent ), bitangent[i] ) < 0 ? -1f : 1f;
			vertices[i].Tangent = new Vector4( tangent.x, tangent.y, tangent.z, sign );
		}
	}

	static void SkinVertex( Color32 bones, Color32 weights, Transform[] refWorld, Transform[] idleWorld, ref Vector3 position, ref Vector3 normal )
	{
		Span<int> ids = [bones.r, bones.g, bones.b, bones.a];
		Span<int> ws = [weights.r, weights.g, weights.b, weights.a];
		var weightSum = 0;
		var result = Vector3.Zero;
		var normalResult = Vector3.Zero;
		var sourcePosition = position;
		var sourceNormal = normal;
		for ( var i = 0; i < 4; i++ )
		{
			var bone = ids[i];
			var weight = ws[i];
			if ( weight <= 0 || bone < 0 || bone >= refWorld.Length || bone >= idleWorld.Length ) continue;
			weightSum += weight;
			var local = refWorld[bone].PointToLocal( sourcePosition );
			result += idleWorld[bone].PointToWorld( local ) * weight;
			var delta = idleWorld[bone].Rotation * refWorld[bone].Rotation.Inverse;
			normalResult += (delta * sourceNormal) * weight;
		}
		if ( weightSum <= 0 ) return;
		if ( result.LengthSquared > 1e-12f ) position = result / weightSum;
		if ( normalResult.LengthSquared > 1e-12f ) normal = normalResult.Normal;
	}

	static TowerUniteMount.UeAnimationInfo? SelectIdleAnimation( IReadOnlyList<TowerUniteMount.UeAnimationInfo> infos )
	{
		TowerUniteMount.UeAnimationInfo? best = null;
		var bestScore = int.MaxValue;
		foreach ( var info in infos )
		{
			if ( info.Additive || string.IsNullOrWhiteSpace( info.Name ) ) continue;
			var lower = info.Name.ToLowerInvariant();
			int score;
			if ( lower == "idle" ) score = 0;
			else if ( lower == "anim_player_idle" ) score = 1;
			else if ( lower.EndsWith( "_idle" ) && !lower.Contains( "crouch" ) && !lower.Contains( "swim" ) && !lower.Contains( "sit" ) && !lower.Contains( "weapon" ) && !lower.Contains( "arcade" ) && !lower.Contains( "vehicle" ) && !lower.Contains( "fishing" ) && !lower.Contains( "bowling" ) && !lower.Contains( "guitar" ) && !lower.Contains( "pooltube" ) ) score = 20 + lower.Length;
			else if ( lower.Contains( "idle" ) && !lower.Contains( "crouch" ) && !lower.Contains( "swim" ) && !lower.Contains( "sit" ) && !lower.Contains( "weapon" ) && !lower.Contains( "arcade" ) && !lower.Contains( "vehicle" ) && !lower.Contains( "fishing" ) && !lower.Contains( "bowling" ) && !lower.Contains( "guitar" ) && !lower.Contains( "pooltube" ) ) score = 200 + lower.Length;
			else continue;
			if ( score < bestScore )
			{
				bestScore = score;
				best = info;
			}
		}
		return best;
	}

	static TowerUniteMount.UeAnimationInfo? SelectOpenDoorAnimation( IReadOnlyList<TowerUniteMount.UeAnimationInfo> infos )
	{
		TowerUniteMount.UeAnimationInfo? best = null;
		var bestScore = int.MaxValue;
		foreach ( var info in infos )
		{
			if ( info.Additive || string.IsNullOrWhiteSpace( info.Name ) ) continue;
			var lower = info.Name.ToLowerInvariant();
			if ( !lower.Contains( "door" ) || !lower.Contains( "open" ) || lower.Contains( "close" ) ) continue;
			var score = lower.EndsWith( "_open" ) || lower.EndsWith( "_open1" ) ? 0 : 10 + lower.Length;
			if ( score < bestScore )
			{
				bestScore = score;
				best = info;
			}
		}
		return best;
	}

	static Transform[]? ComputeIdlePose( TowerUniteMount host, UeSkeletalMeshData mesh, Transform[] refLocals )
	{
		if ( string.IsNullOrEmpty( mesh.SkeletonPackage ) || mesh.Bones.Count == 0 ) return null;
		var source = host.ResolveAnimationSource( mesh );
		if ( source == null || source.Skeleton == null || source.Animations.Count == 0 ) return null;
		if ( !source.SkeletonPackage.Equals( host.CanonicalPackagePath( mesh.SkeletonPackage ), StringComparison.OrdinalIgnoreCase ) ) return null;
		var idle = SelectIdleAnimation( source.Animations );
		var openDoor = idle is null ? SelectOpenDoorAnimation( source.Animations ) : null;
		var info = idle ?? openDoor;
		if ( info is not { } selected ) return null;
		var seq = host.ReadAnimSequence( selected.PackagePath );
		if ( seq == null ) return null;
		var trackCount = Math.Min( UeAnimationCodec.TrackCount( seq ), seq.TrackToSkeletonMap.Length );
		if ( trackCount <= 0 ) return null;
		var sampleTime = idle is null ? seq.SequenceLength : 0f;
		var samples = UeAnimationCodec.SampleLocals( seq, sampleTime );
		if ( samples.Length == 0 ) return null;

		var meshBonesByName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < mesh.Bones.Count; i++ )
			if ( !string.IsNullOrWhiteSpace( mesh.Bones[i].Name ) )
				meshBonesByName.TryAdd( mesh.Bones[i].Name, i );

		var sourceBones = source.Skeleton.Bones;
		var locals = new Transform[refLocals.Length];
		Array.Copy( refLocals, locals, refLocals.Length );
		var mapped = 0;
		for ( var t = 0; t < trackCount && t < samples.Length; t++ )
		{
			var sourceBone = seq.TrackToSkeletonMap[t];
			if ( sourceBone < 0 || sourceBone >= sourceBones.Count ) continue;
			if ( string.IsNullOrWhiteSpace( sourceBones[sourceBone].Name ) ) continue;
			if ( !meshBonesByName.TryGetValue( sourceBones[sourceBone].Name, out var meshBone ) ) continue;
			locals[meshBone] = ToLocalTransform( samples[t], mesh.Bones[meshBone].Parent < 0 );
			mapped++;
		}
		if ( mapped == 0 ) return null;

		var worldScaled = new Transform[mesh.Bones.Count];
		var idleWorld = new Transform[mesh.Bones.Count];
		ComposeRigidPose( mesh.Bones, locals, worldScaled, idleWorld, null );
		return idleWorld;
	}

	static bool BuildRagdollPhysics( TowerUniteMount host, ModelBuilder builder, UeSkeletalMeshData mesh, string[] boneNames, Transform[] rigidWorld )
	{
		if ( string.IsNullOrEmpty( mesh.PhysicsAssetPackage ) ) return false;
		Ue4Package? package;
		try
		{
			package = host.ReadPackage( mesh.PhysicsAssetPackage );
		}
		catch ( Exception )
		{
			return false;
		}
		if ( package == null ) return false;

		UePhysicsAssetData physics;
		try
		{
			physics = UePhysicsAsset.Parse( package );
		}
		catch ( Exception )
		{
			return false;
		}

		var boneIndex = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < mesh.Bones.Count && i < boneNames.Length; i++ )
			if ( !string.IsNullOrWhiteSpace( mesh.Bones[i].Name ) )
				boneIndex.TryAdd( mesh.Bones[i].Name, i );

		var mappedBodies = new List<(UePhysicsBody Body, int Bone)>();
		foreach ( var body in physics.Bodies )
		{
			if ( !body.Shapes.HasShapes ) continue;
			if ( !boneIndex.TryGetValue( body.BoneName, out var bone ) ) continue;
			mappedBodies.Add( (body, bone) );
		}
		if ( mappedBodies.Count < 2 ) return false;

		var surface = Surface.FindByName( "flesh" ) ?? Surface.FindByName( "default" );
		var bodyByBone = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var bodyCount = 0;
		foreach ( var (physicalBody, bone) in mappedBodies )
		{
			var target = builder.AddBody( 0, surface, boneNames[bone] )
				.SetBindPose( rigidWorld[bone] )
				.SetDamping( 0.1f, 0.6f );
			AddRagdollShapes( target, physicalBody.Shapes );
			bodyByBone[physicalBody.BoneName] = bodyCount++;
		}

		foreach ( var constraint in physics.Constraints )
		{
			if ( !bodyByBone.TryGetValue( constraint.Bone1, out var child ) ) continue;
			if ( !bodyByBone.TryGetValue( constraint.Bone2, out var parent ) ) continue;
			if ( child == parent ) continue;

			var frame1 = RagdollConstraintFrame( constraint.Pos1, constraint.PriAxis1, constraint.SecAxis1 );
			var frame2 = RagdollConstraintFrame( constraint.Pos2, constraint.PriAxis2, constraint.SecAxis2 );
			var swingLocked = constraint.Swing1Motion == UeConstraintMotion.Locked && constraint.Swing2Motion == UeConstraintMotion.Locked;
			var twistLocked = constraint.TwistMotion == UeConstraintMotion.Locked;
			if ( swingLocked && twistLocked )
			{
				builder.AddFixedJoint( child, parent, frame1, frame2, false );
				continue;
			}

			var ball = builder.AddBallJoint( child, parent, frame1, frame2, false );
			if ( constraint.Swing1Motion != UeConstraintMotion.Free || constraint.Swing2Motion != UeConstraintMotion.Free )
			{
				var swing = 0f;
				if ( constraint.Swing1Motion == UeConstraintMotion.Limited ) swing = MathF.Max( swing, constraint.Swing1LimitDegrees );
				if ( constraint.Swing2Motion == UeConstraintMotion.Limited ) swing = MathF.Max( swing, constraint.Swing2LimitDegrees );
				ball.WithSwingLimit( Math.Clamp( swing, 0f, 89.1f ) );
			}
			if ( constraint.TwistMotion != UeConstraintMotion.Free )
			{
				var twist = constraint.TwistMotion == UeConstraintMotion.Locked ? 0f : Math.Clamp( constraint.TwistLimitDegrees, 0f, 180f );
				ball.WithTwistLimit( -twist, twist );
			}
		}
		return true;
	}

	static void AddRagdollShapes( PhysicsBodyBuilder body, UeCollisionShapeData shapes )
	{
		const float k = Ue4Convert.InchesPerCentimeter;
		foreach ( var sphere in shapes.Spheres )
		{
			var radius = sphere.Radius * k;
			if ( radius > 0f && float.IsFinite( radius ) )
				body.AddSphere( new Sphere( LocalShapePoint( sphere.Center ), radius ) );
		}
		foreach ( var box in shapes.Boxes )
		{
			var extents = new Vector3( box.X * 0.5f * k, box.Y * 0.5f * k, box.Z * 0.5f * k );
			if ( extents.x <= 0f || extents.y <= 0f || extents.z <= 0f ) continue;
			var transform = new Transform( LocalShapePoint( box.Center ), LocalShapeRotation( box.Rotation ) );
			body.AddBox( extents, transform );
		}
		foreach ( var sphyl in shapes.Sphyls )
		{
			var radius = sphyl.Radius * k;
			if ( radius <= 0f || !float.IsFinite( radius ) ) continue;
			var center = LocalShapePoint( sphyl.Center );
			var axis = LocalShapeAxisZ( sphyl.Rotation );
			var halfLength = MathF.Max( 0f, sphyl.Length ) * 0.5f * k;
			body.AddCapsule( new Capsule( center - axis * halfLength, center + axis * halfLength, radius ) );
		}
		foreach ( var convex in shapes.Convexes )
		{
			if ( convex.Vertices.Length < 4 ) continue;
			var points = new Vector3[convex.Vertices.Length];
			for ( var i = 0; i < points.Length; i++ ) points[i] = LocalShapePoint( convex.Vertices[i] );
			body.AddHull( points );
		}
	}

	static Vector3 LocalShapePoint( UeVector3 v ) => Ue4Convert.Point( v );

	static Vector3 LocalShapeAxisZ( UeRotator rotation )
	{
		var m = UeMatrix44.FromRotation( rotation );
		var axis = new Vector3( m.M20, -m.M21, m.M22 );
		return axis.LengthSquared > 1e-10f ? axis.Normal : Vector3.Up;
	}

	static Rotation LocalShapeRotation( UeRotator rotation )
	{
		var m = UeMatrix44.FromRotation( rotation );
		var axisX = new Vector3( m.M00, -m.M01, m.M02 );
		var axisZ = new Vector3( m.M20, -m.M21, m.M22 );
		if ( axisX.LengthSquared < 1e-10f || axisZ.LengthSquared < 1e-10f ) return Rotation.Identity;
		return Rotation.LookAt( axisX.Normal, axisZ.Normal );
	}

	static Transform RagdollConstraintFrame( UeVector3 position, UeVector3 primaryAxis, UeVector3 secondaryAxis )
	{
		// UE stores the twist axis as frame X; the sbox solver twists around frame Z.
		var twist = new Vector3( primaryAxis.X, -primaryAxis.Y, primaryAxis.Z );
		if ( twist.LengthSquared < 1e-10f ) twist = Vector3.Right;
		var z = twist.Normal;
		var secondary = new Vector3( -secondaryAxis.X, secondaryAxis.Y, -secondaryAxis.Z );
		var x = secondary - z * Vector3.Dot( secondary, z );
		if ( x.LengthSquared < 1e-10f )
		{
			var reference = MathF.Abs( z.z ) < 0.95f ? Vector3.Up : Vector3.Forward;
			x = reference - z * Vector3.Dot( reference, z );
		}
		var rotation = Rotation.LookAt( x.Normal, z );
		return new Transform( LocalShapePoint( position ), rotation );
	}

	static void ComposeRigidPose( IReadOnlyList<UeBone> bones, Transform[] locals, Transform[] worldScaled, Transform[] rigidWorld, Transform[]? rigidLocal )
	{
		for ( var i = 0; i < bones.Count; i++ )
		{
			var parent = bones[i].Parent;
			var world = parent >= 0 && parent < bones.Count
				? worldScaled[parent].ToWorld( locals[i] )
				: locals[i];
			worldScaled[i] = world;
			rigidWorld[i] = new Transform( world.Position, world.Rotation, Vector3.One );
		}
		if ( rigidLocal == null ) return;
		for ( var i = 0; i < bones.Count; i++ )
		{
			var parent = bones[i].Parent;
			rigidLocal[i] = parent >= 0 && parent < bones.Count
				? rigidWorld[parent].ToLocal( rigidWorld[i] )
				: rigidWorld[i];
		}
	}

	static void AddEmbeddedAnimations( TowerUniteMount host, ModelBuilder builder, UeSkeletalMeshData mesh, Transform[] bindLocals, Transform[] bindWorld )
	{
		if ( string.IsNullOrEmpty( mesh.SkeletonPackage ) || mesh.Bones.Count == 0 ) return;
		var source = host.ResolveAnimationSource( mesh );
		if ( source == null || source.Skeleton == null || source.Animations.Count == 0 ) return;

		var sourceBones = source.Skeleton.Bones;
		if ( sourceBones.Count == 0 ) return;
		var direct = source.SkeletonPackage.Equals( host.CanonicalPackagePath( mesh.SkeletonPackage ), StringComparison.OrdinalIgnoreCase );

		var meshBonesByName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < mesh.Bones.Count; i++ )
			if ( !string.IsNullOrWhiteSpace( mesh.Bones[i].Name ) )
				meshBonesByName.TryAdd( mesh.Bones[i].Name, i );

		var sourceToMesh = new int[sourceBones.Count];
		var targetToSource = new int[mesh.Bones.Count];
		Array.Fill( sourceToMesh, -1 );
		Array.Fill( targetToSource, -1 );
		var mappedBoneCount = 0;
		for ( var i = 0; i < sourceBones.Count; i++ )
		{
			if ( string.IsNullOrWhiteSpace( sourceBones[i].Name ) ) continue;
			if ( !meshBonesByName.TryGetValue( sourceBones[i].Name, out var meshBone ) ) continue;
			if ( targetToSource[meshBone] >= 0 ) continue;
			sourceToMesh[i] = meshBone;
			targetToSource[meshBone] = i;
			mappedBoneCount++;
		}
		if ( mappedBoneCount == 0 ) return;

		var sourceBindLocals = new Transform[sourceBones.Count];
		for ( var i = 0; i < sourceBones.Count; i++ )
			sourceBindLocals[i] = ToLocalTransform( sourceBones[i].BindPose, sourceBones[i].Parent < 0 );
		var sourceRefScaled = new Transform[sourceBones.Count];
		var sourceRefWorld = new Transform[sourceBones.Count];
		ComposeRigidPose( sourceBones, sourceBindLocals, sourceRefScaled, sourceRefWorld, null );

		var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var frame = new Transform[mesh.Bones.Count];
		var workLocals = new Transform[mesh.Bones.Count];
		var rigidWorld = new Transform[mesh.Bones.Count];
		var worldScaled = new Transform[mesh.Bones.Count];
		var sourceWorkScaled = new Transform[sourceBones.Count];
		var sourceAnimWorld = new Transform[sourceBones.Count];
		var targetWorlds = new Transform[mesh.Bones.Count];
		var sourceLocals = direct ? null : new Transform[sourceBones.Count];

		foreach ( var info in source.Animations )
		{
			if ( info.Additive ) continue;
			var seq = host.ReadAnimSequence( info.PackagePath );
			if ( seq == null ) continue;
			var frameCount = seq.NumFrames > 0 ? seq.NumFrames : seq.CompressedNumFrames;
			if ( frameCount <= 0 ) continue;

			var trackCount = Math.Min( UeAnimationCodec.TrackCount( seq ), seq.TrackToSkeletonMap.Length );
			if ( trackCount <= 0 ) continue;
			var trackBones = new int[trackCount];
			var mappedTracks = 0;
			for ( var i = 0; i < trackCount; i++ )
			{
				var boneIndex = seq.TrackToSkeletonMap[i];
				var valid = boneIndex >= 0 && boneIndex < sourceBones.Count;
				trackBones[i] = valid ? boneIndex : -1;
				if ( valid && ( !direct || sourceToMesh[boneIndex] >= 0 ) ) mappedTracks++;
			}
			if ( mappedTracks == 0 ) continue;

			var name = UniqueAnimationName( usedNames, info.Name );
			var fps = frameCount > 1 && seq.SequenceLength > 1e-5f
				? ( frameCount - 1 ) / seq.SequenceLength
				: 30f;
			if ( !float.IsFinite( fps ) || fps <= 0f ) fps = 30f;

			var animation = builder.AddAnimation( name, fps );
			if ( ShouldLoopAnimation( name ) ) animation = animation.WithLooping( true );

			for ( var f = 0; f < frameCount; f++ )
			{
				var time = frameCount > 1 ? f / (frameCount - 1f) * seq.SequenceLength : 0f;
				var samples = UeAnimationCodec.SampleLocals( seq, time );
				if ( direct )
				{
					Array.Copy( bindLocals, workLocals, bindLocals.Length );
					for ( var t = 0; t < trackCount && t < samples.Length; t++ )
					{
						var sourceBone = trackBones[t];
						if ( sourceBone < 0 ) continue;
						var meshBone = sourceToMesh[sourceBone];
						if ( meshBone >= 0 )
							workLocals[meshBone] = ToLocalTransform( samples[t], mesh.Bones[meshBone].Parent < 0 );
					}
					ComposeRigidPose( mesh.Bones, workLocals, worldScaled, rigidWorld, frame );
					animation.AddFrame( frame );
					continue;
				}

				Array.Copy( sourceBindLocals, sourceLocals!, sourceBones.Count );
				for ( var t = 0; t < trackCount && t < samples.Length; t++ )
				{
					var sourceBone = trackBones[t];
					if ( sourceBone >= 0 )
						sourceLocals![sourceBone] = ToLocalTransform( samples[t], sourceBones[sourceBone].Parent < 0 );
				}

				ComposeRigidPose( sourceBones, sourceLocals!, sourceWorkScaled, sourceAnimWorld, null );
				Array.Copy( bindLocals, workLocals, bindLocals.Length );
				for ( var i = 0; i < mesh.Bones.Count; i++ )
				{
					var parent = mesh.Bones[i].Parent;
					var parentWorld = parent >= 0 && parent < mesh.Bones.Count ? targetWorlds[parent] : Transform.Zero;
					var sourceBone = targetToSource[i];
					if ( sourceBone < 0 )
					{
						workLocals[i] = bindLocals[i];
						targetWorlds[i] = parent >= 0 && parent < mesh.Bones.Count ? parentWorld.ToWorld( workLocals[i] ) : workLocals[i];
						continue;
					}

					var sourceRef = sourceRefWorld[sourceBone];
					var sourceAnimated = sourceAnimWorld[sourceBone];
					var targetRef = bindWorld[i];
					var worldDeltaRotation = sourceAnimated.Rotation * sourceRef.Rotation.Inverse;
					var targetWorldRotation = worldDeltaRotation * targetRef.Rotation;

					Vector3 localPosition;
					var sourceParent = sourceBones[sourceBone].Parent;
					if ( parent < 0 || sourceParent < 0 )
					{
						localPosition = targetRef.Position + ( sourceAnimated.Position - sourceRef.Position );
					}
					else
					{
						var sourceLocalDelta = sourceLocals![sourceBone].Position - sourceBindLocals[sourceBone].Position;
						var sourceParentRotation = sourceAnimWorld[sourceParent].Rotation;
						var worldDelta = sourceParentRotation * sourceLocalDelta;
						localPosition = bindLocals[i].Position + ( parentWorld.Rotation.Inverse * worldDelta );
					}

					var localRotation = parent >= 0 && parent < mesh.Bones.Count
						? parentWorld.Rotation.Inverse * targetWorldRotation
						: targetWorldRotation;
					workLocals[i] = new Transform( localPosition, localRotation );
					targetWorlds[i] = parent >= 0 && parent < mesh.Bones.Count ? parentWorld.ToWorld( workLocals[i] ) : workLocals[i];
				}
				ComposeRigidPose( mesh.Bones, workLocals, worldScaled, rigidWorld, frame );
				animation.AddFrame( frame );
			}
			if ( frameCount == 1 ) animation.AddFrame( frame );
		}
	}

	static string UniqueAnimationName( HashSet<string> used, string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) name = "animation";
		var candidate = name;
		var suffix = 2;
		while ( !used.Add( candidate ) ) candidate = $"{name}_{suffix++}";
		return candidate;
	}

	static bool ShouldLoopAnimation( string name ) =>
		name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "loop", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "walk", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "run", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "jog", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "strafe", StringComparison.OrdinalIgnoreCase )
		|| name.Contains( "treading", StringComparison.OrdinalIgnoreCase );

	internal static Transform ToLocalTransform( UeTransform transform, bool root = false )
	{
		const float k = Ue4Convert.InchesPerCentimeter;
		var local = new Transform(
			new Vector3( transform.Translation.X * k, -transform.Translation.Y * k, transform.Translation.Z * k ),
			new Rotation( -transform.Rotation.X, transform.Rotation.Y, -transform.Rotation.Z, transform.Rotation.W ),
			new Vector3( transform.Scale.X, transform.Scale.Y, transform.Scale.Z ) );
		if ( !root ) return local;
		return new Transform( Orientation * local.Position, Orientation * local.Rotation, local.Scale );
	}

	static void ResolveWeights( UeSkeletalMeshData mesh, UeSkeletalSection section, int vertexIndex, out Color32 bones, out Color32 weights )
	{
		if ( mesh.SkinWeightBytes.Length == 0 || mesh.InfluencesPerVertex <= 0 )
		{
			bones = new Color32( 0, 0, 0, 0 );
			weights = new Color32( 255, 0, 0, 0 );
			return;
		}

		var influences = mesh.InfluencesPerVertex;
		var stride = influences * 2;
		var offset = vertexIndex * stride;
		var topBone = new int[4];
		var topWeight = new int[4];
		Array.Fill( topBone, -1 );
		for ( var k = 0; k < influences; k++ )
		{
			var localBone = mesh.SkinWeightBytes[offset + k];
			var weight = mesh.SkinWeightBytes[offset + influences + k];
			if ( weight == 0 || localBone >= section.BoneMap.Length ) continue;
			var bone = section.BoneMap[localBone];
			if ( bone >= mesh.Bones.Count ) continue;

			var slot = 3;
			for ( var j = 0; j < 4; j++ )
			{
				if ( weight > topWeight[j] )
				{
					slot = j;
					break;
				}
			}
			if ( weight <= topWeight[slot] && topBone[slot] >= 0 ) continue;
			for ( var j = 3; j > slot; j-- )
			{
				topWeight[j] = topWeight[j - 1];
				topBone[j] = topBone[j - 1];
			}
			topWeight[slot] = weight;
			topBone[slot] = bone;
		}

		var total = topWeight[0] + topWeight[1] + topWeight[2] + topWeight[3];
		if ( total <= 0 )
		{
			bones = new Color32( 0, 0, 0, 0 );
			weights = new Color32( 255, 0, 0, 0 );
			return;
		}

		var w0 = topWeight[0] * 255 / total;
		var w1 = topWeight[1] * 255 / total;
		var w2 = topWeight[2] * 255 / total;
		var w3 = topWeight[3] * 255 / total;
		var diff = 255 - ( w0 + w1 + w2 + w3 );
		if ( diff != 0 && topBone[0] >= 0 ) w0 += diff;
		bones = new Color32(
			(byte)Math.Max( 0, topBone[0] ),
			(byte)Math.Max( 0, topBone[1] ),
			(byte)Math.Max( 0, topBone[2] ),
			(byte)Math.Max( 0, topBone[3] ) );
		weights = new Color32( (byte)w0, (byte)w1, (byte)w2, (byte)w3 );
	}

	static Material ResolveMaterial( TowerUniteMount host, UeSkeletalMeshData mesh, int slot )
	{
		if ( slot >= 0 && slot < mesh.MaterialPackages.Length )
		{
			var materialPackage = mesh.MaterialPackages[slot];
			if ( !string.IsNullOrEmpty( materialPackage ) && materialPackage.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) )
			{
				try
				{
					var loaded = Material.Load( host.MaterialResourcePath( materialPackage ) );
					if ( loaded is { IsError: false } ) return loaded;
				}
				catch ( Exception )
				{
					// Fall back to the mount's solid material below.
				}
			}
		}

		var fallback = Material.Load( "mount://towerunite/default.vmat" );
		if ( fallback is { IsError: false } ) return fallback;
		return Material.Create( host.MaterialResourcePath( mesh.MaterialPackages.FirstOrDefault( p => !string.IsNullOrEmpty( p ) ) ?? "/Game/Default" ), "shaders/towerunite/pbr.shader" );
	}
}
