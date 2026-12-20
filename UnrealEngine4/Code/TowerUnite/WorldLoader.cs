using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class WorldLoader( string package ) : SceneLoader<TowerUniteMount>
{
	readonly string _package = package;
	readonly TowerUniteMapGeometry _geometry = new();
	readonly CollisionBuilder _collision = new();
	readonly List<PhysicsGroupDescription> _physics = [];
	readonly Dictionary<string, UeMeshGeometry?> _meshCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UeCollisionShapeData?> _collisionCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Package, int Section, string Material), TowerUniteMapGeometry.Part?> _partCache = [];
	string _mapName = string.Empty;
	string _mapSlug = string.Empty;
	Vector3 _boundsMin = new( float.MaxValue, float.MaxValue, float.MaxValue );
	Vector3 _boundsMax = new( float.MinValue, float.MinValue, float.MinValue );
	bool _hasBounds;
	readonly List<Vector3> _instancePositions = [];

	const int MaxPointLights = 64;
	const int MaxShadowedLocalLights = 4;
	static Material? _skyMaterial;

	public override string Title => _mapName;

	protected override void BuildScene()
	{
		var scene = Host.ReadWorld( _package );
		_mapName = _package[( _package.LastIndexOf( '/' ) + 1 )..];
		_mapSlug = Sanitize( _mapName );
		var root = new GameObject( true, Name ) { NetworkMode = NetworkMode.Never };
		var geometry = new GameObject( root, true, "World" ) { IsStatic = true };
		geometry.Tags.Add( "world" );

		BuildMeshInstances( scene, geometry );
		BuildHouseMirrors( root );
		BuildLandscapes( scene, geometry );
		BuildSplines( scene, geometry );
		BuildSkeletalMeshes( scene, root );
		BuildDecals( scene, root );
		BuildLights( scene, root );
		BuildSpawns( scene, root );
		_geometry.Build( geometry, $"{_mapSlug}_aggregate" );
		_collision.Build( geometry, _mapSlug, _physics );
		BuildEnvironment( scene, root );
	}

	void BuildSkeletalMeshes( UeWorldScene scene, GameObject parent )
	{
		if ( scene.SkeletalMeshes.Count == 0 ) return;
		var skeletalRoot = new GameObject( parent, true, "SkeletalMeshes" ) { IsStatic = true };
		foreach ( var mesh in scene.SkeletalMeshes )
		{
			try
			{
				Transform transform;
				try { transform = Ue4Convert.ToTransform( mesh.Transform ); }
				catch ( Exception ) { continue; }
				if ( !IsReasonableInstance( transform ) ) continue;
				// SkeletalMeshBuilder bakes a +90 degree yaw into map skeletal models; cancel it for world placement.
				transform = new Transform( transform.Position, transform.Rotation * Rotation.FromYaw( -90f ), transform.Scale );
				var model = Host.GetOrBuildModel( mesh.MeshPackage, mesh.MaterialOverrides );
				if ( model is not { IsError: false } ) continue;
				var obj = new GameObject( skeletalRoot, true, mesh.MeshPackage[( mesh.MeshPackage.LastIndexOf( '/' ) + 1 )..] ) { IsStatic = true };
				obj.WorldTransform = transform;
				var renderer = obj.AddComponent<ModelRenderer>();
				renderer.Model = model;
				renderer.RenderType = ModelRenderer.ShadowRenderType.On;
			}
			catch ( Exception )
			{
				// Skip a malformed skeletal model; the rest of the map still loads.
			}
		}
	}

	void BuildDecals( UeWorldScene scene, GameObject parent )
	{
		if ( scene.Decals.Count == 0 ) return;
		var decalsRoot = new GameObject( parent, true, "Decals" ) { IsStatic = true };
		var materialCache = new Dictionary<string, UeMaterialDescription?>( StringComparer.OrdinalIgnoreCase );
		var textureCache = new Dictionary<string, Texture?>( StringComparer.OrdinalIgnoreCase );
		foreach ( var decal in scene.Decals )
		{
			try
			{
				if ( !materialCache.TryGetValue( decal.MaterialPackage, out var description ) )
				{
					description = null;
					var materialPackage = Host.ReadPackage( decal.MaterialPackage );
					if ( materialPackage != null )
						description = UeMaterial.Resolve( materialPackage, decal.MaterialPackage, Host );
					materialCache[decal.MaterialPackage] = description;
				}
				if ( description == null ) continue;
				var colorTexture = LoadDecalTexture( description.ColorTexture ?? description.OpacityTexture );
				if ( colorTexture == null ) continue;
				var transform = Ue4Convert.ToDecalTransform( decal.Transform );
				if ( !IsReasonableInstance( transform ) ) continue;
				var obj = new GameObject( decalsRoot, true, "Decal" ) { IsStatic = true };
				obj.WorldTransform = transform;
				var decalComponent = obj.AddComponent<Decal>();
				decalComponent.Size = new Vector2( decal.Size.Y * Ue4Convert.InchesPerCentimeter, decal.Size.Z * Ue4Convert.InchesPerCentimeter );
				decalComponent.Depth = decal.Size.X * Ue4Convert.InchesPerCentimeter;
				var tint = new Color( description.ColorTint.X, description.ColorTint.Y, description.ColorTint.Z, 1f );
				var setup = obj.AddComponent<MapDecalSetup>();
				setup.SetupId = MapDecalStore.Add( colorTexture, LoadDecalTexture( description.NormalTexture ), tint );
			}
			catch ( Exception )
			{
				// Skip malformed or unsupported decal materials; the rest of the map still loads.
			}
		}

		Texture? LoadDecalTexture( string? texturePath )
		{
			if ( string.IsNullOrEmpty( texturePath ) ) return null;
			if ( textureCache.TryGetValue( texturePath, out var cached ) ) return cached;
			Texture? texture = null;
			try
			{
				var loaded = Texture.Load( Host.TextureResourcePath( texturePath ) );
				if ( loaded is { IsError: false } ) texture = loaded;
			}
			catch ( Exception )
			{
				texture = null;
			}
			textureCache[texturePath] = texture;
			return texture;
		}
	}

	protected override void OnSceneUnloaded()
	{
		_geometry.Clear();
		_physics.Clear();
		_meshCache.Clear();
		_collisionCache.Clear();
		_partCache.Clear();
		_instancePositions.Clear();
		Host.ReleaseSceneModels();
	}

	bool IsHiddenDebugMesh( UeMeshInstance mesh )
	{
		if ( !_mapName.Contains( "Bedzoom", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( mesh.ActorClass.Contains( "Pickup", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( IsHiddenTrackCollider( mesh ) ) return false;
		if ( !mesh.MeshPackage.StartsWith( "/Engine/BasicShapes/", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}

	bool IsPassableDoor( UeMeshInstance mesh )
	{
		if ( !_mapName.Contains( "C_House", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( mesh.ActorClass.Contains( "Door", StringComparison.OrdinalIgnoreCase ) ) return true;
		return mesh.MeshPackage.Contains( "modularDoor", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "CondoSlidingDoor", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "SlidingGlassHouse_Door", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "GarageDoor", StringComparison.OrdinalIgnoreCase );
	}

	bool IsHiddenTrackCollider( UeMeshInstance mesh )
	{
		if ( !_mapName.Contains( "Bedzoom", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.EndsWith( "/HiddenTrack", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	void BuildMeshInstances( UeWorldScene scene, GameObject parent )
	{
		foreach ( var mesh in scene.Meshes )
		{
			if ( string.IsNullOrEmpty( mesh.MeshPackage ) ) continue;
			if ( IsSkyOrBackdropPackage( mesh.MeshPackage ) ) continue;
			if ( IsHiddenDebugMesh( mesh ) ) continue;
			Transform transform;
			try
			{
				transform = Ue4Convert.ToTransform( mesh.Transform );
			}
			catch ( Exception )
			{
				continue;
			}
			if ( !IsReasonableInstance( transform ) ) continue;
			var hideVisual = mesh.ActorHidden || IsHiddenTrackCollider( mesh );
			if ( !hideVisual ) AddBoundsPoint( transform.Position );
			var geometry = GetGeometry( mesh.MeshPackage );
			if ( geometry == null ) continue;

			if ( !hideVisual )
			{
				var shadows = !IsFoliagePackage( mesh.MeshPackage );
				for ( var sectionIndex = 0; sectionIndex < geometry.Sections.Count; sectionIndex++ )
				{
					var section = geometry.Sections[sectionIndex];
					if ( section.NumTriangles <= 0 ) continue;
					var material = StaticMeshBuilder.ResolveMaterial( Host, geometry, mesh.MaterialOverrides, section.MaterialIndex );
					var materialKey = material.ResourcePath ?? string.Empty;
					var key = (mesh.MeshPackage, sectionIndex, materialKey);
					if ( !_partCache.TryGetValue( key, out var part ) )
					{
						part = TowerUniteMapGeometry.CreatePart( geometry, sectionIndex, material, shadows );
						_partCache[key] = part;
					}
					if ( part != null ) _geometry.Add( part, transform );
				}
			}

			if ( mesh.Collidable && ShouldCollide( mesh.MeshPackage ) && !IsPassableDoor( mesh ) )
				_collision.AddGeometry( geometry, transform, GetCollision( mesh.MeshPackage ) );
		}
	}

	void BuildHouseMirrors( GameObject root )
	{
		if ( !_mapName.Contains( "C_House", StringComparison.OrdinalIgnoreCase ) ) return;
		const string package = "/Game/CondoTest/models/map_detail/mirrorfixture";
		var geometry = GetGeometry( package );
		if ( geometry == null ) return;
		var rotation = Rotation.FromYaw( 90f );
		var placements = new[]
		{
			// Upstairs bathroom, west face of the vanity wall; back at the wall plane, mirror facing -X.
			new Vector3( -175.08f - 0.47f, -5f + 3.17f, 181f - 0.86f ),
			// Basement, west face of the wall beside the kitchen; centered on the basement mirror zone.
			new Vector3( -224.47f - 0.47f, -44f + 3.17f, 55f - 0.86f )
		};
		for ( var sectionIndex = 0; sectionIndex < geometry.Sections.Count; sectionIndex++ )
		{
			var section = geometry.Sections[sectionIndex];
			if ( section.NumTriangles <= 0 ) continue;
			var material = StaticMeshBuilder.ResolveMaterial( Host, geometry, [], section.MaterialIndex );
			var key = (package, sectionIndex, material.ResourcePath ?? string.Empty);
			if ( !_partCache.TryGetValue( key, out var part ) )
			{
				part = TowerUniteMapGeometry.CreatePart( geometry, sectionIndex, material, shadows: true );
				_partCache[key] = part;
			}
			if ( part == null ) continue;
			foreach ( var position in placements )
				_geometry.Add( part, new Transform( position, rotation, Vector3.One ) );
		}

		var glass = Material.Create( "towerunite/mirror.vmat", "shaders/towerunite/pbr.shader" );
		if ( glass is not { IsError: false } ) return;
		glass.Set( "g_vColorTint", new Vector3( 0.78f, 0.82f, 0.86f ) );
		glass.Set( "g_flRoughness", 0.025f );
		glass.Set( "g_flMetalness", 1f );
		foreach ( var position in placements )
		{
			var x = position.x - 13.96f - 0.05f;
			var y0 = position.y - 34f;
			var y1 = position.y + 28f;
			var z0 = position.z - 18f;
			var z1 = position.z + 18f;
			var vertices = new[]
			{
				new TowerUniteMapGeometry.MapVertex { Position = new Vector3( x, y0, z0 ), Normal = new Vector3( -1, 0, 0 ), Uv = new Vector2( 0, 1 ) },
				new TowerUniteMapGeometry.MapVertex { Position = new Vector3( x, y0, z1 ), Normal = new Vector3( -1, 0, 0 ), Uv = new Vector2( 0, 0 ) },
				new TowerUniteMapGeometry.MapVertex { Position = new Vector3( x, y1, z1 ), Normal = new Vector3( -1, 0, 0 ), Uv = new Vector2( 1, 0 ) },
				new TowerUniteMapGeometry.MapVertex { Position = new Vector3( x, y1, z0 ), Normal = new Vector3( -1, 0, 0 ), Uv = new Vector2( 1, 1 ) }
			};
			var quad = TowerUniteMapGeometry.CreatePart( glass, vertices, [0, 1, 2, 0, 2, 3], shadows: false );
			_geometry.Add( quad, IdentityTransform );
		}
		AddLocalReflectionProbe( root, new Vector3( -230f, -25f, 170f ), new Vector3( 75f, 85f, 65f ) );
		AddLocalReflectionProbe( root, new Vector3( -262f, -44f, 55f ), new Vector3( 125f, 100f, 75f ) );
	}

	static void AddLocalReflectionProbe( GameObject root, Vector3 center, Vector3 half )
	{
		var probeGo = new GameObject( root, false, "RoomReflectionProbe" ) { LocalPosition = center };
		var probe = probeGo.AddComponent<EnvmapProbe>();
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.Resolution = EnvmapProbe.CubemapResolution.Medium;
		probe.Projection = SceneCubemap.ProjectionMode.Box;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.MultiBounce = false;
		probe.MaxDistance = 1_000_000f;
		probe.ZNear = 1f;
		probe.ZFar = 4096f;
		probe.Bounds = new BBox( -half, half );
		probe.Priority = 200;
		probeGo.Enabled = true;
	}

	void BuildLandscapes( UeWorldScene scene, GameObject parent )
	{
		if ( scene.Landscapes.Count == 0 ) return;
		var step = scene.Landscapes.Count <= 24 ? 1 : scene.Landscapes.Count <= 400 ? 4 : 8;
		for ( var i = 0; i < scene.Landscapes.Count; i++ )
		{
			try
			{
				BuildLandscape( scene.Landscapes[i], step );
			}
			catch ( Exception )
			{
				// Skip a malformed terrain component; the rest of the map can still load.
			}
		}
	}

	void BuildLandscape( UeLandscapeComponent component, int step )
	{
		var quads = component.ComponentSizeQuads;
		if ( quads <= 0 ) return;
		var intervals = Math.Max( 1, ( quads + step - 1 ) / step );
		var side = intervals + 1;
		var count = side * side;
		var positions = new Vector3[count];
		var normals = new Vector3[count];
		var vertices = new TowerUniteMapGeometry.MapVertex[count];
		var worldUe = new UeVector3[count];
		var yStepCount = side;

		for ( var iy = 0; iy < side; iy++ )
		{
			var localY = (int)MathF.Round( iy * (float)quads / intervals );
			for ( var ix = 0; ix < side; ix++ )
			{
				var localX = (int)MathF.Round( ix * (float)quads / intervals );
				var height = SampleLandscapeHeight( component, localX, localY );
				var local = new UeVector3( localX, localY, ( height - 32768f ) / 128f );
				var world = component.Transform.TransformPosition( local );
				worldUe[iy * side + ix] = world;
				positions[iy * side + ix] = Ue4Convert.Point( world );
			}
		}

		for ( var iy = 0; iy < side; iy++ )
		{
			for ( var ix = 0; ix < side; ix++ )
			{
				var index = iy * side + ix;
				var left = positions[iy * side + Math.Max( 0, ix - 1 )];
				var right = positions[iy * side + Math.Min( side - 1, ix + 1 )];
				var up = positions[Math.Max( 0, iy - 1 ) * side + ix];
				var down = positions[Math.Min( side - 1, iy + 1 ) * side + ix];
				var normal = Vector3.Cross( right - left, down - up ).Normal;
				if ( normal.z < 0 ) normal = -normal;
				normals[index] = normal;
				vertices[index] = new TowerUniteMapGeometry.MapVertex
				{
					Position = positions[index],
					Normal = normal,
					Uv = new Vector2( positions[index].x / 256f, positions[index].y / 256f )
				};
			}
		}

		var indices = new List<int>( intervals * intervals * 6 );
		for ( var iy = 0; iy < intervals; iy++ )
		{
			for ( var ix = 0; ix < intervals; ix++ )
			{
				var x0 = (int)MathF.Round( ix * (float)quads / intervals );
				var x1 = (int)MathF.Round( ( ix + 1 ) * (float)quads / intervals );
				var y0 = (int)MathF.Round( iy * (float)quads / intervals );
				var y1 = (int)MathF.Round( ( iy + 1 ) * (float)quads / intervals );
				if ( IsLandscapeHidden( component, x0, y0, x1, y1 ) ) continue;
				var a = iy * side + ix;
				var b = a + 1;
				var c = a + side;
				var d = c + 1;
				AddOrientedTriangle( indices, positions, a, b, d );
				AddOrientedTriangle( indices, positions, a, d, c );
			}
		}
		if ( indices.Count < 3 ) return;

		var material = ResolveLandscapeMaterial( component.MaterialPackage );
		var part = TowerUniteMapGeometry.CreatePart( material, vertices, indices.ToArray(), solo: true );
		_geometry.Add( part, IdentityTransform );

		// Terrain collision uses a coarser grid than the visual mesh.
		var colStep = Math.Max( step * 2, 4 );
		var colIntervals = Math.Max( 1, ( quads + colStep - 1 ) / colStep );
		var colSide = colIntervals + 1;
		var colPositions = new Vector3[colSide * colSide];
		for ( var iy = 0; iy < colSide; iy++ )
		{
			var localY = (int)MathF.Round( iy * (float)quads / colIntervals );
			for ( var ix = 0; ix < colSide; ix++ )
			{
				var localX = (int)MathF.Round( ix * (float)quads / colIntervals );
				var height = SampleLandscapeHeight( component, localX, localY );
				var world = component.Transform.TransformPosition( new UeVector3( localX, localY, ( height - 32768f ) / 128f ) );
				colPositions[iy * colSide + ix] = Ue4Convert.Point( world );
			}
		}
		for ( var iy = 0; iy < colIntervals; iy++ )
		{
			for ( var ix = 0; ix < colIntervals; ix++ )
			{
				var x0 = (int)MathF.Round( ix * (float)quads / colIntervals );
				var x1 = (int)MathF.Round( ( ix + 1 ) * (float)quads / colIntervals );
				var y0 = (int)MathF.Round( iy * (float)quads / colIntervals );
				var y1 = (int)MathF.Round( ( iy + 1 ) * (float)quads / colIntervals );
				if ( IsLandscapeHidden( component, x0, y0, x1, y1 ) ) continue;
				var a = colPositions[iy * colSide + ix];
				var b = colPositions[iy * colSide + ix + 1];
				var c = colPositions[( iy + 1 ) * colSide + ix];
				var d = colPositions[( iy + 1 ) * colSide + ix + 1];
				_collision.AddTriangle( a, d, b );
				_collision.AddTriangle( a, c, d );
			}
		}
	}

	static bool IsLandscapeHidden( UeLandscapeComponent component, int x0, int y0, int x1, int y1 )
	{
		if ( component.Visibility == null || component.VisibilityWidth <= 0 || component.VisibilityHeight <= 0 ) return false;
		if ( component.Visibility.Length < component.VisibilityWidth * component.VisibilityHeight ) return false;
		return IsLandscapePointHidden( component, x0, y0 ) && IsLandscapePointHidden( component, x1, y0 )
			&& IsLandscapePointHidden( component, x0, y1 ) && IsLandscapePointHidden( component, x1, y1 );
	}

	static bool IsLandscapePointHidden( UeLandscapeComponent component, int localX, int localY )
	{
		var quads = Math.Max( 1, component.ComponentSizeQuads );
		var x = Math.Clamp( localX * ( component.VisibilityWidth - 1 ) / quads, 0, component.VisibilityWidth - 1 );
		var y = Math.Clamp( localY * ( component.VisibilityHeight - 1 ) / quads, 0, component.VisibilityHeight - 1 );
		return component.Visibility![y * component.VisibilityWidth + x] >= 128;
	}

	static float SampleLandscapeHeight( UeLandscapeComponent component, int localX, int localY )
	{
		var map = component.Heightmap;
		if ( map == null || map.Width <= 0 || map.Height <= 0 || map.Pixels.Length < map.Width * map.Height ) return 0;
		int texX, texY;
		if ( component.NumSubsections <= 1 || component.SubsectionSizeQuads <= 0 )
		{
			texX = localX;
			texY = localY;
		}
		else
		{
			var subsectionVerts = component.SubsectionSizeQuads + 1;
			var span = Math.Max( 1, subsectionVerts - 1 );
			var subX = ( localX - 1 ) / span;
			var subY = ( localY - 1 ) / span;
			var innerX = ( localX - 1 ) % span + 1;
			var innerY = ( localY - 1 ) % span + 1;
			if ( subX < 0 ) { subX = 0; innerX = 0; }
			if ( subY < 0 ) { subY = 0; innerY = 0; }
			texX = subX * subsectionVerts + innerX;
			texY = subY * subsectionVerts + innerY;
		}
		texX = Math.Clamp( texX + component.HeightmapOffsetX, 0, map.Width - 1 );
		texY = Math.Clamp( texY + component.HeightmapOffsetY, 0, map.Height - 1 );
		var pixel = map.Pixels[texY * map.Width + texX];
		return ( pixel.R << 8 ) | pixel.G;
	}

	static void AddOrientedTriangle( List<int> indices, Vector3[] positions, int a, int b, int c )
	{
		var cross = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] );
		if ( cross.z < 0 ) { indices.Add( a ); indices.Add( c ); indices.Add( b ); }
		else { indices.Add( a ); indices.Add( b ); indices.Add( c ); }
	}

	void BuildSplines( UeWorldScene scene, GameObject parent )
	{
		foreach ( var spline in scene.Splines )
		{
			if ( string.IsNullOrEmpty( spline.MeshPackage ) ) continue;
			var geometry = GetGeometry( spline.MeshPackage );
			if ( geometry == null ) continue;
			try
			{
				BuildSpline( spline, geometry );
			}
			catch ( Exception )
			{
				// Skip malformed spline geometry.
			}
		}
	}

	void BuildSpline( UeSplineMesh spline, UeMeshGeometry geometry )
	{
		var positions = new Vector3[geometry.Positions.Length];
		var normals = new Vector3[geometry.Positions.Length];
		for ( var i = 0; i < positions.Length; i++ )
		{
			var local = DeformSpline( spline, geometry, geometry.Positions[i] );
			var worldUe = spline.Transform.TransformPosition( local );
			positions[i] = Ue4Convert.Point( worldUe );
			var normal = geometry.Normals.Length > i ? geometry.Normals[i] : new UeVector3( 0, 0, 1 );
			normals[i] = Ue4Convert.Vector( normal );
		}
		for ( var sectionIndex = 0; sectionIndex < geometry.Sections.Count; sectionIndex++ )
		{
			var section = geometry.Sections[sectionIndex];
			if ( section.NumTriangles <= 0 ) continue;
			var material = StaticMeshBuilder.ResolveMaterial( Host, geometry, spline.MaterialOverrides, section.MaterialIndex );
			var part = TowerUniteMapGeometry.CreatePart( geometry, sectionIndex, material, positions, normals, solo: true );
			if ( part != null ) _geometry.Add( part, IdentityTransform );
		}
		if ( spline.Collidable && positions.Length > 0 )
		{
			_collision.AddBounds( positions );
		}
	}

	static UeVector3 DeformSpline( UeSplineMesh spline, UeMeshGeometry geometry, UeVector3 p )
	{
		var axis = Math.Clamp( spline.ForwardAxis, 0, 2 );
		var f = axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;
		var minAxis = axis == 0 ? MathF.Min( geometry.BoundsMin.X, geometry.BoundsMax.X )
			: axis == 1 ? MathF.Min( geometry.BoundsMin.Y, geometry.BoundsMax.Y )
			: MathF.Min( geometry.BoundsMin.Z, geometry.BoundsMax.Z );
		var maxAxis = axis == 0 ? MathF.Max( geometry.BoundsMin.X, geometry.BoundsMax.X )
			: axis == 1 ? MathF.Max( geometry.BoundsMin.Y, geometry.BoundsMax.Y )
			: MathF.Max( geometry.BoundsMin.Z, geometry.BoundsMax.Z );
		var t = maxAxis > minAxis ? Math.Clamp( ( f - minAxis ) / ( maxAxis - minAxis ), 0f, 1f ) : 0f;
		var t2 = t * t;
		var t3 = t2 * t;
		var h00 = 2 * t3 - 3 * t2 + 1;
		var h10 = t3 - 2 * t2 + t;
		var h01 = -2 * t3 + 3 * t2;
		var h11 = t3 - t2;
		var center = spline.StartPos * h00 + spline.StartTangent * h10 + spline.EndPos * h01 + spline.EndTangent * h11;

		var d00 = 6 * t2 - 6 * t;
		var d10 = 3 * t2 - 4 * t + 1;
		var d01 = -6 * t2 + 6 * t;
		var d11 = 3 * t2 - 2 * t;
		var tangent = spline.StartPos * d00 + spline.StartTangent * d10 + spline.EndPos * d01 + spline.EndTangent * d11;
		if ( tangent.Length < 1e-6f ) tangent = spline.EndPos - spline.StartPos;
		tangent = tangent.Normalize();
		if ( tangent.Length < 1e-6f ) tangent = new UeVector3( 0, 1, 0 );

		float a, b, scaleA, scaleB, offsetA, offsetB;
		UeVector3 baseA, baseB;
		switch ( axis )
		{
			case 0:
				a = p.Y; b = p.Z; baseA = new UeVector3( 0, 1, 0 ); baseB = new UeVector3( 0, 0, 1 ); break;
			case 1:
				a = p.X; b = p.Z; baseA = new UeVector3( 1, 0, 0 ); baseB = new UeVector3( 0, 0, 1 ); break;
			default:
				a = p.X; b = p.Y; baseA = new UeVector3( 1, 0, 0 ); baseB = new UeVector3( 0, 1, 0 ); break;
		}
		var scaleA0 = spline.StartScale.X + ( spline.EndScale.X - spline.StartScale.X ) * t;
		var scaleB0 = spline.StartScale.Y + ( spline.EndScale.Y - spline.StartScale.Y ) * t;
		var offsetA0 = spline.StartOffset.X + ( spline.EndOffset.X - spline.StartOffset.X ) * t;
		var offsetB0 = spline.StartOffset.Y + ( spline.EndOffset.Y - spline.StartOffset.Y ) * t;
		// For ForwardAxis.Y, UE maps Scale/Offset X to local Z and Y to local X.
		if ( axis == 1 )
		{
			scaleA = scaleB0;
			scaleB = scaleA0;
			offsetA = offsetB0;
			offsetB = offsetA0;
		}
		else
		{
			scaleA = scaleA0;
			scaleB = scaleB0;
			offsetA = offsetA0;
			offsetB = offsetB0;
		}

		var projectedB = baseB - tangent * UeVector3.Dot( tangent, baseB );
		if ( projectedB.Length < 1e-5f )
			projectedB = baseA - tangent * UeVector3.Dot( tangent, baseA );
		var newB = projectedB.Normalize();
		var newA = axis == 1
			? UeVector3.Cross( tangent, newB ).Normalize()
			: UeVector3.Cross( newB, tangent ).Normalize();
		if ( newA.Length < 1e-6f ) newA = baseA;
		return center + newA * ( a * scaleA + offsetA ) + newB * ( b * scaleB + offsetB );
	}

	static Transform IdentityTransform => new( Vector3.Zero, Rotation.Identity, Vector3.One );

	void BuildLights( UeWorldScene scene, GameObject root )
	{
		var selected = new List<UeLight>();
		var candidates = new List<UeLight>();
		var skyColors = new List<Color>();
		var directionalCount = 0;

		foreach ( var light in scene.Lights )
		{
			if ( light.Kind.Equals( "Sky", StringComparison.OrdinalIgnoreCase ) )
			{
				skyColors.Add( Ue4Convert.ToColor( light.Color ) );
				continue;
			}
			if ( light.Intensity <= 0 ) continue;
			if ( light.Kind.Equals( "Directional", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( directionalCount++ < 2 ) selected.Add( light );
				continue;
			}
			candidates.Add( light );
		}

		candidates.Sort( ( a, b ) =>
		{
			var sa = a.Intensity * MathF.Max( a.AttenuationRadius, 1f );
			var sb = b.Intensity * MathF.Max( b.AttenuationRadius, 1f );
			return sb.CompareTo( sa );
		} );
		if ( candidates.Count > MaxPointLights )
			candidates.RemoveRange( MaxPointLights, candidates.Count - MaxPointLights );
		selected.AddRange( candidates );
		var shadowBudget = MaxShadowedLocalLights;

		foreach ( var light in selected )
		{
			var go = new GameObject( root, true, $"{light.Kind}Light" ) { LocalTransform = Ue4Convert.ToTransform( light.Transform ) };
			var baseColor = Ue4Convert.ToColor( light.Color );
			if ( light.Kind.Equals( "Directional", StringComparison.OrdinalIgnoreCase ) )
			{
				// Unreal directional lights travel along the actor's forward axis, opposite to s&box's
				// directional light convention; flip the direction so interior walls are not sunlit.
				var current = go.LocalTransform;
				go.LocalTransform = new Transform( current.Position, Rotation.LookAt( -current.Rotation.Forward, current.Rotation.Up ), current.Scale );
				var directional = go.AddComponent<DirectionalLight>();
				directional.LightColor = baseColor;
				directional.Intensity = Math.Clamp( light.Intensity / MathF.PI, 0.05f, 5f );
				directional.Shadows = light.CastShadows;
				directional.ContactShadows = light.CastShadows;
			}
			else if ( light.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase ) || light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) )
			{
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = MathF.Min( light.AttenuationRadius * Ue4Convert.InchesPerCentimeter, 12000f );
				spot.LightColor = baseColor;
				spot.Intensity = Math.Clamp( light.Intensity / 5000f, 0.05f, 4f );
				spot.ConeInner = light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) ? 80f : light.InnerConeAngle;
				spot.ConeOuter = light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) ? 89f : light.OuterConeAngle;
				spot.Shadows = light.CastShadows && shadowBudget-- > 0;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = MathF.Min( light.AttenuationRadius * Ue4Convert.InchesPerCentimeter, 12000f );
				point.LightColor = baseColor;
				point.Intensity = Math.Clamp( light.Intensity / 5000f, 0.05f, 4f );
				point.Shadows = light.CastShadows && shadowBudget-- > 0;
			}
		}

		// AmbientLight alpha is the weight of flat ambient over environment-map diffuse in the surface shader.
		// Zero lets the sky and reflection cubemaps supply normal-dependent ambient lighting.
		var ambientColor = new Color(
			skyColors.Count > 0 ? MathF.Max( 0.08f, skyColors.Average( c => c.r ) * 0.18f ) : 0.12f,
			skyColors.Count > 0 ? MathF.Max( 0.08f, skyColors.Average( c => c.g ) * 0.18f ) : 0.13f,
			skyColors.Count > 0 ? MathF.Max( 0.08f, skyColors.Average( c => c.b ) * 0.18f ) : 0.15f,
			0f );
		root.AddComponent<AmbientLight>().Color = ambientColor;
	}

	void BuildEnvironment( UeWorldScene scene, GameObject root )
	{
		var material = GetSkyMaterial();
		if ( material is { IsError: false } )
		{
			var skyGo = new GameObject( root, false, "SkyBox" ) { IsStatic = true };
			var sky = skyGo.AddComponent<SkyBox2D>();
			sky.SkyMaterial = material;
			sky.SkyIndirectLighting = true;
			sky.Tint = Color.White;
			skyGo.Enabled = true;
		}

		var center = Vector3.Zero;
		if ( scene.Spawns.Count > 0 )
			center = Ue4Convert.Point( new UeVector3( scene.Spawns[0].Transform.M30, scene.Spawns[0].Transform.M31, scene.Spawns[0].Transform.M32 ) ) + new Vector3( 0, 0, 96f );
		else if ( _instancePositions.Count > 0 )
		{
			var xs = _instancePositions.Select( p => p.x ).OrderBy( x => x ).ToArray();
			var ys = _instancePositions.Select( p => p.y ).OrderBy( y => y ).ToArray();
			var zs = _instancePositions.Select( p => p.z ).OrderBy( z => z ).ToArray();
			var mid = xs.Length / 2;
			center = new Vector3( xs[mid], ys[mid], zs[mid] + 96f );
		}
		var size = _hasBounds ? _boundsMax - _boundsMin : new Vector3( 4096f, 4096f, 4096f );
		var extent = MathF.Max( MathF.Max( size.x, size.y ), size.z );
		if ( extent < 256f ) extent = 256f;
		var half = new Vector3(
			MathF.Max( _hasBounds ? MathF.Max( MathF.Abs( _boundsMin.x - center.x ), MathF.Abs( _boundsMax.x - center.x ) ) : 2048f, 512f ) + 512f,
			MathF.Max( _hasBounds ? MathF.Max( MathF.Abs( _boundsMin.y - center.y ), MathF.Abs( _boundsMax.y - center.y ) ) : 2048f, 512f ) + 512f,
			MathF.Max( _hasBounds ? MathF.Max( MathF.Abs( _boundsMin.z - center.z ), MathF.Abs( _boundsMax.z - center.z ) ) : 2048f, 512f ) + 512f );
		var probeGo = new GameObject( root, false, "ReflectionProbe" ) { LocalPosition = center };
		var probe = probeGo.AddComponent<EnvmapProbe>();
		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.Resolution = EnvmapProbe.CubemapResolution.Medium;
		probe.Projection = SceneCubemap.ProjectionMode.Box;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.MultiBounce = false;
		probe.MaxDistance = 1_000_000f;
		probe.ZNear = 1f;
		probe.ZFar = Math.Clamp( extent * 1.5f, 2048f, 16384f );
		probe.Bounds = new BBox( -half, half );
		probe.Priority = 100;
		probeGo.Enabled = true;
	}

	static Material? GetSkyMaterial()
	{
		if ( _skyMaterial is { IsError: false } existing ) return existing;
		const int size = 64;
		var data = new byte[size * size * 4 * 6];
		var zenith = new Color32( 72, 128, 210, 255 );
		var horizon = new Color32( 170, 202, 232, 255 );
		var ground = new Color32( 84, 82, 78, 255 );
		for ( var face = 0; face < 6; face++ )
		{
			for ( var y = 0; y < size; y++ )
			{
				var v = 2f * y / ( size - 1 ) - 1f;
				for ( var x = 0; x < size; x++ )
				{
					var u = 2f * x / ( size - 1 ) - 1f;
					(float dx, float dy, float dz) = face switch
					{
						0 => (1f, -v, -u),
						1 => (-1f, -v, u),
						2 => (u, 1f, v),
						3 => (u, -1f, -v),
						4 => (u, -v, 1f),
						_ => (-u, -v, -1f)
					};
					var up = dz / MathF.Sqrt( dx * dx + dy * dy + dz * dz );
					Color32 color = up >= 0f
						? Mix( horizon, zenith, up )
						: Mix( ground, horizon, 1f + up );
					var offset = ( ( face * size + y ) * size + x ) * 4;
					data[offset] = color.r;
					data[offset + 1] = color.g;
					data[offset + 2] = color.b;
					data[offset + 3] = color.a;
				}
			}
		}
		var texture = Texture.CreateCube( size, size, ImageFormat.RGBA8888 )
			.WithName( "towerunite/sky" )
			.WithData( data )
			.Finish();
		if ( texture is null || !texture.IsValid || texture.IsError ) return null;
		var material = Material.Create( "towerunite/sky.vmat", "shaders/sky.shader", false );
		if ( material is null ) return null;
		material.Set( "g_tSkyTexture", texture );
		material.Set( "SkyTexture", texture );
		_skyMaterial = material;
		return material;

		static Color32 Mix( Color32 a, Color32 b, float t )
		{
			t = Math.Clamp( t, 0f, 1f );
			return new Color32(
				(byte)( a.r + ( b.r - a.r ) * t ),
				(byte)( a.g + ( b.g - a.g ) * t ),
				(byte)( a.b + ( b.b - a.b ) * t ),
				255 );
		}
	}

	static void BuildSpawns( UeWorldScene scene, GameObject root )
	{
		foreach ( var spawn in scene.Spawns )
		{
			var go = new GameObject( root, true, "PlayerStart" ) { LocalTransform = Ue4Convert.ToTransform( spawn.Transform ) };
			go.AddComponent<SpawnPoint>();
		}
	}

	UeMeshGeometry? GetGeometry( string packagePath )
	{
		if ( string.IsNullOrEmpty( packagePath ) ) return null;
		if ( _meshCache.TryGetValue( packagePath, out var cached ) ) return cached;
		UeMeshGeometry? geometry = EngineBasicShapes.TryCreate( packagePath );
		if ( geometry != null )
		{
			_meshCache[packagePath] = geometry;
			return geometry;
		}
		try
		{
			var pkg = Host.ReadPackage( packagePath );
			if ( pkg != null ) geometry = UeStaticMesh.Parse( pkg );
		}
		catch ( Exception )
		{
			geometry = null;
		}
		_meshCache[packagePath] = geometry;
		return geometry;
	}

	UeCollisionShapeData? GetCollision( string packagePath )
	{
		if ( string.IsNullOrEmpty( packagePath ) ) return null;
		if ( _collisionCache.TryGetValue( packagePath, out var cached ) ) return cached;
		if ( Host.TryGetAsset( packagePath, out var asset )
			&& asset.Tags.TryGetValue( "CollisionComplexity", out var complexity )
			&& ( complexity.Equals( "true", StringComparison.OrdinalIgnoreCase ) || complexity.Equals( "CTF_UseComplexAsSimple", StringComparison.OrdinalIgnoreCase ) ) )
		{
			_collisionCache[packagePath] = null;
			return null;
		}
		UeCollisionShapeData? result = null;
		try
		{
			var pkg = Host.ReadPackage( packagePath );
			if ( pkg != null )
			{
				var parsed = UeCollision.Parse( pkg );
				if ( parsed.HasShapes ) result = parsed;
			}
		}
		catch ( Exception )
		{
			result = null;
		}
		_collisionCache[packagePath] = result;
		return result;
	}

	Material? _terrainFallback;
	Material? _houseTerrainMaterial;

	Material ResolveLandscapeMaterial( string? packagePath )
	{
		if ( !string.IsNullOrEmpty( packagePath ) && packagePath.Contains( "HouseLandscape", StringComparison.OrdinalIgnoreCase ) )
			return ResolveHouseTerrainMaterial();
		if ( !string.IsNullOrEmpty( packagePath ) )
		{
			try
			{
				var material = Material.Load( Host.MaterialResourcePath( packagePath ) );
				if ( material is { IsError: false } && material.GetFeature( "UseColorMap" ) != 0 ) return material;
			}
			catch ( Exception )
			{
				// Fall through to the terrain material below.
			}
		}
		if ( _terrainFallback is { IsError: false } ) return _terrainFallback;
		var fallback = Material.Load( "mount://towerunite/default.vmat" );
		if ( fallback is { IsError: false } )
		{
			var terrain = Material.Create( "towerunite/terrain.vmat", "shaders/towerunite/pbr.shader" );
			if ( terrain is { IsError: false } )
			{
				terrain.Set( "g_vColorTint", new Vector3( 0.42f, 0.45f, 0.34f ) );
				terrain.Set( "g_flRoughness", 0.9f );
				terrain.Set( "g_flMetalness", 0f );
				return _terrainFallback = terrain;
			}
			return fallback;
		}
		return Material.Create( Host.MaterialResourcePath( "/Game/Default" ), "shaders/towerunite/pbr.shader" );
	}

	Material ResolveHouseTerrainMaterial()
	{
		if ( _houseTerrainMaterial is { IsError: false } existing ) return existing;
		var terrain = Material.Create( "towerunite/house_terrain.vmat", "shaders/towerunite/pbr.shader" );
		if ( terrain is not { IsError: false } )
			return _terrainFallback ?? Material.Create( Host.MaterialResourcePath( "/Game/Default" ), "shaders/towerunite/pbr.shader" );
		terrain.Set( "g_vColorTint", new Vector3( 1f, 1f, 1f ) );
		terrain.Set( "g_flRoughness", 0.9f );
		terrain.Set( "g_flMetalness", 0f );
		try
		{
			var grass = Texture.Load( Host.TextureResourcePath( "/Game/Textures/Lobby/Condo/house/houseGrass_A" ) );
			if ( grass is { IsError: false } )
			{
				terrain.SetFeature( "UseColorMap", 1 );
				terrain.Set( "g_tColor", grass );
			}
			else
			{
				terrain.Set( "g_vColorTint", new Vector3( 0.42f, 0.48f, 0.2f ) );
			}
		}
		catch ( Exception )
		{
			terrain.Set( "g_vColorTint", new Vector3( 0.42f, 0.48f, 0.2f ) );
		}
		return _houseTerrainMaterial = terrain;
	}

	static bool IsFoliagePackage( string packagePath )
	{
		var path = packagePath.ToLowerInvariant();
		return path.Contains( "/foliage/" ) || path.Contains( "grass" ) || path.Contains( "flower" ) || path.Contains( "weed" )
			|| path.Contains( "bush" ) || path.Contains( "fern" ) || path.Contains( "palm" ) || path.Contains( "/nature/" );
	}

	void AddBoundsPoint( Vector3 p )
	{
		_instancePositions.Add( p );
		if ( !_hasBounds )
		{
			_boundsMin = _boundsMax = p;
			_hasBounds = true;
			return;
		}
		_boundsMin = new Vector3( MathF.Min( _boundsMin.x, p.x ), MathF.Min( _boundsMin.y, p.y ), MathF.Min( _boundsMin.z, p.z ) );
		_boundsMax = new Vector3( MathF.Max( _boundsMax.x, p.x ), MathF.Max( _boundsMax.y, p.y ), MathF.Max( _boundsMax.z, p.z ) );
	}

	static bool ShouldCollide( string packagePath ) => !IsFoliagePackage( packagePath ) && !IsSkyOrBackdropPackage( packagePath );

	static bool IsSkyOrBackdropPackage( string packagePath )
	{
		var path = packagePath.ToLowerInvariant();
		return path.Contains( "/ultradynamicsky/" ) || path.Contains( "/skybox/" ) || path.Contains( "skysphere" )
			|| path.Contains( "moon_plane" ) || path.Contains( "star_dome" ) || path.Contains( "starsphere" );
	}

	static bool IsReasonableInstance( Transform transform )
	{
		var p = transform.Position;
		if ( MathF.Abs( p.x ) > 300000f || MathF.Abs( p.y ) > 300000f || MathF.Abs( p.z ) > 300000f ) return false;
		var s = transform.Scale;
		var maxScale = MathF.Max( MathF.Abs( s.x ), MathF.Max( MathF.Abs( s.y ), MathF.Abs( s.z ) ) );
		return maxScale < 200f;
	}

	static string Sanitize( string value )
	{
		var chars = value.ToLowerInvariant().ToCharArray();
		for ( var i = 0; i < chars.Length; i++ )
			if ( !char.IsLetterOrDigit( chars[i] ) ) chars[i] = '_';
		return new string( chars );
	}

	sealed class CollisionBuilder
	{
		const float CellSize = 2048f;
		sealed class Cell
		{
			public readonly List<Vector3> Vertices = [];
			public readonly List<uint> Indices = [];
			public readonly PhysicsBodyBuilder Body = new();
			public bool HasShapes;
		}

		readonly Dictionary<(int X, int Y), Cell> _cells = [];

		Cell GetCell( Vector3 p )
		{
			var key = ( (int)MathF.Floor( p.x / CellSize ), (int)MathF.Floor( p.y / CellSize ) );
			if ( !_cells.TryGetValue( key, out var cell ) ) _cells[key] = cell = new Cell();
			return cell;
		}

		public void AddTriangle( Vector3 a, Vector3 b, Vector3 c )
		{
			AddTriangleToCell( GetCell( ( a + b + c ) / 3f ), a, b, c );
		}

		void AddFallbackTriangle( Vector3 a, Vector3 b, Vector3 c )
		{
			var cell = GetCell( ( a + b + c ) / 3f );
			if ( cell.Indices.Count >= 1_500_000 ) return;
			AddTriangleToCell( cell, a, b, c );
		}

		static void AddTriangleToCell( Cell cell, Vector3 a, Vector3 b, Vector3 c )
		{
			var first = cell.Vertices.Count;
			cell.Vertices.Add( a );
			cell.Vertices.Add( b );
			cell.Vertices.Add( c );
			cell.Indices.Add( (uint)first );
			cell.Indices.Add( (uint)( first + 1 ) );
			cell.Indices.Add( (uint)( first + 2 ) );
		}

		public void AddGeometry( UeMeshGeometry geometry, Transform transform, UeCollisionShapeData? shapes = null )
		{
			if ( shapes != null && shapes.HasShapes )
			{
				AddCollisionShapes( shapes, transform );
				return;
			}
			if ( geometry.Positions.Length == 0 || geometry.Indices.Length < 3 ) return;
			var world = new Vector3[geometry.Positions.Length];
			var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
			var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
			for ( var i = 0; i < world.Length; i++ )
			{
				var p = transform.PointToWorld( Ue4Convert.Point( geometry.Positions[i] ) );
				if ( !IsFinite( p ) ) return;
				world[i] = p;
				min = new Vector3( MathF.Min( min.x, p.x ), MathF.Min( min.y, p.y ), MathF.Min( min.z, p.z ) );
				max = new Vector3( MathF.Max( max.x, p.x ), MathF.Max( max.y, p.y ), MathF.Max( max.z, p.z ) );
			}
			if ( MathF.Max( max.x - min.x, MathF.Max( max.y - min.y, max.z - min.z ) ) > 80000f ) return;
			var normals = new Vector3[geometry.Positions.Length];
			for ( var i = 0; i < normals.Length; i++ )
			{
				var ueNormal = geometry.Normals.Length > i ? geometry.Normals[i] : new UeVector3( 0, 0, 1 );
				normals[i] = ( transform.Rotation * Ue4Convert.Vector( ueNormal ) ).Normal;
			}
			for ( var i = 0; i + 2 < geometry.Indices.Length; i += 3 )
			{
				var a = (int)geometry.Indices[i];
				var b = (int)geometry.Indices[i + 1];
				var c = (int)geometry.Indices[i + 2];
				if ( (uint)a >= (uint)world.Length || (uint)b >= (uint)world.Length || (uint)c >= (uint)world.Length ) continue;
				var cross = Vector3.Cross( world[b] - world[a], world[c] - world[a] );
				var faceNormal = normals[a] + normals[b] + normals[c];
				if ( Vector3.Dot( cross, faceNormal ) < 0 ) AddFallbackTriangle( world[a], world[c], world[b] );
				else AddFallbackTriangle( world[a], world[b], world[c] );
			}
		}

		public void AddBounds( Vector3[] points )
		{
			if ( points.Length == 0 ) return;
			var min = points[0];
			var max = points[0];
			for ( var i = 1; i < points.Length; i++ )
			{
				min = new Vector3( MathF.Min( min.x, points[i].x ), MathF.Min( min.y, points[i].y ), MathF.Min( min.z, points[i].z ) );
				max = new Vector3( MathF.Max( max.x, points[i].x ), MathF.Max( max.y, points[i].y ), MathF.Max( max.z, points[i].z ) );
			}
			var center = ( min + max ) * 0.5f;
			var extents = ( max - min ) * 0.5f;
			if ( !IsFinite( center ) || !IsFinite( extents ) ) return;
			if ( extents.x <= 0.01f || extents.y <= 0.01f || extents.z <= 0.01f ) return;
			if ( MathF.Max( extents.x, MathF.Max( extents.y, extents.z ) ) > 40000f ) return;
			var cell = GetCell( center );
			cell.Body.AddBox( extents, new Transform( center, Rotation.Identity ) );
			cell.HasShapes = true;
		}

		void AddCollisionShapes( UeCollisionShapeData shapes, Transform transform )
		{
			const float k = Ue4Convert.InchesPerCentimeter;
			var scale = ( MathF.Abs( transform.Scale.x ) + MathF.Abs( transform.Scale.y ) + MathF.Abs( transform.Scale.z ) ) / 3f;
			if ( scale <= 1e-6f ) scale = 1f;

			foreach ( var sphere in shapes.Spheres )
			{
				var center = transform.PointToWorld( Ue4Convert.Point( sphere.Center ) );
				if ( !IsFinite( center ) || sphere.Radius <= 0 ) continue;
				var cell = GetCell( center );
				cell.Body.AddSphere( new Sphere( center, sphere.Radius * k * scale ), null );
				cell.HasShapes = true;
			}
			foreach ( var box in shapes.Boxes )
			{
				if ( box.X <= 0 || box.Y <= 0 || box.Z <= 0 ) continue;
				var rot = UeMatrix44.FromRotation( box.Rotation );
				var hx = box.X * 0.5f;
				var hy = box.Y * 0.5f;
				var hz = box.Z * 0.5f;
				var points = new Vector3[8];
				var index = 0;
				for ( var i = 0; i < 8; i++ )
				{
					var lx = ( i & 1 ) == 0 ? -hx : hx;
					var ly = ( i & 2 ) == 0 ? -hy : hy;
					var lz = ( i & 4 ) == 0 ? -hz : hz;
					var local = new UeVector3(
						box.Center.X + lx * rot.M00 + ly * rot.M10 + lz * rot.M20,
						box.Center.Y + lx * rot.M01 + ly * rot.M11 + lz * rot.M21,
						box.Center.Z + lx * rot.M02 + ly * rot.M12 + lz * rot.M22 );
					points[index++] = transform.PointToWorld( Ue4Convert.Point( local ) );
				}
				var worldCenter = transform.PointToWorld( Ue4Convert.Point( box.Center ) );
				if ( !IsFinite( worldCenter ) ) continue;
				var cell = GetCell( worldCenter );
				cell.Body.AddHull( points, null );
				cell.HasShapes = true;
			}
			foreach ( var sphyl in shapes.Sphyls )
			{
				if ( sphyl.Radius <= 0 ) continue;
				var rot = UeMatrix44.FromRotation( sphyl.Rotation );
				var axis = new Vector3( rot.M20, -rot.M21, rot.M22 ).Normal;
				var center = Ue4Convert.Point( sphyl.Center );
				var half = axis * ( sphyl.Length * 0.5f * k );
				var a = transform.PointToWorld( center - half );
				var b = transform.PointToWorld( center + half );
				if ( !IsFinite( a ) || !IsFinite( b ) ) continue;
				var cell = GetCell( transform.PointToWorld( center ) );
				cell.Body.AddCapsule( new Capsule( a, b, sphyl.Radius * k * scale ), null );
				cell.HasShapes = true;
			}
			foreach ( var convex in shapes.Convexes )
			{
				if ( convex.Vertices.Length < 4 ) continue;
				var points = new Vector3[convex.Vertices.Length];
				var sum = Vector3.Zero;
				for ( var i = 0; i < points.Length; i++ )
				{
					points[i] = transform.PointToWorld( Ue4Convert.Point( convex.Vertices[i] ) );
					sum += points[i];
				}
				var center = sum / points.Length;
				if ( !IsFinite( center ) ) continue;
				var cell = GetCell( center );
				cell.Body.AddHull( points, null );
				cell.HasShapes = true;
			}
		}

		static bool IsFinite( Vector3 v ) => float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

		public void Build( GameObject parent, string mapSlug, List<PhysicsGroupDescription> resources )
		{
			foreach ( var kvp in _cells )
			{
				var cell = kvp.Value;
				if ( cell.Indices.Count < 3 && !cell.HasShapes ) continue;
				try
				{
					var body = cell.Body;
					if ( cell.Indices.Count >= 3 )
						body.AddMesh( cell.Vertices.ToArray(), cell.Indices.ToArray(), [] );
					var physics = PhysicsGroupDescription.Create( $"{mapSlug}/world_{kvp.Key.X}_{kvp.Key.Y}.vphys", [body] );
					if ( physics == null ) continue;
					resources.Add( physics );
					var go = new GameObject( parent, true, $"Collision_{kvp.Key.X}_{kvp.Key.Y}" ) { IsStatic = true };
					go.Tags.Add( "world" );
					var collider = go.AddComponent<PhysicsCollider>();
					collider.Static = true;
					collider.Physics = physics;
					collider.Enabled = true;
				}
				catch ( Exception )
				{
					// A malformed collision cell shouldn't prevent the scene from loading.
				}
			}
		}
	}
}
