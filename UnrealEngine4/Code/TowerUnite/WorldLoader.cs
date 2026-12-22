using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class WorldLoader( string package ) : SceneLoader<TowerUniteMount>
{
	readonly string _package = package;
	readonly string _mapName = package[( package.LastIndexOf( '/' ) + 1 )..];
	/// <summary>Resources that must stay referenced while a built level exists.</summary>
	internal sealed class LevelResources
	{
		public readonly TowerUniteMapGeometry Geometry = new();
		public readonly List<PhysicsGroupDescription> Physics = [];
	}

	readonly HashSet<LevelResources> _loadedLevels = [];
	readonly CollisionBuilder _collision = new();
	// Level currently being built; levels are built one at a time.
	TowerUniteMapGeometry _geometry = new();
	List<PhysicsGroupDescription> _physics = [];
	int _streamId;
	int _levelBuilds;
	readonly Dictionary<string, UeMeshGeometry?> _meshCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UeCollisionShapeData?> _collisionCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Package, int Section, string Material), TowerUniteMapGeometry.Part?> _partCache = [];
	readonly Dictionary<(string Package, int Section, string Material, int Quadrant), TowerUniteMapGeometry.Part?> _uv3PartCache = [];
	Material? _plazaWaterMaterial;
	Material? _oceanMaterial;
	readonly Dictionary<string, UeMaterialDescription?> _materialDescriptions = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Package, int Quadrant), Material?> _uv3MaterialCache = [];
	string _mapSlug = string.Empty;
	Vector3 _boundsMin = new( float.MaxValue, float.MaxValue, float.MaxValue );
	Vector3 _boundsMax = new( float.MinValue, float.MinValue, float.MinValue );
	bool _hasBounds;
	readonly List<Vector3> _instancePositions = [];
	readonly Dictionary<string, int> _switchGroupIds = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<int, List<(int GroupId, int EmissiveSlot)>> _fixtureEmissiveTargets = [];
	readonly Dictionary<(int GroupId, string Source), Material> _switchableEmissiveMaterials = [];
	readonly List<TowerUniteLightSwitch> _lightSwitches = [];
	int _lightPoolId;

	const int MaxPointLights = 24;
	const int MaxShadowedLocalLights = 1;
	Material? _skyMaterial;
	Texture? _skyTexture;

	public override string Title => Host?.GetMapTitle( _mapName ) ?? _mapName;

	protected override Texture GetThumbnail()
	{
		var package = Host?.GetMapThumbnailPackage( _mapName );
		if ( string.IsNullOrEmpty( package ) ) return null;
		return Texture.Load( Host.TextureResourcePath( package ), false );
	}

	protected override void BuildScene()
	{
		var scene = Host.ReadWorld( _package );
		_lightSwitches.Clear();
		if ( scene.RootPackage != null )
			_lightSwitches.AddRange( TowerUniteWorldPolicy.ReadLightSwitches( scene.RootPackage ) );
		BeginLevel( _mapName );
		var root = new GameObject( true, Name ) { NetworkMode = NetworkMode.Never };
		root.AddComponent<TowerUnitePlayerTuning>();
		var geometry = new GameObject( root, true, "World" ) { IsStatic = true };
		geometry.Tags.Add( "world" );

		BuildLights( scene, root );
		SetupLightSwitchGroups();
		foreach ( var _ in BuildMeshInstances( scene, root, geometry ) ) { }
		BuildHouseMirrors( root );
		BuildLandscapes( scene, geometry );
		BuildSplines( scene, geometry );
		BuildEscalators( scene );
		// Needs the finished floors to know how deep the pools are.
		BuildWaterVolumes( scene, root );
		BuildSkeletalMeshes( scene, root );
		BuildDecals( scene, root );
		foreach ( var _ in _geometry.Build( geometry, $"{_mapSlug}_aggregate" ) ) { }
		foreach ( var _ in _collision.Build( geometry, _mapSlug, _physics ) ) { }
		BuildSpawns( scene, root );
		BuildEnvironment( scene, root );
		if ( BuildReflectionProbes( scene, root ) )
			root.AddComponent<TowerUniteProbeWarmer>();
		ClearBuildCaches();
		if ( scene.StreamedLevels.Count == 0 ) return;
		_streamId = LevelStreamStore.Add( this, scene.StreamedLevels );
		root.AddComponent<TowerUniteLevelStreamer>().StreamId = _streamId;
	}

	LevelResources BeginLevel( string name )
	{
		var level = new LevelResources();
		_loadedLevels.Add( level );
		_geometry = level.Geometry;
		_physics = level.Physics;
		_mapSlug = Sanitize( name );
		return level;
	}

	void ClearBuildCaches()
	{
		_meshCache.Clear();
		_partCache.Clear();
		_uv3PartCache.Clear();
		_collisionCache.Clear();
		_materialDescriptions.Clear();
		_collision.Clear();
		// Only the initial build places a fallback spawn from these.
		_instancePositions.Clear();
		// The finished level owns its resources; keeping them here would hold on to them after it unloads.
		_geometry = new();
		_physics = [];
		Host.ReleaseBuildCaches();
	}

	/// <summary>Safe to call from a worker thread.</summary>
	internal UeWorldScene ReadStreamedLevel( UeStreamedLevel level ) => Host.ReadWorld( level.Package, level.Transform );

	/// <summary>Build a streamed sublevel under <paramref name="root"/> in small steps on the main thread.</summary>
	internal IEnumerable<int> BuildStreamedLevel( UeWorldScene scene, GameObject root, BBox volume, Action<LevelResources> started )
	{
		// Aggregates and physics are named resources; a reloaded level must not reuse the names of its previous build.
		started( BeginLevel( $"{_mapName}_{root.Name}_{++_levelBuilds}" ) );
		var geometry = new GameObject( root, true, "World" ) { IsStatic = true };
		geometry.Tags.Add( "world" );

		BuildLights( scene, root, streamed: true );
		foreach ( var step in BuildMeshInstances( scene, root, geometry ) ) yield return step;
		BuildLandscapes( scene, geometry );
		BuildSplines( scene, geometry );
		BuildEscalators( scene );
		// Needs the finished floors to know how deep the pools are.
		BuildWaterVolumes( scene, root );
		yield return 0;
		// Solid ground first; players may already be inside.
		foreach ( var step in _collision.Build( geometry, _mapSlug, _physics ) ) yield return step;
		foreach ( var step in _geometry.Build( geometry, $"{_mapSlug}_aggregate" ) ) yield return step;
		BuildSkeletalMeshes( scene, root );
		yield return 0;
		BuildDecals( scene, root );
		if ( BuildReflectionProbes( scene, root ) )
		{
			// The scene is already rendered when a streamed level builds, so its probes can warm straight away.
			var warmer = root.AddComponent<TowerUniteProbeWarmer>();
			warmer.Delay = 0f;
		}
		else
			AddLocalReflectionProbe( root, volume.Center, volume.Size * 0.5f );
		ClearBuildCaches();
	}

	internal void ReleaseLevel( LevelResources level )
	{
		level.Geometry.Clear();
		level.Physics.Clear();
		_loadedLevels.Remove( level );
	}

	void BuildSkeletalMeshes( UeWorldScene scene, GameObject parent )
	{
		if ( scene.SkeletalMeshes.Count == 0 ) return;
		var skeletalRoot = new GameObject( parent, true, "SkeletalMeshes" );
		foreach ( var mesh in scene.SkeletalMeshes )
		{
			try
			{
				Transform transform;
				try { transform = Ue4Convert.ToTransform( mesh.Transform ); }
				catch ( Exception ) { continue; }
				if ( !IsReasonableInstance( transform ) || IsEscalator( mesh ) ) continue;
				// SkeletalMeshBuilder bakes a +90 degree yaw into map skeletal models; cancel it for world placement.
				// Scale applies to the model's own axes, so the horizontal ones trade places with that turn.
				var scale = transform.Scale;
				transform = new Transform( transform.Position, transform.Rotation * Rotation.FromYaw( -90f ), new Vector3( scale.y, scale.x, scale.z ) );
				var model = Host.GetOrBuildModel( mesh.MeshPackage, mesh.MaterialOverrides );
				if ( model is not { IsError: false } ) continue;
				if ( IsInteractiveSkeletalDoor( mesh ) )
				{
					BuildSkeletalDoor( skeletalRoot, mesh, transform, model );
					continue;
				}
				if ( IsInteractiveLightSwitch( mesh ) )
				{
					BuildLightSwitch( skeletalRoot, mesh, transform, model );
					continue;
				}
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

	static bool IsEscalator( UeSkeletalMeshInstance mesh ) =>
		mesh.MeshPackage[( mesh.MeshPackage.LastIndexOf( '/' ) + 1 )..].StartsWith( "Escalator", StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Escalator steps are skeletal meshes, but people walk on them and some are mirrored, so they join the static
	/// map geometry and collision.
	/// </summary>
	void BuildEscalators( UeWorldScene scene )
	{
		foreach ( var mesh in scene.SkeletalMeshes )
		{
			if ( !IsEscalator( mesh ) ) continue;
			try
			{
				var transform = Ue4Convert.ToTransform( mesh.Transform );
				if ( !IsReasonableInstance( transform ) ) continue;
				if ( !_meshCache.TryGetValue( mesh.MeshPackage, out var geometry ) )
				{
					var package = Host.ReadPackage( mesh.MeshPackage );
					_meshCache[mesh.MeshPackage] = geometry = package == null ? null : UeSkeletalMesh.Parse( package ).ToStaticGeometry();
				}
				if ( geometry == null ) continue;
				for ( var i = 0; i < geometry.Sections.Count; i++ )
				{
					var material = StaticMeshBuilder.ResolveMaterial( Host, geometry, mesh.MaterialOverrides, geometry.Sections[i].MaterialIndex );
					var key = (mesh.MeshPackage, i, material.ResourcePath ?? string.Empty);
					if ( !_partCache.TryGetValue( key, out var part ) )
						_partCache[key] = part = TowerUniteMapGeometry.CreatePart( geometry, i, material );
					if ( part != null ) _geometry.Add( part, transform );
				}
				_collision.AddGeometry( geometry, transform );
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Could not build {mesh.MeshPackage}" );
			}
		}
	}

	bool IsCondoMap => _mapName.StartsWith( "C_", StringComparison.OrdinalIgnoreCase );

	bool IsInteractiveSkeletalDoor( UeSkeletalMeshInstance mesh ) =>
		IsCondoMap
		&& ( mesh.MeshPackage.Contains( "/houseDoor", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "GarageDoor", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "ElevatorDoor", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "TheaterDoorAnimated", StringComparison.OrdinalIgnoreCase )
			|| mesh.MeshPackage.Contains( "/ventDoor", StringComparison.OrdinalIgnoreCase ) );

	bool IsInteractiveLightSwitch( UeSkeletalMeshInstance mesh ) =>
		IsCondoMap
		&& ( mesh.MeshPackage.Contains( "lightswitch", StringComparison.OrdinalIgnoreCase )
			|| mesh.ActorClass.Contains( "LightSwitch", StringComparison.OrdinalIgnoreCase ) );

	void BuildSkeletalDoor( GameObject parent, UeSkeletalMeshInstance mesh, Transform transform, Model model )
	{
		var bounds = model.Bounds;
		var size = bounds.Size;
		var doorGo = new GameObject( parent, true, string.IsNullOrEmpty( mesh.ActorName ) ? "Door" : mesh.ActorName ) { WorldTransform = transform };
		var renderer = doorGo.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		renderer.UseAnimGraph = false;

		var colliderGo = new GameObject( doorGo, true, "Block" );
		var collider = colliderGo.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = size;

		var package = mesh.MeshPackage;
		string openSequence;
		string closeSequence;
		float duration;
		var hideColliderWhenOpen = false;
		if ( package.Contains( "GarageDoor", StringComparison.OrdinalIgnoreCase ) )
		{
			openSequence = "GarageDoor_Open1";
			closeSequence = "GarageDoor_Close1";
			duration = 2.4f;
		}
		else if ( package.Contains( "ElevatorDoor", StringComparison.OrdinalIgnoreCase ) )
		{
			openSequence = "ElevatorDoor_open";
			closeSequence = "ElevatorDoor_close";
			duration = 1.3f;
			hideColliderWhenOpen = true;
		}
		else if ( package.Contains( "TheaterDoorAnimated", StringComparison.OrdinalIgnoreCase ) )
		{
			openSequence = "TheaterDoorOpen";
			closeSequence = "TheaterDoorClose";
			duration = 0.96f;
			hideColliderWhenOpen = true;
		}
		else if ( package.Contains( "/ventDoor", StringComparison.OrdinalIgnoreCase ) )
		{
			openSequence = "ventDoor_open";
			closeSequence = "ventDoor_close";
			duration = 1f;
			hideColliderWhenOpen = true;
		}
		else
		{
			openSequence = "houseDoor_open";
			closeSequence = "houseDoor_close";
			duration = 1.3f;
		}
		var widthAxisX = size.x >= size.y;
		var hinge = new Vector3(
			widthAxisX ? bounds.Mins.x : bounds.Center.x,
			widthAxisX ? bounds.Center.y : bounds.Mins.y,
			bounds.Center.z );

		var door = colliderGo.AddComponent<TowerUniteDoor>();
		door.Motion = TowerUniteDoorMotion.Skeletal;
		door.VisualRoot = doorGo;
		door.Renderer = renderer;
		door.OpenSequence = openSequence;
		door.CloseSequence = closeSequence;
		door.Duration = duration;
		door.HideColliderWhenOpen = hideColliderWhenOpen;
		door.ColliderHinge = hideColliderWhenOpen ? Vector3.Zero : hinge;
		door.ColliderYaw = hideColliderWhenOpen ? 0f : 90f;
	}

	void BuildLightSwitch( GameObject parent, UeSkeletalMeshInstance mesh, Transform transform, Model model )
	{
		var bounds = model.Bounds;
		var switchGo = new GameObject( parent, true, string.IsNullOrEmpty( mesh.ActorName ) ? "LightSwitch" : mesh.ActorName ) { WorldTransform = transform };
		var renderer = switchGo.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.On;
		renderer.UseAnimGraph = false;
		var collider = switchGo.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = bounds.Size;

		var info = _lightSwitches.FirstOrDefault( s => s.ActorName.Equals( mesh.ActorName, StringComparison.OrdinalIgnoreCase ) );
		var key = SwitchGroupKey( info, mesh.ActorName );
		if ( !_switchGroupIds.TryGetValue( key, out var groupId ) )
		{
			groupId = MapSwitchGroupStore.Create( _lightPoolId, info?.LightActorIndices.ToArray() ?? [] );
			_switchGroupIds[key] = groupId;
		}
		var interaction = switchGo.AddComponent<LightSwitchInteraction>();
		interaction.GroupId = groupId;
		interaction.Renderer = renderer;
	}

	static string SwitchGroupKey( TowerUniteLightSwitch? info, string fallback ) =>
		!string.IsNullOrEmpty( info?.ManagerActorName ) ? info.ManagerActorName : fallback;

	static bool FixtureSlotIsEmissive( UeMeshGeometry geometry, bool[] emissive, int slot )
	{
		for ( var i = 0; i < geometry.Sections.Count && i < emissive.Length; i++ )
			if ( geometry.Sections[i].MaterialIndex == slot ) return emissive[i];
		return false;
	}

	static bool IsSwitchableEmissiveMaterial( Material material )
	{
		try
		{
			if ( material.GetFeature( "Unlit" ) != 0 ) return true;
			if ( material.GetFeature( "UseEmissiveMap" ) != 0 ) return true;
			var emissive = material.GetVector4( "g_vEmissiveColor" );
			if ( emissive.x > 0f || emissive.y > 0f || emissive.z > 0f ) return true;
		}
		catch ( Exception )
		{
			// Treat materials without readable shader parameters as non-emissive.
		}
		return false;
	}

	void SetupLightSwitchGroups()
	{
		foreach ( var lightSwitch in _lightSwitches )
		{
			var key = SwitchGroupKey( lightSwitch, lightSwitch.ActorName );
			if ( !_switchGroupIds.TryGetValue( key, out var groupId ) )
			{
				groupId = MapSwitchGroupStore.Create( _lightPoolId, lightSwitch.LightActorIndices.ToArray() );
				_switchGroupIds[key] = groupId;
			}
			foreach ( var target in lightSwitch.Targets )
			{
				if ( target.LightSourceActorIndex <= 0 || target.EmissiveMaterialIndex < 0 ) continue;
				if ( !_fixtureEmissiveTargets.TryGetValue( target.LightSourceActorIndex, out var list ) )
					_fixtureEmissiveTargets[target.LightSourceActorIndex] = list = [];
				if ( !list.Any( t => t.GroupId == groupId && t.EmissiveSlot == target.EmissiveMaterialIndex ) )
					list.Add( (groupId, target.EmissiveMaterialIndex) );
			}
		}
	}

	Material GetSwitchableEmissiveMaterial( int groupId, Material source )
	{
		var sourceKey = source.ResourcePath ?? source.Name ?? string.Empty;
		var key = (groupId, sourceKey);
		if ( _switchableEmissiveMaterials.TryGetValue( key, out var existing ) ) return existing;
		var result = source;
		try
		{
			var copy = source.CreateCopy( $"{sourceKey}#switch{groupId}" );
			if ( copy != null )
			{
				var onScale = 1f;
				var onTint = Vector3.One;
				try
				{
					onScale = copy.GetVector4( "g_flEmissiveScale" ).x;
					var tint = copy.GetVector4( "g_vColorTint" );
					onTint = new Vector3( tint.x, tint.y, tint.z );
				}
				catch ( Exception )
				{
					// Keep the default parameters if the material parameters are unavailable.
				}
				MapSwitchGroupStore.AddEmissiveMaterial( groupId, copy, onScale, onTint );
				result = copy;
			}
		}
		catch ( Exception )
		{
			// Fall back to the shared material if a runtime copy cannot be made.
		}
		_switchableEmissiveMaterials[key] = result;
		return result;
	}

	static bool IsSlidingDoorMesh( UeMeshInstance mesh )
	{
		var package = mesh.MeshPackage;
		var component = mesh.ComponentName;
		if ( package.Contains( "CondoSlidingDoorNewItem", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase );
		if ( package.Contains( "SlidingGlassHouse_Door", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase );
		if ( package.Contains( "SlidingGlassPane_Door", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase );
		if ( package.EndsWith( "/SlidingDoor", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase );
		if ( package.EndsWith( "/SlidingDoor2018", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase )
				|| component.Equals( "Door1", StringComparison.OrdinalIgnoreCase )
				|| component.Equals( "Door2", StringComparison.OrdinalIgnoreCase );
		if ( package.Contains( "ShowerDoorMove", StringComparison.OrdinalIgnoreCase ) )
			return component.Equals( "Door", StringComparison.OrdinalIgnoreCase );
		if ( package.EndsWith( "/condo/house/slidingdoor", StringComparison.OrdinalIgnoreCase ) )
			return true;
		return false;
	}

	static bool IsSwingDoorMesh( UeMeshInstance mesh )
	{
		var component = mesh.ComponentName;
		if ( component.Equals( "Frame", StringComparison.OrdinalIgnoreCase )
			|| component.Equals( "DoorFrame", StringComparison.OrdinalIgnoreCase ) )
			return false;
		var package = mesh.MeshPackage;
		if ( package.Contains( "modularDoor02", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( package.Contains( "/Doors/DoorPanel2", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( package.EndsWith( "/condo/Courtyard/Door02", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( package.Contains( "/Doors/DoorSuite", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( package.Contains( "/Theater/TheaterDoorSmall", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( package.Contains( "BlueprintAirlockDoor", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	bool IsInteractiveStaticDoor( UeMeshInstance mesh )
	{
		if ( mesh.ActorHidden ) return false;
		return IsSlidingDoorMesh( mesh ) || ( IsCondoMap && IsSwingDoorMesh( mesh ) );
	}

	bool TryBuildInteractiveStaticDoor( GameObject root, UeWorldScene scene, UeMeshInstance mesh, Transform transform )
	{
		var model = Host.GetOrBuildModel( mesh.MeshPackage, mesh.MaterialOverrides );
		if ( model is not { IsError: false } ) return false;
		var bounds = model.Bounds;
		var size = bounds.Size;
		var center = bounds.Center;
		var name = string.IsNullOrEmpty( mesh.ActorName ) ? "Door" : mesh.ActorName;
		var sliding = IsSlidingDoorMesh( mesh );

		if ( sliding )
		{
			var doorGo = new GameObject( root, true, name ) { WorldTransform = transform };
			var renderer = doorGo.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.On;

			var colliderGo = new GameObject( doorGo, true, "Block" );
			var collider = colliderGo.AddComponent<BoxCollider>();
			collider.Center = center;
			collider.Scale = size;

			var widthAxisX = size.x >= size.y;
			var width = widthAxisX ? size.x : size.y;
			var localSlide = ( widthAxisX ? Vector3.Right : Vector3.Forward ) * ( width * 0.92f );
			var door = colliderGo.AddComponent<TowerUniteDoor>();
			door.Motion = TowerUniteDoorMotion.Slide;
			door.VisualRoot = doorGo;
			door.SlideOffset = transform.Rotation * localSlide * transform.Scale;
			door.Duration = 0.55f;
			return true;
		}
		else
		{
			var widthAxisX = size.x >= size.y;
			var width = widthAxisX ? size.x : size.y;
			var hingeOnMin = ChooseSwingHingeOnMin( scene, mesh, transform, widthAxisX, width );
			var hingeLocal = new Vector3(
				widthAxisX ? ( hingeOnMin ? bounds.Mins.x : bounds.Maxs.x ) : center.x,
				widthAxisX ? center.y : ( hingeOnMin ? bounds.Mins.y : bounds.Maxs.y ),
				center.z );
			var pivot = new GameObject( root, true, name )
			{
				WorldTransform = new Transform( transform.PointToWorld( hingeLocal ), transform.Rotation, transform.Scale )
			};
			var leaf = new GameObject( pivot, true, "Leaf" )
			{
				LocalTransform = new Transform( -hingeLocal, Rotation.Identity, Vector3.One )
			};
			var renderer = leaf.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.On;
			var collider = leaf.AddComponent<BoxCollider>();
			collider.Center = center;
			collider.Scale = size;

			var door = leaf.AddComponent<TowerUniteDoor>();
			door.Motion = TowerUniteDoorMotion.Swing;
			door.VisualRoot = pivot;
			door.SwingYaw = hingeOnMin ? 90f : -90f;
			door.Duration = 0.55f;
			return true;
		}
	}

	static bool ChooseSwingHingeOnMin( UeWorldScene scene, UeMeshInstance mesh, Transform transform, bool widthAxisX, float width )
	{
		var axis = transform.Rotation * ( widthAxisX ? Vector3.Right : Vector3.Forward );
		var thicknessAxis = transform.Rotation * ( widthAxisX ? Vector3.Forward : Vector3.Right );
		var bestDistance = float.MaxValue;
		var hingeOnMin = true;
		var hasSameActorSibling = false;
		if ( !string.IsNullOrEmpty( mesh.ActorName ) )
		{
			foreach ( var other in scene.Meshes )
			{
				if ( ReferenceEquals( other, mesh ) || !IsSwingDoorMesh( other ) ) continue;
				if ( other.ActorName.Equals( mesh.ActorName, StringComparison.OrdinalIgnoreCase ) )
				{
					hasSameActorSibling = true;
					break;
				}
			}
		}
		foreach ( var other in scene.Meshes )
		{
			if ( ReferenceEquals( other, mesh ) || !IsSwingDoorMesh( other ) ) continue;
			var sameActor = !string.IsNullOrEmpty( mesh.ActorName )
				&& other.ActorName.Equals( mesh.ActorName, StringComparison.OrdinalIgnoreCase );
			if ( hasSameActorSibling && !sameActor ) continue;
			if ( !sameActor && !other.MeshPackage.Equals( mesh.MeshPackage, StringComparison.OrdinalIgnoreCase ) ) continue;
			Transform otherTransform;
			try { otherTransform = Ue4Convert.ToTransform( other.Transform ); }
			catch ( Exception ) { continue; }
			var delta = otherTransform.Position - transform.Position;
			var along = Vector3.Dot( delta, axis );
			var across = MathF.Abs( Vector3.Dot( delta, thicknessAxis ) );
			if ( MathF.Abs( along ) < width * 0.45f || MathF.Abs( along ) > width * 1.8f ) continue;
			if ( across > width * 0.8f ) continue;
			var distance = delta.Length;
			if ( distance >= bestDistance ) continue;
			bestDistance = distance;
			hingeOnMin = along > 0f;
		}
		return hingeOnMin;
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
		foreach ( var level in _loadedLevels.ToArray() ) ReleaseLevel( level );
		if ( _streamId != 0 ) LevelStreamStore.Remove( _streamId );
		_streamId = 0;
		_meshCache.Clear();
		_collisionCache.Clear();
		_partCache.Clear();
		_uv3PartCache.Clear();
		_collision.Clear();
		_instancePositions.Clear();
		_fixtureEmissiveTargets.Clear();
		_switchableEmissiveMaterials.Clear();
		// Materials created at runtime are released with the scene; recreate them on the next build instead
		// of handing out stale ones (which render as the engine's error material).
		_uv3MaterialCache.Clear();
		_plazaWaterMaterial = null;
		_oceanMaterial = null;
		_skyMaterial = null;
		_skyTexture = null;
		_terrainFallback = null;
		_houseTerrainMaterial = null;
		if ( _lightPoolId != 0 ) MapLightPoolStore.Remove( _lightPoolId );
		foreach ( var groupId in _switchGroupIds.Values ) MapSwitchGroupStore.Remove( groupId );
		_switchGroupIds.Clear();
		_lightPoolId = 0;
		Host.ReleaseSceneModels();
	}

	static bool IsBallRacePickup( UeMeshInstance mesh ) =>
		mesh.ActorClass.Contains( "BRPickup", StringComparison.OrdinalIgnoreCase );

	static bool IsHlodProxy( UeMeshInstance mesh ) =>
		mesh.ActorClass.Contains( "LODActor", StringComparison.OrdinalIgnoreCase )
		|| mesh.MeshPackage.Contains( "/Maps/HLOD/", StringComparison.OrdinalIgnoreCase );

	bool IsHiddenDebugMesh( UeMeshInstance mesh )
	{
		if ( mesh.ActorClass.StartsWith( "FishingVolume", StringComparison.OrdinalIgnoreCase )
			|| mesh.ActorClass.Contains( "InfoMarker", StringComparison.OrdinalIgnoreCase )
			|| mesh.ActorName.Contains( "InfoMarker", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( mesh.ComponentName.Equals( "Black", StringComparison.OrdinalIgnoreCase )
			&& mesh.MeshPackage.Contains( "/Engine/BasicShapes/Plane", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( !_mapName.Contains( "Bedzoom", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( mesh.ActorClass.Contains( "Pickup", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( IsHiddenTrackCollider( mesh ) ) return false;
		if ( !mesh.MeshPackage.StartsWith( "/Engine/BasicShapes/", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}


	bool IsHiddenTrackCollider( UeMeshInstance mesh )
	{
		if ( !_mapName.Contains( "Bedzoom", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.EndsWith( "/HiddenTrack", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	IEnumerable<int> BuildMeshInstances( UeWorldScene scene, GameObject root, GameObject parent )
	{
		foreach ( var mesh in scene.Meshes )
		{
			if ( string.IsNullOrEmpty( mesh.MeshPackage ) ) continue;
			if ( IsBallRacePickup( mesh ) ) continue;
			if ( IsHlodProxy( mesh ) ) continue;
			if ( IsOceanWaterSurface( mesh ) ) continue;
			var isWaterSurface = IsWaterSurfaceMesh( mesh );
			if ( IsSkyOrBackdropPackage( mesh.MeshPackage ) && !HasTerrainBackdropOverride( mesh ) ) continue;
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
			yield return 0;
			if ( IsInteractiveStaticDoor( mesh ) && TryBuildInteractiveStaticDoor( root, scene, mesh, transform ) ) continue;
			var hideVisual = mesh.ActorHidden || IsHiddenTrackCollider( mesh );
			if ( !hideVisual ) AddBoundsPoint( transform.Position );
			var geometry = GetGeometry( mesh.MeshPackage );
			if ( geometry == null ) continue;

			if ( !hideVisual )
			{
				var shadows = !IsFoliagePackage( mesh.MeshPackage );
				var fixtureTargets = mesh.ActorExportIndex > 0
					&& _fixtureEmissiveTargets.TryGetValue( mesh.ActorExportIndex, out var targets ) ? targets : null;
				Material[]? fixtureMaterials = null;
				bool[]? fixtureEmissive = null;
				if ( fixtureTargets != null )
				{
					fixtureMaterials = new Material[geometry.Sections.Count];
					fixtureEmissive = new bool[geometry.Sections.Count];
					for ( var i = 0; i < geometry.Sections.Count; i++ )
					{
						fixtureMaterials[i] = StaticMeshBuilder.ResolveMaterial( Host, geometry, mesh.MaterialOverrides, geometry.Sections[i].MaterialIndex );
						fixtureEmissive[i] = IsSwitchableEmissiveMaterial( fixtureMaterials[i] );
					}
				}
				for ( var sectionIndex = 0; sectionIndex < geometry.Sections.Count; sectionIndex++ )
				{
					var section = geometry.Sections[sectionIndex];
					if ( section.NumTriangles <= 0 ) continue;
					var material = isWaterSurface
						? GetPlazaWaterMaterial()
						: fixtureMaterials != null
							? fixtureMaterials[sectionIndex]
							: StaticMeshBuilder.ResolveMaterial( Host, geometry, mesh.MaterialOverrides, section.MaterialIndex );
					var materialKey = material.ResourcePath ?? string.Empty;
					if ( fixtureTargets != null && fixtureEmissive != null )
					{
						foreach ( var target in fixtureTargets )
						{
							var direct = section.MaterialIndex == target.EmissiveSlot;
							var fallback = !direct
								&& fixtureEmissive[sectionIndex]
								&& !FixtureSlotIsEmissive( geometry, fixtureEmissive, target.EmissiveSlot );
							if ( !direct && !fallback ) continue;
							material = GetSwitchableEmissiveMaterial( target.GroupId, material );
							materialKey = $"{materialKey}#switch{target.GroupId}";
							break;
						}
					}
					var materialPackage = GetMaterialPackage( geometry, mesh.MaterialOverrides, section.MaterialIndex );
					// Volumetric light cones come from an engine plugin that is not in the game's packages.
					if ( materialPackage?.StartsWith( "/Engine/EngineVolumetrics/", StringComparison.OrdinalIgnoreCase ) == true ) continue;
					var description = GetMaterialDescription( materialPackage );
					if ( description is { UseUv3Packer: true }
						&& ( geometry.UvChannels.Length >= 3
							|| ( geometry.UvChannels.Length == 2 && materialPackage!.EndsWith( "/FishingSignRegular", StringComparison.OrdinalIgnoreCase ) ) ) )
					{
						for ( var quadrant = 0; quadrant < 4; quadrant++ )
						{
							if ( !TowerUniteMapGeometry.HasUv3Quadrant( geometry, sectionIndex, quadrant ) ) continue;
							var tileMaterial = GetUv3Material( materialPackage!, description, quadrant );
							if ( tileMaterial == null ) continue;
							var tileKey = (mesh.MeshPackage, sectionIndex, tileMaterial.ResourcePath ?? string.Empty, quadrant);
							if ( !_uv3PartCache.TryGetValue( tileKey, out var tilePart ) )
							{
								tilePart = TowerUniteMapGeometry.CreateUv3Part( geometry, sectionIndex, tileMaterial, quadrant, shadows );
								_uv3PartCache[tileKey] = tilePart;
							}
							if ( tilePart != null ) _geometry.Add( tilePart, transform );
						}
						continue;
					}
					var key = (mesh.MeshPackage, sectionIndex, materialKey);
					if ( !_partCache.TryGetValue( key, out var part ) )
					{
						part = TowerUniteMapGeometry.CreatePart( geometry, sectionIndex, material, shadows );
						_partCache[key] = part;
					}
					if ( part != null ) _geometry.Add( part, transform );
				}
			}

			if ( !isWaterSurface && mesh.Collidable && ShouldCollide( mesh.MeshPackage ) && !IsInteractiveStaticDoor( mesh ) )
				_collision.AddGeometry( geometry, transform, GetCollision( mesh.MeshPackage, geometry ) );
		}
	}

	UeMaterialDescription? GetMaterialDescription( string? packagePath )
	{
		if ( string.IsNullOrEmpty( packagePath ) || !packagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( _materialDescriptions.TryGetValue( packagePath, out var cached ) ) return cached;
		UeMaterialDescription? result = null;
		try
		{
			var pkg = Host.ReadPackage( packagePath );
			if ( pkg != null ) result = UeMaterial.Resolve( pkg, packagePath, Host );
		}
		catch ( Exception ) { result = null; }
		_materialDescriptions[packagePath] = result;
		return result;
	}

	string? GetMaterialPackage( UeMeshGeometry geometry, string?[] overrides, int slot )
	{
		if ( overrides != null && slot >= 0 && slot < overrides.Length && !string.IsNullOrEmpty( overrides[slot] ) )
			return overrides[slot];
		if ( slot >= 0 && slot < geometry.MaterialPackages.Length ) return geometry.MaterialPackages[slot];
		return null;
	}

	Material? GetUv3Material( string packagePath, UeMaterialDescription description, int quadrant )
	{
		var key = (packagePath, quadrant);
		if ( _uv3MaterialCache.TryGetValue( key, out var cached ) ) return cached;
		Material? result = null;
		try
		{
			var variant = TowerUniteMaterialPolicy.GetUv3Tile( description, quadrant );
			var path = Host.MaterialResourcePath( packagePath );
			if ( path.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) path = path[..^5];
			result = Ue4MaterialLoader.Create( Host, $"{path}.uv3{quadrant}.vmat", variant );
		}
		catch ( Exception ) { result = null; }
		_uv3MaterialCache[key] = result;
		return result;
	}

	static bool IsOceanWaterSurface( UeMeshInstance mesh )
	{
		if ( mesh.MeshPackage.Contains( "S_WaterMeshPlaza", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( mesh.ActorName.Contains( "Ocean", StringComparison.OrdinalIgnoreCase ) ) return true;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.Contains( "WaterOcean", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	static bool IsWaterSurfaceMesh( UeMeshInstance mesh )
	{
		var p = mesh.MeshPackage;
		if ( p.Contains( "S_WaterMeshPlaza", StringComparison.OrdinalIgnoreCase ) ) return true;
		// Fountain blueprints create their water material at runtime.
		if ( mesh.ActorClass.StartsWith( "WaterTowerBP", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( p.EndsWith( "/S_WaterMesh", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( p.EndsWith( "/PoolWater", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( p.Contains( "LazyRiverWater", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( p.Contains( "CasinoWaterMesh", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( p.Contains( "DarkVoyageWaterMesh", StringComparison.OrdinalIgnoreCase ) ) return true;
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material ) && material.Contains( "WaterOcean", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	Material? GetPlazaWaterMaterial()
	{
		if ( _plazaWaterMaterial is { IsError: false } existing ) return existing;
		var waterMaterial = Material.Create( "towerunite/plaza_water.vmat", "water.shader" );
		if ( waterMaterial is not { IsError: false } ) return null;
		waterMaterial.Set( "SurfaceColor", new Vector3( 0.02f, 0.16f, 0.24f ) );
		waterMaterial.Set( "Opacity", 0.92f );
		waterMaterial.Set( "RefractionStrength", 0.1f );
		waterMaterial.Set( "WaterFogColor", new Vector3( 0.02f, 0.14f, 0.22f ) );
		waterMaterial.Set( "WaterFogDepthRange", new Vector2( 0f, 40f ) );
		waterMaterial.Set( "DetailScale", 800f );
		waterMaterial.Set( "DetailStrength", 0.2f );
		waterMaterial.Set( "g_fRoughness", 0.08f );
		return _plazaWaterMaterial = waterMaterial;
	}

	Material? GetOceanMaterial()
	{
		if ( _oceanMaterial is { IsError: false } existing ) return existing;
		var material = Material.Create( "towerunite/plaza_ocean.vmat", "shaders/towerunite/ocean.shader" );
		if ( material is not { IsError: false } ) return null;
		material.SetFeature( "UseTwoSided", 1 );
		if ( LoadOceanTexture( "/Game/BeachShader/Textures/SoftWater_N", "UseNormalMap", "g_tNormal" ) == null )
			_ = LoadOceanTexture( "/Game/BeachShader/Textures/Water_N", "UseNormalMap", "g_tNormal" );
		if ( GetSkyTexture() is { IsError: false } sky )
		{
			material.SetFeature( "UseSkyReflection", 1 );
			material.Set( "g_tSky", sky );
		}
		// Values from the game's WaterOcean material instance and the engine water settings we used for the sea.
		material.Set( "g_vDeepColor", new Vector3( 0.060f, 0.175f, 0.231f ) );
		material.Set( "g_vShallowColor", new Vector3( 0.125f, 0.451f, 0.468f ) );
		material.Set( "g_flDeepIntensity", 1.0f );
		material.Set( "g_flShallowIntensity", 0.6f );
		material.Set( "g_flColorFadeDistance", 60f );
		material.Set( "g_flRoughness", 0.10f );
		material.Set( "g_flDetailScale", 400f );
		material.Set( "g_flDetailStrength", 1.8f );
		material.Set( "g_flDetailSpeed", 0.607f );
		return _oceanMaterial = material;

		Texture? LoadOceanTexture( string texturePackage, string feature, string parameter )
		{
			try
			{
				var texture = Texture.Load( Host.TextureResourcePath( texturePackage ) );
				if ( texture is not { IsError: false } ) return null;
				material.SetFeature( feature, 1 );
				material.Set( parameter, texture );
				return texture;
			}
			catch ( Exception )
			{
				return null;
			}
		}
	}

	/// <summary>
	/// Pools and ponds are drawn with their authored meshes and get a swimmable trigger here. The ocean is drawn
	/// from the game's authored ocean tile meshes with our own surface shader, so the gaps the game leaves in the
	/// tiles around the island (subway, casino entrance hall, pier stairwells) stay dry without any switching.
	/// </summary>
	void BuildWaterVolumes( UeWorldScene scene, GameObject root )
	{
		var tiles = new List<(UeMeshGeometry Geometry, Transform Transform)>();
		var underwaterBounds = new List<BBox>();
		foreach ( var mesh in scene.Meshes )
		{
			if ( !IsWaterSurfaceMesh( mesh ) ) continue;
			Transform transform;
			try { transform = Ue4Convert.ToTransform( mesh.Transform ); }
			catch ( Exception ) { continue; }
			if ( !IsReasonableInstance( transform ) ) continue;
			if ( GetGeometry( mesh.MeshPackage ) is not { } geometry ) continue;
			if ( !IsOceanWaterSurface( mesh ) )
			{
				BuildSwimVolume( root, geometry, transform, underwaterBounds );
				continue;
			}
			tiles.Add( (geometry, transform) );
		}
		if ( tiles.Count > 0 && GetOceanMaterial() is { } material ) BuildOcean( root, tiles, material, underwaterBounds );
		if ( underwaterBounds.Count == 0 ) return;
		root.AddComponent<TowerUniteOceanEffect>().Tiles = underwaterBounds;
	}

	void BuildOcean( GameObject root, List<(UeMeshGeometry Geometry, Transform Transform)> tiles, Material material, List<BBox> underwaterBounds )
	{
		var ocean = new GameObject( root, true, "Ocean" );
		var builder = Model.Builder.WithName( $"{_mapSlug}_ocean" );
		var bounds = new BBox( Vector3.Zero, Vector3.Zero );
		var hasBounds = false;
		var triggers = new PhysicsBodyBuilder();
		const int tilesPerChunk = 8;
		const float triggerDepth = 1000f;
		for ( var start = 0; start < tiles.Count; start += tilesPerChunk )
		{
			var count = Math.Min( tilesPerChunk, tiles.Count - start );
			var vertices = new List<TowerUniteMapGeometry.MapVertex>( count * 1089 );
			var indices = new List<int>( count * 6144 );
			var chunkMin = new Vector3( float.MaxValue );
			var chunkMax = new Vector3( float.MinValue );
			for ( var t = 0; t < count; t++ )
			{
				var (geometry, transform) = tiles[start + t];
				var offset = vertices.Count;
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				foreach ( var position in geometry.Positions )
				{
					var p = transform.PointToWorld( Ue4Convert.Point( position ) );
					min = new Vector3( MathF.Min( min.x, p.x ), MathF.Min( min.y, p.y ), MathF.Min( min.z, p.z ) );
					max = new Vector3( MathF.Max( max.x, p.x ), MathF.Max( max.y, p.y ), MathF.Max( max.z, p.z ) );
					vertices.Add( new TowerUniteMapGeometry.MapVertex
					{
						Position = p,
						Normal = Vector3.Up,
						Tangent = new Vector4( 1, 0, 0, 1 ),
						Uv = new Vector2( p.x, p.y ) / 1024f
					} );
					chunkMin = new Vector3( MathF.Min( chunkMin.x, p.x ), MathF.Min( chunkMin.y, p.y ), MathF.Min( chunkMin.z, p.z ) );
					chunkMax = new Vector3( MathF.Max( chunkMax.x, p.x ), MathF.Max( chunkMax.y, p.y ), MathF.Max( chunkMax.z, p.z ) );
					bounds = hasBounds ? bounds.AddPoint( p ) : new BBox( p, p );
					hasBounds = true;
				}
				foreach ( var index in geometry.Indices ) indices.Add( offset + (int)index );
				underwaterBounds.Add( new BBox( new Vector3( min.x, min.y, max.z - 1000f ), new Vector3( max.x, max.y, max.z ) ) );
				// One swim trigger box per authored tile, so the gaps in the tiles stay out of the water.
				var half = ( max - min ) * 0.5f;
				triggers.AddBox( new Vector3( half.x, half.y, triggerDepth * 0.5f ),
					new Transform( new Vector3( ( min.x + max.x ) * 0.5f, ( min.y + max.y ) * 0.5f, max.z - triggerDepth * 0.5f ), Rotation.Identity ) );
			}
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray() );
			mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
			mesh.Bounds = new BBox( chunkMin, chunkMax );
			builder.AddMesh( mesh );
		}
		var renderer = ocean.AddComponent<ModelRenderer>();
		renderer.Model = builder.WithViewBounds( bounds ).Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		AddWaterTrigger( root, triggers );
	}

	void AddWaterTrigger( GameObject root, PhysicsBodyBuilder body )
	{
		var physics = PhysicsGroupDescription.Create( $"{_mapSlug}/water_{_physics.Count}.vphys", [body] );
		if ( physics == null ) return;
		_physics.Add( physics );
		var go = new GameObject( root, true, "PoolWater" ) { IsStatic = true };
		go.Tags.Add( "water" );
		var collider = go.AddComponent<PhysicsCollider>();
		collider.Static = true;
		collider.IsTrigger = true;
		collider.Physics = physics;
		go.AddComponent<WaterVolume>();
	}

	void BuildSwimVolume( GameObject root, UeMeshGeometry geometry, Transform transform, List<BBox> underwaterBounds )
	{
		const float cell = 48f;
		var points = new Vector3[geometry.Positions.Length];
		for ( var i = 0; i < points.Length; i++ ) points[i] = transform.PointToWorld( Ue4Convert.Point( geometry.Positions[i] ) );

		// Rasterize the surface onto a coarse grid, then cover it with boxes.
		var rows = new SortedDictionary<int, SortedSet<int>>();
		for ( var i = 0; i + 2 < geometry.Indices.Length; i += 3 )
		{
			var a = points[geometry.Indices[i]];
			var b = points[geometry.Indices[i + 1]];
			var c = points[geometry.Indices[i + 2]];
			var area = ( b.x - a.x ) * ( c.y - a.y ) - ( b.y - a.y ) * ( c.x - a.x );
			if ( MathF.Abs( area ) < 1e-4f ) continue;
			var x1 = (int)MathF.Floor( MathF.Max( a.x, MathF.Max( b.x, c.x ) ) / cell );
			var y1 = (int)MathF.Floor( MathF.Max( a.y, MathF.Max( b.y, c.y ) ) / cell );
			for ( var y = (int)MathF.Floor( MathF.Min( a.y, MathF.Min( b.y, c.y ) ) / cell ); y <= y1; y++ )
			{
				for ( var x = (int)MathF.Floor( MathF.Min( a.x, MathF.Min( b.x, c.x ) ) / cell ); x <= x1; x++ )
				{
					var px = ( x + 0.5f ) * cell;
					var py = ( y + 0.5f ) * cell;
					var u = ( ( px - a.x ) * ( c.y - a.y ) - ( py - a.y ) * ( c.x - a.x ) ) / area;
					var v = ( ( b.x - a.x ) * ( py - a.y ) - ( b.y - a.y ) * ( px - a.x ) ) / area;
					if ( u < 0 || v < 0 || u + v > 1 ) continue;
					if ( !rows.TryGetValue( y, out var row ) ) rows[y] = row = [];
					row.Add( x );
				}
			}
		}
		if ( rows.Count == 0 ) return;

		var body = new PhysicsBodyBuilder();
		var depth = MeasureDepth();
		var z = transform.Position.z - depth * 0.5f;
		// Runs that repeat on following rows grow into one taller box.
		var open = new Dictionary<(int From, int To), int>();
		var previousY = int.MinValue;
		foreach ( var (y, row) in rows )
		{
			var runs = new HashSet<(int From, int To)>();
			var from = int.MinValue;
			var last = int.MinValue;
			foreach ( var x in row )
			{
				if ( x != last + 1 )
				{
					if ( last != int.MinValue ) runs.Add( (from, last) );
					from = x;
				}
				last = x;
			}
			runs.Add( (from, last) );
			foreach ( var (run, startY) in open.ToArray() )
			{
				if ( y == previousY + 1 && runs.Remove( run ) ) continue;
				AddBox( run, startY, previousY );
				open.Remove( run );
			}
			foreach ( var run in runs ) open[run] = y;
			previousY = y;
		}
		foreach ( var (run, startY) in open ) AddBox( run, startY, previousY );

		AddWaterTrigger( root, body );

		// Rooms can lie right under a pool, so the trigger must stop at its floor.
		float MeasureDepth()
		{
			// Deeper than any pool in the game; a floor further down belongs to another room.
			const float maxDepth = 130f;
			const int samples = 64;
			var top = transform.Position.z;
			var count = rows.Values.Sum( r => r.Count );
			var step = Math.Max( 1, count / samples );
			var depths = new List<float>();
			var index = 0;
			foreach ( var (y, row) in rows )
			{
				foreach ( var x in row )
				{
					if ( index++ % step != 0 ) continue;
					if ( _collision.TrySampleHeight( ( x + 0.5f ) * cell, ( y + 0.5f ) * cell, top - maxDepth, top - 1f, highest: true, out var floor ) )
						depths.Add( top - floor );
				}
			}
			// Floors made of plain collision boxes are not sampled; most pools are waist to chest deep.
			if ( depths.Count < 4 ) return 48f;
			depths.Sort();
			return depths[depths.Count * 9 / 10] + 4f;
		}

		void AddBox( (int From, int To) run, int startY, int endY )
		{
			var extents = new Vector3( ( run.To - run.From + 1 ) * cell * 0.5f, ( endY - startY + 1 ) * cell * 0.5f, depth * 0.5f );
			var center = new Vector3( run.From * cell + extents.x, startY * cell + extents.y, z );
			body.AddBox( extents, new Transform( center, Rotation.Identity ) );
			underwaterBounds.Add( new BBox( center - extents, center + extents ) );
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

	/// <summary>
	/// The game's own reflection captures become room probes. A probe's cubemap is what lights its room as well
	/// as what reflects in it, so without one every interior is lit by the sky instead of by its own lamps.
	/// Each renders once when enabled and never updates again.
	/// </summary>
	bool BuildReflectionProbes( UeWorldScene scene, GameObject root )
	{
		var added = 0;
		var probes = new GameObject( root, true, "ReflectionProbes" );
		foreach ( var capture in scene.ReflectionCaptures )
		{
			Transform transform;
			try { transform = Ue4Convert.ToTransform( capture.Transform ); }
			catch ( Exception ) { continue; }
			var k = Ue4Convert.InchesPerCentimeter;
			Vector3 half;
			if ( capture.Box )
				half = new Vector3( capture.Extents.X * k, capture.Extents.Y * k, capture.Extents.Z * k );
			else
			{
				var radius = capture.InfluenceRadius * k * transform.Scale.x;
				if ( radius <= 1f ) continue;
				half = new Vector3( radius, radius, radius );
			}
			if ( half.x < 8f || half.y < 8f || half.z < 8f ) continue;
			// Tiny or huge captures are mistakes or sky fill, not rooms.
			if ( MathF.Max( half.x, MathF.Max( half.y, half.z ) ) > 12000f ) continue;
			var go = new GameObject( probes, true, "RoomProbe" );
			go.WorldPosition = transform.Position;
			go.WorldRotation = transform.Rotation;
			// Enabled by the warmer below once the scene is actually rendered: a capture taken during the build
			// misses the sky and darkens its room, and one enabled while walking visibly ramps the room's light.
			var captureGo = new GameObject( go, false, "Capture" );
			var probe = captureGo.AddComponent<EnvmapProbe>();
			probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
			probe.Resolution = EnvmapProbe.CubemapResolution.Medium;
			probe.Projection = capture.Box ? SceneCubemap.ProjectionMode.Box : SceneCubemap.ProjectionMode.Sphere;
			probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
			probe.MultiBounce = false;
			probe.MaxDistance = 1_000_000f;
			probe.ZNear = 1f;
			probe.ZFar = Math.Clamp( MathF.Max( half.x, MathF.Max( half.y, half.z ) ) * 3f, 512f, 8192f );
			probe.Bounds = new BBox( -half, half );
			probe.Priority = 200;
			probe.TintColor = new Color( capture.Brightness, capture.Brightness, capture.Brightness, 1f );
			added++;
		}
		if ( added == 0 ) probes.Destroy();
		return added > 0;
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
		for ( var i = 0; i < scene.Landscapes.Count; i++ )
		{
			try
			{
				var component = scene.Landscapes[i];
				var mainTerrain = component.MaterialPackage?.Contains( "PlazaLandscape", StringComparison.OrdinalIgnoreCase ) == true;
				var step = mainTerrain ? 1 : ( scene.Landscapes.Count <= 24 ? 1 : 4 );
				BuildLandscape( component, step, mainTerrain ? 2 : 4 );
			}
			catch ( Exception )
			{
				// Skip a malformed terrain component; the rest of the map can still load.
			}
		}
	}

	void BuildLandscape( UeLandscapeComponent component, int step, int colStep )
	{
		var quads = component.ComponentSizeQuads;
		if ( quads <= 0 ) return;
		var intervals = Math.Max( 1, ( quads + step - 1 ) / step );
		var side = intervals + 1;
		var count = side * side;
		var positions = new Vector3[count];
		var vertices = new List<TowerUniteMapGeometry.MapVertex>( count );
		var hidden = component.Visibility != null ? new float[count] : null;

		for ( var iy = 0; iy < side; iy++ )
		{
			var localY = (int)MathF.Round( iy * (float)quads / intervals );
			for ( var ix = 0; ix < side; ix++ )
			{
				var localX = (int)MathF.Round( ix * (float)quads / intervals );
				var height = SampleLandscapeHeight( component, localX, localY );
				var local = new UeVector3( localX, localY, ( height - 32768f ) / 128f );
				var world = component.Transform.TransformPosition( local );
				positions[iy * side + ix] = Ue4Convert.Point( world );
				if ( hidden != null ) hidden[iy * side + ix] = SampleLandscapeVisibility( component, localX, localY );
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
				vertices.Add( new TowerUniteMapGeometry.MapVertex
				{
					Position = positions[index],
					Normal = normal,
					Uv = new Vector2( positions[index].x / 256f, positions[index].y / 256f )
				} );
			}
		}

		var indices = new List<int>( intervals * intervals * 6 );
		for ( var iy = 0; iy < intervals; iy++ )
		{
			for ( var ix = 0; ix < intervals; ix++ )
			{
				var a = iy * side + ix;
				var b = a + 1;
				var c = a + side;
				var d = c + 1;
				AddTerrainTriangle( indices, vertices, hidden, a, b, d );
				AddTerrainTriangle( indices, vertices, hidden, a, d, c );
			}
		}
		if ( indices.Count < 3 ) return;

		var material = ResolveLandscapeMaterial( component.MaterialPackage );
		var part = TowerUniteMapGeometry.CreatePart( material, vertices.ToArray(), indices.ToArray(), solo: true );
		_geometry.Add( part, IdentityTransform );

		if ( hidden != null )
		{
			// Collide with the clipped surface so holes line up with what is drawn.
			for ( var i = 0; i < indices.Count; i += 3 )
				_collision.AddTriangle( vertices[indices[i]].Position, vertices[indices[i + 1]].Position, vertices[indices[i + 2]].Position );
			return;
		}

		// Terrain collision uses a coarser grid than the visual mesh.
		colStep = Math.Max( colStep, 2 );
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
				var a = colPositions[iy * colSide + ix];
				var b = colPositions[iy * colSide + ix + 1];
				var c = colPositions[( iy + 1 ) * colSide + ix];
				var d = colPositions[( iy + 1 ) * colSide + ix + 1];
				_collision.AddTriangle( a, d, b );
				_collision.AddTriangle( a, c, d );
			}
		}
	}

	// The landscape material clips where 1 - visibility falls below UE's default 0.3333 mask threshold.
	const float LandscapeHoleThreshold = 255f * ( 1f - 0.3333f );

	static float SampleLandscapeVisibility( UeLandscapeComponent component, int localX, int localY )
	{
		var (x, y) = LandscapeTexel( component, localX, localY );
		x = Math.Clamp( x, 0, component.VisibilityWidth - 1 );
		y = Math.Clamp( y, 0, component.VisibilityHeight - 1 );
		return component.Visibility![y * component.VisibilityWidth + x];
	}

	/// <summary>Add a terrain triangle, cutting away the part inside a landscape hole along the interpolated mask edge.</summary>
	static void AddTerrainTriangle( List<int> indices, List<TowerUniteMapGeometry.MapVertex> vertices, float[]? hidden, int a, int b, int c )
	{
		if ( Vector3.Cross( vertices[b].Position - vertices[a].Position, vertices[c].Position - vertices[a].Position ).z < 0 ) (b, c) = (c, b);
		if ( hidden == null )
		{
			indices.Add( a ); indices.Add( b ); indices.Add( c );
			return;
		}

		Span<int> corners = stackalloc int[] { a, b, c };
		Span<int> polygon = stackalloc int[4];
		var count = 0;
		for ( var i = 0; i < 3; i++ )
		{
			var current = corners[i];
			var next = corners[( i + 1 ) % 3];
			var currentVisible = hidden[current] <= LandscapeHoleThreshold;
			if ( currentVisible ) polygon[count++] = current;
			if ( currentVisible == hidden[next] <= LandscapeHoleThreshold ) continue;
			var t = ( LandscapeHoleThreshold - hidden[current] ) / ( hidden[next] - hidden[current] );
			var from = vertices[current];
			var to = vertices[next];
			polygon[count++] = vertices.Count;
			vertices.Add( new TowerUniteMapGeometry.MapVertex
			{
				Position = from.Position + ( to.Position - from.Position ) * t,
				Normal = ( from.Normal + ( to.Normal - from.Normal ) * t ).Normal,
				Uv = from.Uv + ( to.Uv - from.Uv ) * t
			} );
		}
		for ( var i = 2; i < count; i++ )
		{
			indices.Add( polygon[0] ); indices.Add( polygon[i - 1] ); indices.Add( polygon[i] );
		}
	}

	/// <summary>Height and weight maps repeat the shared edge between subsections, so quads do not map 1:1 to texels.</summary>
	static (int X, int Y) LandscapeTexel( UeLandscapeComponent component, int localX, int localY )
	{
		if ( component.NumSubsections <= 1 || component.SubsectionSizeQuads <= 0 ) return (localX, localY);
		var subsectionVerts = component.SubsectionSizeQuads + 1;
		var span = Math.Max( 1, subsectionVerts - 1 );
		var subX = ( localX - 1 ) / span;
		var subY = ( localY - 1 ) / span;
		var innerX = ( localX - 1 ) % span + 1;
		var innerY = ( localY - 1 ) % span + 1;
		if ( subX < 0 ) { subX = 0; innerX = 0; }
		if ( subY < 0 ) { subY = 0; innerY = 0; }
		return (subX * subsectionVerts + innerX, subY * subsectionVerts + innerY);
	}

	static float SampleLandscapeHeight( UeLandscapeComponent component, int localX, int localY )
	{
		var map = component.Heightmap;
		if ( map == null || map.Width <= 0 || map.Height <= 0 || map.Pixels.Length < map.Width * map.Height ) return 0;
		var (texX, texY) = LandscapeTexel( component, localX, localY );
		texX = Math.Clamp( texX + component.HeightmapOffsetX, 0, map.Width - 1 );
		texY = Math.Clamp( texY + component.HeightmapOffsetY, 0, map.Height - 1 );
		var pixel = map.Pixels[texY * map.Width + texX];
		return ( pixel.R << 8 ) | pixel.G;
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

	void BuildLights( UeWorldScene scene, GameObject root, bool streamed = false )
	{
		var selected = new List<UeLight>();
		var candidates = new List<UeLight>();
		var directionals = new List<UeLight>();
		var skyColors = new List<Color>();
		var managedActors = new HashSet<int>();
		foreach ( var lightSwitch in _lightSwitches )
			foreach ( var actorIndex in lightSwitch.LightActorIndices )
				managedActors.Add( actorIndex );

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
				if ( !streamed && directionals.Count < 2 ) directionals.Add( light );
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
		selected.AddRange( directionals );
		// Every local light goes in the pool, which keeps the nearest ones lit. A fixed set chosen once leaves
		// each interior dark; rooms are lit by their own lamps.
		_lightPoolId = MapLightPoolStore.Create();
		foreach ( var light in candidates )
		{
			if ( !light.Kind.Equals( "Point", StringComparison.OrdinalIgnoreCase )
				&& !light.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase )
				&& !light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) )
				continue;
			MapLightPoolStore.Add( _lightPoolId, light );
		}
		var pool = root.AddComponent<TowerUniteLightPool>();
		pool.PoolId = _lightPoolId;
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

		if ( streamed ) return; // the map already owns the ambient light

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

	Material? GetSkyMaterial()
	{
		if ( _skyMaterial is { IsError: false } existing ) return existing;
		var texture = GetSkyTexture();
		if ( texture is null ) return null;
		var material = Material.Create( "towerunite/sky.vmat", "shaders/sky.shader", false );
		if ( material is null ) return null;
		material.Set( "g_tSkyTexture", texture );
		material.Set( "SkyTexture", texture );
		_skyMaterial = material;
		return material;
	}

	Texture? GetSkyTexture()
	{
		if ( _skyTexture is { IsError: false } existing ) return existing;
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
		return _skyTexture = texture;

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

	void BuildSpawns( UeWorldScene scene, GameObject root )
	{
		if ( _mapName.Equals( "L_ThePlaza2018", StringComparison.OrdinalIgnoreCase ) )
			AdjustPlazaSpawns( scene );
		var spawns = scene.Spawns;
		if ( spawns.Count == 0 && _mapName.StartsWith( "ZM_Escape_", StringComparison.OrdinalIgnoreCase ) )
			spawns = EscapeMasterSpawns();
		foreach ( var spawn in spawns )
		{
			var go = new GameObject( root, true, "PlayerStart" ) { LocalTransform = Ue4Convert.ToTransform( spawn.Transform ) };
			go.AddComponent<SpawnPoint>();
		}
	}

	void AdjustPlazaSpawns( UeWorldScene scene )
	{
		const float k = Ue4Convert.InchesPerCentimeter;
		foreach ( var spawn in scene.Spawns )
		{
			var x = spawn.Transform.M30;
			var y = spawn.Transform.M31;
			var bestTerrainZ = float.NegativeInfinity;
			foreach ( var component in scene.Landscapes )
			{
				var m = component.Transform;
				if ( MathF.Abs( m.M01 ) > 1e-4f || MathF.Abs( m.M02 ) > 1e-4f
					|| MathF.Abs( m.M10 ) > 1e-4f || MathF.Abs( m.M12 ) > 1e-4f
					|| MathF.Abs( m.M20 ) > 1e-4f || MathF.Abs( m.M21 ) > 1e-4f ) continue;
				if ( MathF.Abs( m.M00 ) < 1e-6f || MathF.Abs( m.M11 ) < 1e-6f || MathF.Abs( m.M22 ) < 1e-6f ) continue;
				var lx = ( x - m.M30 ) / m.M00;
				var ly = ( y - m.M31 ) / m.M11;
				if ( lx < 0 || ly < 0 || lx > component.ComponentSizeQuads || ly > component.ComponentSizeQuads ) continue;
				var height = SampleLandscapeHeight( component, (int)MathF.Round( lx ), (int)MathF.Round( ly ) );
				var localZ = ( height - 32768f ) / 128f;
				var worldZ = localZ * m.M22 + m.M32;
				if ( worldZ > bestTerrainZ ) bestTerrainZ = worldZ;
			}

			if ( float.IsFinite( bestTerrainZ ) )
			{
				var sx = x * k;
				var sy = -y * k;
				var terrainSbox = bestTerrainZ * k;
				if ( _collision.TrySampleHeight( sx, sy, terrainSbox + 4f * k, terrainSbox + 300f * k, highest: false, out var floorZ ) )
				{
					spawn.Transform.M32 = floorZ / k + 8f;
				}
				else if ( bestTerrainZ > spawn.Transform.M32 + 50f )
					spawn.Transform.M32 = bestTerrainZ + 20f;
			}
			var position = Ue4Convert.Point( new UeVector3( x, y, spawn.Transform.M32 ) );
			spawn.Transform.M32 += _collision.HeightToClearProps( position ) / k;
		}
	}

	List<UeSpawn> EscapeMasterSpawns()
	{
		var result = new List<UeSpawn>();
		if ( !_hasBounds ) return result;
		var masterPackage = Host.ReadPackage( "/Game/Maps/ZM_Escape" );
		if ( masterPackage == null ) return result;
		var masterScene = UeWorld.Parse( masterPackage, Host );
		var translation = UeWorld.GetStreamingLevelTranslation( masterPackage, _package );
		foreach ( var spawn in masterScene.Spawns )
		{
			var local = spawn.Transform;
			local.M30 -= translation.X;
			local.M31 -= translation.Y;
			local.M32 -= translation.Z;
			var point = Ue4Convert.Point( new UeVector3( local.M30, local.M31, local.M32 ) );
			const float margin = 1000f;
			if ( point.x < _boundsMin.x - margin || point.x > _boundsMax.x + margin
				|| point.y < _boundsMin.y - margin || point.y > _boundsMax.y + margin
				|| point.z < _boundsMin.z - margin || point.z > _boundsMax.z + margin )
				continue;
			result.Add( new UeSpawn { Transform = local } );
		}
		return result;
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

	UeCollisionShapeData? GetCollision( string packagePath, UeMeshGeometry? geometry )
	{
		if ( string.IsNullOrEmpty( packagePath ) ) return null;
		if ( _collisionCache.TryGetValue( packagePath, out var cached ) ) return cached;
		UeCollisionShapeData? result = null;
		try
		{
			var pkg = Host.ReadPackage( packagePath );
			if ( pkg != null )
			{
				var parsed = UeCollision.Parse( pkg );
				if ( parsed.HasShapes && !parsed.ComplexAsSimple ) result = parsed;
				if ( result != null
					&& _mapName.StartsWith( "BR_", StringComparison.OrdinalIgnoreCase )
					&& result.Convexes.Count == 1
					&& result.Spheres.Count == 0 && result.Boxes.Count == 0 && result.Sphyls.Count == 0
					&& geometry != null && geometry.Positions.Length > 200
					&& result.Convexes[0].Vertices.Length * 4 < geometry.Positions.Length )
				{
					// Ball Race course islands are detailed concave meshes with one coarse auto-generated hull.
					// The hull spans over the visual floor; use the visual triangle mesh instead.
					result = null;
				}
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

	static bool HasTerrainBackdropOverride( UeMeshInstance mesh )
	{
		foreach ( var material in mesh.MaterialOverrides )
			if ( !string.IsNullOrEmpty( material )
				&& ( material.Contains( "EuropaTerrainBackdrop", StringComparison.OrdinalIgnoreCase )
					|| material.Contains( "OasisSand", StringComparison.OrdinalIgnoreCase ) ) )
				return true;
		return false;
	}

	static bool ShouldCollide( string packagePath ) => !IsFoliagePackage( packagePath ) && !IsSkyOrBackdropPackage( packagePath ) && !IsCloudPackage( packagePath )
		&& !packagePath.Contains( "/Maps/HLOD/", StringComparison.OrdinalIgnoreCase );

	static bool IsCloudPackage( string packagePath )
	{
		var path = packagePath.ToLowerInvariant();
		return path.Contains( "/clouds/" ) || path.Contains( "cloud_plane" );
	}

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

		readonly List<BBox> _shapeBounds = [];

		public void Clear()
		{
			_cells.Clear();
			_shapeBounds.Clear();
		}

		/// <summary>How far to raise a player standing at <paramref name="position"/> so they start on top of a low prop, not inside it.</summary>
		public float HeightToClearProps( Vector3 position )
		{
			const float playerRadius = 16f;
			const float maxPropHeight = 60f;
			var z = position.z;
			for ( var pass = 0; pass < 4; pass++ )
			{
				var top = z;
				foreach ( var box in _shapeBounds )
				{
					if ( position.x + playerRadius < box.Mins.x || position.x - playerRadius > box.Maxs.x
						|| position.y + playerRadius < box.Mins.y || position.y - playerRadius > box.Maxs.y
						|| z + 1f < box.Mins.z || z >= box.Maxs.z || box.Maxs.z - position.z > maxPropHeight ) continue;
					top = MathF.Max( top, box.Maxs.z + 1f );
				}
				if ( top <= z ) break;
				z = top;
			}
			return z - position.z;
		}

		void TrackHull( Vector3[] points )
		{
			var bounds = new BBox { Mins = points[0], Maxs = points[0] };
			foreach ( var p in points ) bounds = bounds.AddPoint( p );
			_shapeBounds.Add( bounds );
		}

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

		/// <summary>Finds the lowest or highest floor between two heights.</summary>
		public bool TrySampleHeight( float x, float y, float minZ, float maxZ, bool highest, out float height )
		{
			height = float.NaN;
			var cx = (int)MathF.Floor( x / CellSize );
			var cy = (int)MathF.Floor( y / CellSize );
			for ( var dx = -2; dx <= 2; dx++ )
			{
				for ( var dy = -2; dy <= 2; dy++ )
				{
					if ( !_cells.TryGetValue( ( cx + dx, cy + dy ), out var cell ) ) continue;
					var vertices = cell.Vertices;
					var indices = cell.Indices;
					for ( var i = 0; i + 2 < indices.Count; i += 3 )
					{
						var a = vertices[(int)indices[i]];
						var b = vertices[(int)indices[i + 1]];
						var c = vertices[(int)indices[i + 2]];
						if ( x < MathF.Min( a.x, MathF.Min( b.x, c.x ) ) || x > MathF.Max( a.x, MathF.Max( b.x, c.x ) )
							|| y < MathF.Min( a.y, MathF.Min( b.y, c.y ) ) || y > MathF.Max( a.y, MathF.Max( b.y, c.y ) ) ) continue;
						var d = ( b.y - c.y ) * ( a.x - c.x ) + ( c.x - b.x ) * ( a.y - c.y );
						if ( MathF.Abs( d ) < 1e-6f ) continue;
						var u = ( ( b.y - c.y ) * ( x - c.x ) + ( c.x - b.x ) * ( y - c.y ) ) / d;
						var v = ( ( c.y - a.y ) * ( x - c.x ) + ( a.x - c.x ) * ( y - c.y ) ) / d;
						var w = 1f - u - v;
						if ( u < -1e-4f || v < -1e-4f || w < -1e-4f ) continue;
						var cross = Vector3.Cross( b - a, c - a );
						var crossLength = cross.Length;
						if ( crossLength < 1e-6f || cross.z <= crossLength * 0.15f ) continue;
						var hz = u * a.z + v * b.z + w * c.z;
						if ( hz < minZ || hz > maxZ ) continue;
						if ( float.IsNaN( height ) || ( highest ? hz > height : hz < height ) ) height = hz;
					}
				}
			}
			return float.IsFinite( height );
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
				if ( Vector3.Dot( cross, faceNormal ) < 0 ) AddTriangle( world[a], world[c], world[b] );
				else AddTriangle( world[a], world[b], world[c] );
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
				TrackHull( points );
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
				TrackHull( points );
				cell.HasShapes = true;
			}
		}

		static bool IsFinite( Vector3 v ) => float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

		public IEnumerable<int> Build( GameObject parent, string mapSlug, List<PhysicsGroupDescription> resources )
		{
			foreach ( var kvp in _cells )
			{
				var cell = kvp.Value;
				if ( cell.Indices.Count < 3 && !cell.HasShapes ) continue;
				yield return 0;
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
