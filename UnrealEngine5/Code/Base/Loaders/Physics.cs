namespace UnrealEngine5;

internal static class Physics
{
	static float BodyMass( GameMount mount, BodyData data, Surface surface )
	{
		var loader = surface is null ? null : mount.GetByPath( surface.ResourcePath ) as SurfaceLoader;
		return data.CalculateMass( surface?.Density ?? 1000f, loader?.MassPower ?? PhysicalMaterialData.DefaultMassPower );
	}

	public static void AddCollision( GameMount mount, ModelBuilder builder, PackageData source, MeshData mesh )
	{
		if ( mesh.Body <= 0 ) return;
		var data = new BodyData( source, mesh.Body, false );
		if ( data.Disabled ) return;
		if ( !data.Complex && data.Shapes.Count > 0 )
		{
			var surface = mount.LoadSurface( data.MaterialOverride ?? data.PhysicalMaterial );
			AddShapes( builder.AddBody( BodyMass( mount, data, surface ), surface ), data );
			return;
		}

		// Use the section material for triangle collision, falling back to the body.
		string SectionSurface( MeshData.Section part )
		{
			var material = mesh.Materials.ElementAtOrDefault( part.Material );
			return data.MaterialOverride ?? mount.MaterialSurface( material ) ?? data.PhysicalMaterial;
		}

		var level = mesh.Levels[Math.Clamp( mesh.CollisionLod, 0, mesh.Levels.Length - 1 )];
		var groups = level.Sections.Where( part => part.Collision && part.Triangles > 0 )
			.GroupBy( SectionSurface, StringComparer.OrdinalIgnoreCase ).ToArray();
		if ( groups.Length == 0 ) return;

		var basis = mount.LoadSurface( groups.Length == 1 ? groups[0].Key : data.PhysicalMaterial );
		if ( basis is not null ) builder.WithSurface( basis.ResourcePath );
		float mass = BodyMass( mount, data, basis );
		if ( mass > 0 ) builder.WithMass( mass );

		for ( int i = 0; i < groups.Length; i++ )
		{
			if ( groups.Length > 1 ) builder.AddSurface( mount.LoadSurface( groups[i].Key ) );
			foreach ( var part in groups[i] )
			{
				var positions = new Vector3[part.VertexCount];
				for ( int j = 0; j < positions.Length; j++ ) positions[j] = Geometry.Position( level, part.FirstVertex + j );

				byte[] triangles = null;
				if ( groups.Length > 1 )
				{
					triangles = new byte[part.Triangles];
					Array.Fill( triangles, checked((byte)i) );
				}
				var indices = new int[checked(part.Triangles * 3)];
				Geometry.ReadIndices( level, part, indices );
				builder.AddCollisionMesh( positions, indices, triangles );
			}
		}
	}

	static void AddShapes( PhysicsBodyBuilder body, BodyData data )
	{
		foreach ( var shape in data.Shapes )
		{
			var pose = new Transform( shape.Center, shape.Rotation );
			switch ( shape.Kind )
			{
				case 0: body.AddSphere( new Sphere( shape.Center, shape.Size.x ) ); break;
				case 1: body.AddBox( shape.Size * 0.5f, pose ); break;
				case 2:
					var half = shape.Rotation.Up * (shape.Size.y * 0.5f);
					body.AddCapsule( new Capsule( shape.Center - half, shape.Center + half, shape.Size.x ) );
					break;
				case 3: body.AddHull( shape.Points, pose ); break;
			}
		}
	}

	public static void AddRagdoll( GameMount mount, ModelBuilder builder, PackageData physics, Dictionary<string, MeshData.Bone> bones )
	{
		if ( physics is null ) return;
		var asset = new PhysicsAsset( physics );
		var limbs = new Limb[asset.Bodies.Length];
		var bodies = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < asset.Bodies.Length; i++ )
		{
			var data = new BodyData( physics, asset.Bodies[i], true );
			// An animation-driven anchor cannot be a free body in a ragdoll.
			if ( data.Kinematic || data.Disabled || data.Shapes.Count == 0 || data.Bone is null ) continue;
			if ( !bones.TryGetValue( data.Bone, out var bone ) || !bodies.TryAdd( bone.Name, i ) ) continue;
			var surface = mount.LoadSurface( data.MaterialOverride ?? data.PhysicalMaterial );
			var body = builder.AddBody( BodyMass( mount, data, surface ), surface, bone.Name ).SetBindPose( bone.Bind );
			AddShapes( body, data );
			limbs[i] = new Limb( bodies.Count - 1, body, data.Shapes.Count == 1 ? data.Shapes[0] : null );
		}

		foreach ( int index in asset.Constraints )
		{
			var joint = new JointData( physics, index );
			if ( joint.Parent is null || joint.Child is null ) continue;
			if ( !bodies.TryGetValue( joint.Parent, out int a ) || !bodies.TryGetValue( joint.Child, out int b ) ) continue;
			bool excluded = asset.Exclusions.Remove( a < b ? (a, b) : (b, a) );
			var result = joint.Add( builder, limbs[a].Index, limbs[b].Index, bones[joint.Parent], bones[joint.Child], excluded );
			limbs[a].ConditionInertia( result.Frame1.Position );
			limbs[b].ConditionInertia( result.Frame2.Position );
		}

		foreach ( var (a, b) in asset.Exclusions )
			if ( limbs[a].Body is not null && limbs[b].Body is not null )
				builder.AddCollisionExclusion( limbs[a].Index, limbs[b].Index );
	}

	readonly record struct Limb( int Index, PhysicsBodyBuilder Body, BodyData.Shape Shape )
	{
		// Chaos limits how much joint correction comes from rotation relative to translation.
		// Box3D exposes one inertia multiplier per body. Keep the largest requirement across its anchors.
		public void ConditionInertia( Vector3 anchor )
		{
			if ( Shape is not { Kind: 0 or 2 } || Shape.Size.x <= 0 ) return;

			// Moments per unit mass of a capsule (a sphere when height is zero).
			float r = Shape.Size.x, h = Shape.Size.y;
			float cylinder = h / (h + 4f * r / 3f);
			float axial = (0.4f + 0.1f * cylinder) * r * r;
			float radial = cylinder * (r * r / 4 + h * h / 12)
				+ (1 - cylinder) * (0.4f * r * r + h * (3 * r + 2 * h) / 8);

			var arm = anchor - Shape.Center;
			float across = arm.Cross( Shape.Rotation.Up ).LengthSquared;
			float response = across / axial + (arm.LengthSquared - across) / radial;
			const float rotationRatio = 2f;
			Body.InertiaScale = Math.Max( Body.InertiaScale, response / rotationRatio );
		}
	}
}
