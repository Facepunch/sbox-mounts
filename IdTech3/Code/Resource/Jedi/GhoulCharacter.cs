


namespace IdTech3.jedi;

public static class GhoulCharacter
{
	public static readonly Rotation ModelRotation = Rotation.FromYaw( 90 );
	public static GlmMesh.Surface[] VisibleSurfaces( GlmMesh mesh, IReadOnlyDictionary<string, string> skin ) => mesh.Surfaces.Where( s =>
	{
		if ( (s.Flags & 3) != 0 || s.Indices.Length == 0 )
			return false;
		var material = skin.TryGetValue( s.Name, out var mapped ) ? mapped : s.Shader;
		if ( material.ToLowerInvariant() is "off" or "*off" or "nodraw" or "[nomaterial]" )
			return false;
		// Some exporters left the hierarchy's placeholder triangle enabled, but gave it no material.
		return !(string.IsNullOrWhiteSpace( material ) && s.Vertices.Length == 3 && s.Indices.Length == 3);
	} ).ToArray();
	public static Model Build( JediMount mount, string source, string name, string skinPath = null, Md3CollisionMode? collisionMode = null )
	{
		var glm = GlmMesh.Parse( mount.ReadFile( source ) );
		var skeleton = mount.LoadSkeleton( glm );
		var skin = mount.LoadCharacterSkin( source, skinPath );
		var surfaces = VisibleSurfaces( glm, skin );
		if ( surfaces.Length == 0 )
			throw new System.IO.InvalidDataException( "GLM has no visible surfaces" );
		var builder = Model.Builder.WithName( name );
		var boneBounds = GhoulRenderBounds.Calculate( skeleton, surfaces );
		var parents = skeleton.Bones.Select( b => b.Parent ).ToArray();
		if ( mount is JediOutcastMount && glm.AnimationPath.Equals( "models/players/_humanoid/_humanoid.gla", StringComparison.OrdinalIgnoreCase ) )
			RestoreOutcastLimbHierarchy( skeleton, parents );
		var profile = GhoulPhysicsProfiles.Find( source, skeleton );
		if ( profile != null )
			foreach ( var joint in profile.Joints.Where( j => j.Parent != null && j.Swing == 0 && j.Min == 0 && j.Max == 0 ) )
			{
				int bone = Array.FindIndex( skeleton.Bones, b => b.Name.Equals( joint.Bone, StringComparison.OrdinalIgnoreCase ) );
				parents[bone] = Array.FindIndex( skeleton.Bones, b => b.Name.Equals( joint.Parent, StringComparison.OrdinalIgnoreCase ) );
			}

		var order = new List<int>();
		var pending = skeleton.Order.ToList();
		while ( pending.Count > 0 )
		{
			int i = pending.FirstOrDefault( i => parents[i] < 0 || order.Contains( parents[i] ), -1 );
			if ( i < 0 )
				throw new System.IO.InvalidDataException( "Cyclic GLM physics attachment hierarchy" );
			pending.Remove( i );
			order.Add( i );
		}

		var remap = new int[skeleton.Bones.Length];
		for ( int i = 0; i < order.Count; i++ )
			remap[order[i]] = i;
		foreach ( int i in order )
		{
			var b = skeleton.Bones[i];
			builder.AddBone( new ModelBuilder.Bone { Name = b.Name, ParentName = parents[i] < 0 ? null : skeleton.Bones[parents[i]].Name, Position = ModelRotation * b.Bind.Position, Rotation = ModelRotation * b.Bind.Rotation, Bounds = boneBounds[i] } );
		}

		List<Transform> AnimationFrame( Transform[] global ) => order.Select( i => parents[i] < 0 ? new Transform( ModelRotation * global[i].Position, ModelRotation * global[i].Rotation ) : GlaSkeleton.Relative( global[parents[i]], global[i] ) ).ToList();
		builder.AddAnimation( "bind_pose", 1 ).WithLooping( true ).AddFrame( AnimationFrame( skeleton.Bones.Select( b => b.Bind ).ToArray() ) );
		var clips = mount.LoadCharacterClips( glm, skeleton );
		string character = GhoulPhysicsProfiles.ModelName( source );
		// Several named sequences reuse source frames. Decode each frame only once per model build.
		var frameCache = new Dictionary<int, List<Transform>>();
		foreach ( var entry in GhoulAnimations.Select( clips ) )
		{
			var clip = entry.Clip;
			var sequence = builder.AddAnimation( entry.Name, MathF.Abs( clip.Fps ) ).WithLooping( clip.LoopStart >= 0 );
			int seamFrames = (character, clip.Name) switch
			{
				("gonk", "both_walk1" or "both_walk2" or "both_run1") => 4,
				("howler" or "wampa", "both_run1") => 3,
				_ => 0
			};
			bool smoothLoop = seamFrames > 0 && clip.LoopStart == 0 && clip.Count > seamFrames;
			for ( int f = 0; f < clip.Count; f++ )
			{
				int frame = GhoulAnimations.SourceFrame( clip, f );
				if ( !frameCache.TryGetValue( frame, out var pose ) )
				{
					pose = AnimationFrame( skeleton.ModelJointPose( frame ) );
					frameCache.Add( frame, pose );
				}

				if ( smoothLoop && f >= clip.Count - seamFrames )
				{
					// These shipped gait clips have a visible discontinuity at the loop boundary.
					// Close the loop without changing its duration or the cached source frames.
					var first = frameCache[GhoulAnimations.SourceFrame( clip, 0 )];
					float blend = (f - (clip.Count - seamFrames) + 1f) / seamFrames;
					blend = blend * blend * (3 - 2 * blend);
					pose = pose.Select( ( bone, i ) => new Transform(
						Vector3.Lerp( bone.Position, first[i].Position, blend ),
						Rotation.Slerp( bone.Rotation, first[i].Rotation, blend ),
						Vector3.Lerp( bone.Scale, first[i].Scale, blend ) ) ).ToList();
				}

				sequence.AddFrame( pose );
			}
		}

		var vertices = new List<GhoulSkinnedVertex>();
		var indices = new List<int>();
		var ranges = new List<(Material Material, int Start, int Count)>();
		foreach ( var surface in surfaces )
		{
			int first = vertices.Count, start = indices.Count;
			foreach ( var v in surface.Vertices )
			{
				var weights = new int[4];
				var bones = new byte[4];
				for ( int i = 0; i < v.Weights.Length; i++ )
				{
					weights[i] = (int)MathF.Floor( v.Weights[i] * 255 );
					bones[i] = (byte)remap[v.Bones[i]];
				}

				int remainder = 255 - weights.Sum();
				foreach ( int i in Enumerable.Range( 0, v.Weights.Length ).OrderByDescending( i => v.Weights[i] * 255 - weights[i] ).Take( remainder ) )
					weights[i]++;
				var tangent = Vector3.Cross( MathF.Abs( v.Normal.z ) < 0.99f ? Vector3.Up : Vector3.Forward, v.Normal ).Normal;
				vertices.Add( new GhoulSkinnedVertex { Position = ModelRotation * v.Position, Normal = ModelRotation * v.Normal, Tangent = new Vector4( ModelRotation * tangent, 1 ), UV = v.UV, Color = new Color32( 255, 255, 255, 255 ), BoneIndices = new Color32( bones[0], bones[1], bones[2], bones[3] ), BoneWeights = new Color32( (byte)weights[0], (byte)weights[1], (byte)weights[2], (byte)weights[3] ) } );
			}

			indices.AddRange( surface.Indices.Select( i => i + first ) );
			var materialName = skin.TryGetValue( surface.Name, out var mapped ) ? mapped : surface.Shader;
			ranges.Add( (mount.LoadMaterial( materialName ), start, surface.Indices.Length) );
		}

		var mesh = new Mesh( ranges[0].Material );
#pragma warning disable CS0618
		mesh.CreateVertexBuffer( vertices.Count, GhoulSkinnedVertex.Layout, vertices );
#pragma warning restore CS0618
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.SetIndexRange( ranges[0].Start, ranges[0].Count );
		foreach ( var range in ranges.Skip( 1 ) )
			mesh.AddSubMesh( range.Material, range.Start, range.Count, 0, vertices.Count );
		var renderBounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		mesh.Bounds = renderBounds;
		builder.AddMesh( mesh );
		builder.WithViewBounds( renderBounds );
		if ( !source.StartsWith( "models/players/", StringComparison.Ordinal ) || GhoulPhysicsProfiles.IsRigid( source ) )
		{
			// Props and weapons need collision too. Use the same model-space bind geometry as the renderer.
			var collision = surfaces.Select( surface => new Md3Collision.Surface(
				skin.TryGetValue( surface.Name, out var mapped ) ? mapped : surface.Shader,
				surface.Vertices.Select( vertex => ModelRotation * vertex.Position ).ToArray(),
				surface.Indices ) );
			if ( (collisionMode ?? mount.CollisionMode) == Md3CollisionMode.TriangleMesh )
				Md3Collision.Add( builder, collision, mount.IsCollisionSolid, Md3CollisionMode.TriangleMesh );
			else
			{
				var geometry = Md3Collision.Prepare( collision, mount.IsCollisionSolid );
				if ( geometry.Hulls.Count > 0 )
				{
					bool rigidVehicle = GhoulPhysicsProfiles.IsRigid( source );
					var root = skeleton.Bones[skeleton.Order[0]];
					var bind = rigidVehicle ? new Transform( ModelRotation * root.Bind.Position, ModelRotation * root.Bind.Rotation ) : Transform.Zero;
					var body = builder.AddBody( 1, boneName: rigidVehicle ? root.Name : null );
					body.SetBindPose( bind );
					// Bound hull complexity: the legacy ModelBuilder hull path silently drops some GLM weapons.
					var simplify = new PhysicsBodyBuilder.HullSimplify
					{
						Method = PhysicsBodyBuilder.SimplifyMethod.IFR,
						MaxVerts = 64,
						MaxFaces = 128,
						MaxEdges = 192,
						AngleTolerance = 5,
						DistanceTolerance = .1f
					};
					foreach ( var hull in geometry.Hulls )
						body.AddHull( hull.Select( v => bind.Rotation.Inverse * (v - bind.Position) ).ToArray(), simplify: simplify );
				}
			}
		}
		else if ( !GhoulRagdoll.Add( builder, skeleton, surfaces, source ) )
		{
			var bounds = renderBounds;
			float height = bounds.Size.z;
			float radius = MathF.Min( MathF.Max( MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.5f, 1 ), height * 0.5f );
			var center = bounds.Center;
			builder.AddCollisionCapsule( new Vector3( center.x, center.y, bounds.Mins.z + radius ), new Vector3( center.x, center.y, bounds.Maxs.z - radius ), radius );
		}

		return builder.Create();
	}

	private static void RestoreOutcastLimbHierarchy( GlaSkeleton skeleton, int[] parents )
	{
		var indices = skeleton.Bones.Select( ( bone, index ) => (bone.Name, index) )
			.ToDictionary( bone => bone.Name, bone => bone.index, StringComparer.OrdinalIgnoreCase );

		void Attach( string child, string parent )
		{
			if ( indices.TryGetValue( child, out int childIndex ) && indices.TryGetValue( parent, out int parentIndex ) )
				parents[childIndex] = parentIndex;
		}

		// Outcast stores limb and finger transforms under shared torso/pelvis parents.
		// Restore their physical hierarchy while keeping the original model-space poses.
		foreach ( string side in new[] { "l", "r" } )
		{
			Attach( side + "femurX", side + "femurYZ" );
			Attach( side + "tibia", side + "femurYZ" );
			Attach( side + "talus", side + "tibia" );
			Attach( side + "tarsal", side + "talus" );
			Attach( side + "humerusX", side + "humerus" );
			Attach( side + "radius", side + "humerus" );
			Attach( side + "radiusX", side + "radius" );
			Attach( side + "hand", side + "radius" );
			Attach( side == "l" ? "mc5" : "mc7", side + "hand" );
			Attach( side + "hang_tag_bone", side + "hand" );
			for ( int finger = 1; finger <= 5; finger++ )
			{
				string prefix = $"{side}_d{finger}_j";
				Attach( prefix + "1", side + "hand" );
				Attach( prefix + "2", prefix + "1" );
				Attach( prefix + "3", prefix + "2" );
			}
		}
	}
}
