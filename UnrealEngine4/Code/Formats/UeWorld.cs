using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine4.Formats;

public enum UeLevelLoading
{
	Skip,
	WithMap,
	/// <summary>Load only while the viewer is inside one of the level's streaming volumes.</summary>
	InVolume
}

public interface IUe4WorldContext
{
	UeLevelLoading GetLevelLoading( string levelPackage, bool initiallyLoaded, bool hasVolumes ) =>
		initiallyLoaded ? UeLevelLoading.WithMap : hasVolumes ? UeLevelLoading.InVolume : UeLevelLoading.Skip;
	Ue4Package? LoadPackage( string packagePath );
	UeSpawn? TryGetCustomSpawn( Ue4Package package, UeExport actor, UeStruct actorProps, UeMatrix44 worldTransform, out bool preferred )
	{
		preferred = false;
		return null;
	}
}

public sealed class UeMeshInstance
{
	public string MeshPackage = string.Empty;
	public string ActorClass = string.Empty;
	public string ActorName = string.Empty;
	public string ComponentName = string.Empty;
	public string?[] MaterialOverrides = [];
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public bool Collidable = true;
	public bool ActorHidden;
	public int ActorExportIndex;
}

public sealed class UeSplineMesh
{
	public string MeshPackage = string.Empty;
	public string?[] MaterialOverrides = [];
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public UeVector3 StartPos;
	public UeVector3 StartTangent;
	public UeVector3 EndPos;
	public UeVector3 EndTangent;
	public UeVector2 StartScale = new( 1, 1 );
	public UeVector2 EndScale = new( 1, 1 );
	public UeVector2 StartOffset;
	public UeVector2 EndOffset;
	public float StartRoll;
	public float EndRoll;
	public int ForwardAxis = 1;
	public bool Collidable = true;
}

public sealed class UeLandscapeComponent
{
	public UeTextureData Heightmap = null!;
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public int ComponentSizeQuads;
	public int SubsectionSizeQuads;
	public int NumSubsections = 1;
	public int HeightmapOffsetX;
	public int HeightmapOffsetY;
	public string? MaterialPackage;
	public byte[]? Visibility;
	public int VisibilityWidth;
	public int VisibilityHeight;
}

public sealed class UeLight
{
	public string Kind = "Point"; // Point, Spot, Rect, Directional, Sky
	public string ActorClass = string.Empty;
	public string ActorName = string.Empty;
	public int ActorExportIndex;
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public float Intensity = 1;
	public UeColor Color = new( 255, 255, 255, 255 );
	public float AttenuationRadius = 1000;
	public float InnerConeAngle;
	public float OuterConeAngle = 44;
	public float SourceRadius;
	public bool CastShadows = true;
	public bool AffectsWorld = true;
}

public sealed class UeSpawn
{
	public UeMatrix44 Transform = UeMatrix44.Identity;
}

public sealed class UeDecalInstance
{
	public string MaterialPackage = string.Empty;
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public UeVector3 Size = new( 128, 128, 128 );
}

public sealed class UeSkeletalMeshInstance
{
	public string MeshPackage = string.Empty;
	public string ActorClass = string.Empty;
	public string ActorName = string.Empty;
	public string ComponentName = string.Empty;
	public string?[] MaterialOverrides = [];
	public UeMatrix44 Transform = UeMatrix44.Identity;
}

/// <summary>A sublevel the game streams in when the viewer enters one of its volumes.</summary>
public sealed class UeStreamedLevel
{
	public string Package = string.Empty;
	public UeMatrix44 Transform = UeMatrix44.Identity;
	/// <summary>World space hull vertices of each streaming volume.</summary>
	public List<UeVector3[]> Volumes = [];
}

/// <summary>A reflection capture placed in the level; it also lights the room it encloses.</summary>
public sealed class UeReflectionCapture
{
	public bool Box;
	public UeMatrix44 Transform;
	public UeVector3 Extents;
	public float InfluenceRadius;
	public float Brightness = 1;
}

public sealed class UeWorldScene
{
	public Ue4Package? RootPackage;
	public List<UeMeshInstance> Meshes = [];
	public List<UeSplineMesh> Splines = [];
	public List<UeLandscapeComponent> Landscapes = [];
	public List<UeLight> Lights = [];
	public List<UeSpawn> Spawns = [];
	public List<UeDecalInstance> Decals = [];
	public List<UeSkeletalMeshInstance> SkeletalMeshes = [];
	public List<UeStreamedLevel> StreamedLevels = [];
	public List<UeReflectionCapture> ReflectionCaptures = [];
	public HashSet<string> LoadedPackages = new( StringComparer.OrdinalIgnoreCase );
	public int RenderableComponents;
	public int SkippedComponents;
	public Dictionary<string, int> SkipReasons = new( StringComparer.OrdinalIgnoreCase );
}

public static class UeWorld
{
	public static UeWorldScene Parse( Ue4Package rootPackage, IUe4WorldContext context ) => Parse( rootPackage, context, UeMatrix44.Identity );

	public static UeWorldScene Parse( Ue4Package rootPackage, IUe4WorldContext context, UeMatrix44 transform )
	{
		var scene = new UeWorldScene { RootPackage = rootPackage };
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		ParseMapPackage( rootPackage, context, scene, visited, 0, transform );
		return scene;
	}

	static void ParseMapPackage( Ue4Package package, IUe4WorldContext context, UeWorldScene scene, HashSet<string> visited, int depth, UeMatrix44 levelTransform )
	{
		if ( depth > 16 || !visited.Add( package.PackagePath ) ) return;
		scene.LoadedPackages.Add( package.PackagePath );
		var worldExport = package.FindExportByClass( "World" );
		if ( worldExport == null ) throw new InvalidDataException( $"No World export in map {package.PackagePath}" );

		var worldProps = package.GetProperties( worldExport );
		var worldData = package.GetExportDataWithProperties( worldExport, out var worldCursor );
		Ue4Package.SkipObjectGuid( worldData, ref worldCursor, worldData.Length );

		var persistentLevelRef = Ue4Package.ReadInt( worldData, ref worldCursor );
		var extraObjectsCount = Ue4Package.ReadInt( worldData, ref worldCursor );
		if ( extraObjectsCount < 0 || extraObjectsCount > 10_000_000 ) throw new InvalidDataException( $"Invalid world extra objects count in {package.PackagePath}" );
		worldCursor += extraObjectsCount * 4;
		var streamingCount = Ue4Package.ReadInt( worldData, ref worldCursor );
		if ( streamingCount < 0 || streamingCount > 1_000_000 ) throw new InvalidDataException( $"Invalid world streaming level count in {package.PackagePath}" );
		var streamingRefs = new int[streamingCount];
		for ( var i = 0; i < streamingCount; i++ ) streamingRefs[i] = Ue4Package.ReadInt( worldData, ref worldCursor );

		var levelExport = ResolveExport( package, persistentLevelRef );
		if ( levelExport != null )
			ExtractLevel( package, levelExport, context, scene, visited, depth, levelTransform );

		foreach ( var streamingRef in streamingRefs )
		{
			if ( streamingRef <= 0 || streamingRef > package.Exports.Count ) continue;
			var streamingExport = package.Exports[streamingRef - 1];
			var streamingProps = package.GetProperties( streamingExport );
			var alwaysLoaded = streamingExport.ClassName.Contains( "AlwaysLoaded", StringComparison.OrdinalIgnoreCase );
			var shouldLoad = streamingProps.GetBool( "bShouldBeLoaded", false ) || streamingProps.GetBool( "bShouldBeVisible", false );
			var targetPackage = ResolveStreamingLevelPackage( package, streamingProps );
			if ( string.IsNullOrEmpty( targetPackage ) ) continue;
			var stem = targetPackage[( targetPackage.LastIndexOf( '/' ) + 1 )..];
			if ( stem.EndsWith( "_BuiltData", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_HLOD", StringComparison.OrdinalIgnoreCase ) ) continue;
			var levelWorld = UeMatrix44.Multiply( ReadLevelTransform( streamingProps ), levelTransform );
			var volumes = ReadStreamingVolumes( package, streamingProps, levelTransform );
			var loading = context.GetLevelLoading( targetPackage, alwaysLoaded || shouldLoad, volumes.Count > 0 );
			if ( loading == UeLevelLoading.Skip ) continue;
			if ( loading == UeLevelLoading.InVolume && volumes.Count > 0 )
			{
				scene.StreamedLevels.Add( new UeStreamedLevel { Package = targetPackage, Transform = levelWorld, Volumes = volumes } );
				continue;
			}
			var levelPackage = context.LoadPackage( targetPackage );
			if ( levelPackage != null )
				ParseMapPackage( levelPackage, context, scene, visited, depth + 1, levelWorld );
		}
	}

	static void ExtractLevel( Ue4Package package, UeExport levelExport, IUe4WorldContext context, UeWorldScene scene, HashSet<string> visited, int depth, UeMatrix44 levelTransform )
	{
		var levelData = package.GetExportDataWithProperties( levelExport, out var cursor );
		Ue4Package.SkipObjectGuid( levelData, ref cursor, levelData.Length );
		var actorCount = Ue4Package.ReadInt( levelData, ref cursor );
		if ( actorCount < 0 || actorCount > 1_000_000 ) throw new InvalidDataException( $"Invalid actor count in {package.PackagePath}" );
		var actorRefs = new int[actorCount];
		for ( var i = 0; i < actorCount; i++ ) actorRefs[i] = Ue4Package.ReadInt( levelData, ref cursor );

		var actorSet = new HashSet<int>();
		foreach ( var actorRef in actorRefs )
			if ( actorRef > 0 && actorRef <= package.Exports.Count ) actorSet.Add( actorRef );

		// Exports owned by an actor (walking OuterIndex chains through nested subobjects).
		var componentsByActor = new Dictionary<int, List<UeExport>>();
		foreach ( var export in package.Exports )
		{
			if ( !IsComponentClass( export.ClassName ) ) continue;
			var owner = FindActorOwner( package, export, actorSet );
			if ( owner <= 0 ) continue;
			if ( !componentsByActor.TryGetValue( owner, out var list ) ) componentsByActor[owner] = list = [];
			list.Add( export );
		}

		var transformCache = new Dictionary<int, UeTrs>();
		var blueprintCache = new Dictionary<string, BlueprintDefaults?>( StringComparer.OrdinalIgnoreCase );
		var templateCache = new Dictionary<string, (UeExport Export, Ue4Package Package)?>( StringComparer.OrdinalIgnoreCase );
		var playerStartCache = new Dictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
		var playerStarts = new List<UeSpawn>();
		var modeSpawns = new List<UeSpawn>();

		foreach ( var actorRef in actorRefs )
		{
			if ( actorRef <= 0 || actorRef > package.Exports.Count ) continue;
			var actor = package.Exports[actorRef - 1];
			var actorProps = package.GetProperties( actor );
			var actorHidden = actorProps.GetBool( "bHidden", false ) || actorProps.GetBool( "bHiddenInGame", false );
			var rootRef = actorProps.GetObjectRef( "RootComponent" );
			componentsByActor.TryGetValue( actorRef, out var components );
			var byName = new Dictionary<string, UeExport>( StringComparer.OrdinalIgnoreCase );
			if ( components != null )
				foreach ( var comp in components ) byName[NormalizeComponentName( comp.ObjectName )] = comp;

			BlueprintDefaults? bp = LoadBlueprintDefaults( package, actor, context, blueprintCache );
			var componentDefaults = new Dictionary<int, (Ue4Package Package, UeExport Export)>();
			if ( components != null )
			{
				foreach ( var comp in components )
				{
					UeExport? defComp = null;
					Ue4Package? defPkg = null;
					var template = ResolveTemplateComponent( package, comp, context, templateCache, 0 );
					if ( template != null ) { defComp = template.Value.Export; defPkg = template.Value.Package; }
					if ( defComp == null && bp != null )
					{
						if ( bp.ByName.TryGetValue( NormalizeComponentName( comp.ObjectName ), out var namedDefault )
							|| bp.ByName.TryGetValue( comp.ObjectName, out namedDefault ) )
						{
							defComp = namedDefault;
							defPkg = bp.Package;
						}
					}
					if ( defComp != null && defPkg != null ) componentDefaults[comp.Index] = (defPkg, defComp);
				}
			}

			var rootIsSpotLight = rootRef > 0 && rootRef <= package.Exports.Count
				&& package.Exports[rootRef - 1].ClassName.Contains( "SpotLightComponent", StringComparison.OrdinalIgnoreCase );
			var defaultRootRotation = rootIsSpotLight && actor.ClassName.Contains( "SpotLight", StringComparison.OrdinalIgnoreCase )
				? new UeRotator( -90f, 0f, 0f )
				: (UeRotator?)null;
			var rootWorld = ComputeComponentWorld( package, rootRef, transformCache, 0, componentDefaults: componentDefaults, defaultRelativeRotation: defaultRootRotation );
			if ( componentDefaults.TryGetValue( rootRef, out var rootDefaults ) )
				rootWorld = ComputeComponentWorld( package, rootRef, new Dictionary<int, UeTrs>(), 0, defaultsProps: rootDefaults.Package.GetProperties( rootDefaults.Export ), componentDefaults: componentDefaults, defaultRelativeRotation: defaultRootRotation );

			if ( components != null )
			{
				foreach ( var comp in components )
				{
					componentDefaults.TryGetValue( comp.Index, out var defaults );
					UeExport? defComp = defaults.Export;
					Ue4Package? defPkg = defaults.Package;
					ProcessComponent( package, comp, rootWorld, transformCache, scene, 0, defComp, defPkg, componentDefaults, actor.ClassName, actorHidden, actor.ObjectName, actorRef, levelTransform );
				}
			}

			// Blueprint CDO components not serialized as actor subobjects.
			if ( bp != null && bp.AllComponents.Count > 0 )
			{
				var cdoRootRef = bp.Package.GetProperties( bp.Cdo ).GetObjectRef( "RootComponent" );
				foreach ( var defComp in bp.AllComponents )
				{
					if ( byName.ContainsKey( NormalizeComponentName( defComp.ObjectName ) ) ) continue;
					UeExport? templateComp = null;
					Ue4Package? templatePkg = null;
					var defProps = bp.Package.GetProperties( defComp );
					if ( defProps.Find( "StaticMesh" ) == null && defProps.Find( "SkeletalMesh" ) == null )
					{
						var template = ResolveTemplateComponent( bp.Package, defComp, context, templateCache, 0 );
						if ( template != null ) { templateComp = template.Value.Export; templatePkg = template.Value.Package; }
					}
					ProcessComponent( bp.Package, defComp, rootWorld, new Dictionary<int, UeTrs>(), scene, cdoRootRef, templateComp, templatePkg, null, actor.ClassName, actorHidden, actor.ObjectName, actorRef, levelTransform );
				}
			}

			var spawnTrs = IsIdentityTransform( levelTransform ) ? rootWorld : UeTrs.Compose( rootWorld, UeTrs.FromMatrix( levelTransform ) );
			var spawnWorld = spawnTrs.ToMatrix();
			if ( IsPlayerStartActor( package, actor, context, playerStartCache ) )
			{
				playerStarts.Add( new UeSpawn { Transform = spawnWorld } );
			}
			else if ( context.TryGetCustomSpawn( package, actor, actorProps, spawnWorld, out var preferredSpawn ) is { } customSpawn )
			{
				if ( preferredSpawn ) modeSpawns.Add( customSpawn );
				else playerStarts.Add( customSpawn );
			}
		}

		if ( modeSpawns.Count > 0 )
			scene.Spawns.AddRange( modeSpawns );
		else if ( playerStarts.Count > 0 )
			scene.Spawns.AddRange( playerStarts );
	}

	sealed class BlueprintDefaults
	{
		public required Ue4Package Package;
		public required UeExport Cdo;
		public required Dictionary<int, List<UeExport>> Components;
		public required List<UeExport> AllComponents;
		public required Dictionary<string, UeExport> ByName;
	}

	static BlueprintDefaults? LoadBlueprintDefaults( Ue4Package package, UeExport actor, IUe4WorldContext context, Dictionary<string, BlueprintDefaults?> cache )
	{
		var blueprintClass = ResolveBlueprintClassImport( package, actor.ClassIndex );
		if ( blueprintClass == null ) return null;
		var key = blueprintClass.PackagePath + "|" + blueprintClass.ObjectName;
		if ( cache.TryGetValue( key, out var cached ) ) return cached;
		var bpPackage = context.LoadPackage( blueprintClass.PackagePath );
		BlueprintDefaults? result = null;
		if ( bpPackage != null )
		{
			var classExport = bpPackage.FindExport( blueprintClass.ObjectName );
			var cdo = bpPackage.FindExport( "Default__" + blueprintClass.ObjectName )
				?? bpPackage.Exports.FirstOrDefault( e => e.ObjectName.StartsWith( "Default__", StringComparison.OrdinalIgnoreCase ) && e.OuterIndex == 0 );
			if ( cdo != null )
			{
				var owned = new Dictionary<int, List<UeExport>>();
				var all = new List<UeExport>();
				var byName = new Dictionary<string, UeExport>( StringComparer.OrdinalIgnoreCase );
				var ownerSet = new HashSet<int> { cdo.Index };
				if ( classExport != null ) ownerSet.Add( classExport.Index );
				foreach ( var export in bpPackage.Exports )
				{
					if ( !IsComponentClass( export.ClassName ) ) continue;
					var owner = FindActorOwner( bpPackage, export, ownerSet );
					if ( owner <= 0 ) continue;
					if ( !owned.TryGetValue( owner, out var list ) ) owned[owner] = list = [];
					list.Add( export );
					all.Add( export );
					byName[NormalizeComponentName( export.ObjectName )] = export;
				}
				result = new BlueprintDefaults { Package = bpPackage, Cdo = cdo, Components = owned, AllComponents = all, ByName = byName };
			}
		}
		cache[key] = result;
		return result;
	}

	static (UeExport Export, Ue4Package Package)? ResolveTemplateComponent( Ue4Package package, UeExport component, IUe4WorldContext context,
		Dictionary<string, (UeExport Export, Ue4Package Package)?> cache, int depth )
	{
		if ( depth > 8 ) return null;
		var templateRef = component.TemplateIndex;
		if ( templateRef == 0 ) return null;
		UeExport? target = null;
		Ue4Package? targetPackage = null;
		if ( templateRef > 0 )
		{
			if ( templateRef > package.Exports.Count ) return null;
			target = package.Exports[templateRef - 1];
			targetPackage = package;
		}
		else
		{
			var importIndex = -templateRef - 1;
			if ( importIndex < 0 || importIndex >= package.Imports.Count ) return null;
			var import = package.Imports[importIndex];
			if ( string.IsNullOrEmpty( import.PackagePath ) || !import.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return null;
			var key = import.PackagePath + "|" + import.ObjectName;
			if ( cache.TryGetValue( key, out var cached ) ) return cached;
			var targetPackageCandidate = context.LoadPackage( import.PackagePath );
			if ( targetPackageCandidate == null ) { cache[key] = null; return null; }
			target = targetPackageCandidate.FindExport( import.ObjectName );
			targetPackage = targetPackageCandidate;
			if ( target == null ) { cache[key] = null; return null; }
			var props = targetPackage.GetProperties( target );
			if ( props.Find( "StaticMesh" ) == null && props.Find( "SkeletalMesh" ) == null )
			{
				var deeper = ResolveTemplateComponent( targetPackage, target, context, cache, depth + 1 );
				if ( deeper != null ) { cache[key] = deeper; return deeper; }
			}
			var resolved = (target, targetPackage);
			cache[key] = resolved;
			return resolved;
		}
		if ( target != null && targetPackage != null )
		{
			var props = targetPackage.GetProperties( target );
			if ( props.Find( "StaticMesh" ) != null || props.Find( "SkeletalMesh" ) != null ) return (target, targetPackage);
			var deeper = ResolveTemplateComponent( targetPackage, target, context, cache, depth + 1 );
			if ( deeper != null ) return deeper;
			return (target, targetPackage);
		}
		return null;
	}

	static string NormalizeComponentName( string name ) =>
		name.EndsWith( "_GEN_VARIABLE", StringComparison.OrdinalIgnoreCase ) ? name[..^"_GEN_VARIABLE".Length] : name;

	static bool IsGeneratedStaticMeshComponentName( string name )
	{
		const string prefix = "StaticMesh";
		if ( name.Length < prefix.Length + 16 || !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return false;
		for ( var i = prefix.Length; i < name.Length; i++ )
		{
			var c = name[i];
			var hex = ( c >= '0' && c <= '9' ) || ( c >= 'a' && c <= 'f' ) || ( c >= 'A' && c <= 'F' );
			if ( !hex ) return false;
		}
		return true;
	}

	static void ProcessComponent( Ue4Package package, UeExport component, UeTrs actorRootWorld, Dictionary<int, UeTrs> cache, UeWorldScene scene,
		int cdoRootRef = 0, UeExport? defaultsComponent = null, Ue4Package? defaultsPackage = null,
		Dictionary<int, (Ue4Package Package, UeExport Export)>? componentDefaults = null, string actorClass = "", bool actorHidden = false, string actorName = "", int actorExportIndex = 0,
		UeMatrix44 levelTransform = default )
	{
		var props = package.GetProperties( component );
		var defaultsProps = defaultsComponent != null && defaultsPackage != null ? defaultsPackage.GetProperties( defaultsComponent ) : null;
		var ownHidden = props.Find( "bHiddenInGame" );
		if ( ownHidden != null && ownHidden.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "hiddenOwn" ); return; }
		var inheritedHidden = defaultsProps?.Find( "bHiddenInGame" );
		if ( ownHidden == null && inheritedHidden != null && inheritedHidden.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "hiddenInherited" ); return; }
		var visible = props.Find( "bVisible" ) ?? defaultsProps?.Find( "bVisible" );
		if ( visible != null && !visible.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "notVisible" ); return; }
		// Shadow proxies: simplified shells that only cast shadows for the real buildings.
		var mainPass = props.Find( "bRenderInMainPass" ) ?? defaultsProps?.Find( "bRenderInMainPass" );
		if ( mainPass != null && !mainPass.BoolValue ) actorHidden = true;
		if ( actorHidden && !IsStaticMeshComponentClass( component.ClassName ) ) { scene.SkippedComponents++; AddSkip( scene, "actorHidden" ); return; }

		var world = ComputeComponentWorld( package, component.Index, cache, 0, actorRootWorld, cdoRootRef, defaultsProps, componentDefaults );
		if ( levelTransform.M33 != 0 && !IsIdentityTransform( levelTransform ) )
			world = UeTrs.Compose( world, UeTrs.FromMatrix( levelTransform ) );
		var worldMatrix = world.ToMatrix();
		if ( IsSplineMeshComponent( component.ClassName ) )
		{
			ProcessSplineMesh( package, component, props, defaultsComponent, defaultsPackage, worldMatrix, scene );
			return;
		}
		if ( IsLandscapeComponent( component.ClassName ) )
		{
			ProcessLandscape( package, component, props, worldMatrix, scene );
			return;
		}
		if ( component.ClassName.Contains( "DecalComponent", StringComparison.OrdinalIgnoreCase ) )
		{
			ProcessDecal( package, component, props, defaultsProps, defaultsPackage, worldMatrix, scene );
			return;
		}
		if ( component.ClassName.Contains( "ReflectionCaptureComponent", StringComparison.OrdinalIgnoreCase ) )
		{
			ProcessReflectionCapture( package, component, props, defaultsProps, worldMatrix, scene );
			return;
		}
		if ( component.ClassName.Contains( "SkeletalMeshComponent", StringComparison.OrdinalIgnoreCase ) )
		{
			ProcessSkeletalMesh( package, component, props, defaultsProps, defaultsPackage, worldMatrix, scene, actorClass, actorName );
			return;
		}
		if ( IsStaticMeshComponentClass( component.ClassName ) )
		{
			if ( IsGeneratedStaticMeshComponentName( component.ObjectName ) )
			{
				scene.SkippedComponents++;
				AddSkip( scene, "generatedComponent" );
				return;
			}
			var ownMeshProp = props.Find( "StaticMesh" );
			var meshProp = ownMeshProp ?? defaultsProps?.Find( "StaticMesh" );
			var meshPackage = string.Empty;
			if ( meshProp != null && meshProp.ObjectRef != 0 )
			{
				meshPackage = ownMeshProp != null
					? package.ResolveObjectPackagePath( meshProp.ObjectRef )
					: defaultsPackage?.ResolveObjectPackagePath( meshProp.ObjectRef ) ?? string.Empty;
			}
			if ( string.IsNullOrEmpty( meshPackage ) ) { scene.SkippedComponents++; AddSkip( scene, "noMeshProp" ); return; }
			var overrides = ReadMaterialOverrides( package, props );
			if ( overrides.Length == 0 && defaultsProps != null && defaultsPackage != null )
				overrides = ReadMaterialOverrides( defaultsPackage, defaultsProps );
			var collidable = IsCollisionEnabled( props, defaultsProps ) && !IsFoliageComponent( component.ClassName );
			scene.RenderableComponents++;
			if ( IsInstancedComponentClass( component.ClassName ) )
			{
				var parsed = TryReadInstanceTransforms( package, component, out var instances );
				if ( ( !parsed || instances.Count == 0 ) && defaultsComponent != null && defaultsPackage != null )
				{
					if ( TryReadInstanceTransforms( defaultsPackage, defaultsComponent, out var defaultInstances ) )
					{
						parsed = true;
						instances = defaultInstances;
					}
				}
				if ( !parsed )
				{
					scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, ActorName = actorName, ComponentName = component.ObjectName, MaterialOverrides = overrides, Transform = worldMatrix, Collidable = collidable, ActorHidden = actorHidden, ActorExportIndex = actorExportIndex } );
				}
				else
				{
					foreach ( var local in instances )
					{
						var localTrs = UeTrs.FromMatrix( local );
						scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, ActorName = actorName, ComponentName = component.ObjectName, MaterialOverrides = overrides, Transform = UeTrs.Compose( localTrs, world ).ToMatrix(), Collidable = collidable, ActorHidden = actorHidden, ActorExportIndex = actorExportIndex } );
					}
				}
			}
			else
			{
				scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, ActorName = actorName, ComponentName = component.ObjectName, MaterialOverrides = overrides, Transform = worldMatrix, Collidable = collidable, ActorHidden = actorHidden, ActorExportIndex = actorExportIndex } );
			}
			return;
		}

		if ( props.GetBool( "bAffectsWorld", true ) == false ) return;
		var intensity = props.GetFloat( "Intensity", 1f );
		if ( intensity <= 0 ) return;
		var colorProp = props.Find( "LightColor" );
		var color = colorProp != null ? colorProp.AsColor() : new UeColor( 255, 255, 255, 255 );
		var attenuation = props.GetFloat( "AttenuationRadius", 1000f );
		var light = new UeLight
		{
			ActorClass = actorClass,
			ActorName = actorName,
			ActorExportIndex = actorExportIndex,
			Transform = worldMatrix,
			Intensity = intensity,
			Color = color,
			AttenuationRadius = attenuation,
			InnerConeAngle = props.GetFloat( "InnerConeAngle", 0f ),
			OuterConeAngle = props.GetFloat( "OuterConeAngle", 44f ),
			SourceRadius = props.GetFloat( "SourceRadius", 0f ),
			CastShadows = props.GetBool( "CastShadows", true ),
			AffectsWorld = true
		};
		var cls = component.ClassName;
		if ( cls.Contains( "DirectionalLight", StringComparison.OrdinalIgnoreCase ) ) light.Kind = "Directional";
		else if ( cls.Contains( "SkyLight", StringComparison.OrdinalIgnoreCase ) ) light.Kind = "Sky";
		else if ( cls.Contains( "SpotLight", StringComparison.OrdinalIgnoreCase ) ) light.Kind = "Spot";
		else if ( cls.Contains( "RectLight", StringComparison.OrdinalIgnoreCase ) ) light.Kind = "Rect";
		else if ( cls.Contains( "PointLight", StringComparison.OrdinalIgnoreCase ) ) light.Kind = "Point";
		else return;
		scene.Lights.Add( light );
	}

	static UeTrs ComputeComponentWorld( Ue4Package package, int componentRef, Dictionary<int, UeTrs> cache, int depth,
		UeTrs actorRootWorld = default, int cdoRootRef = 0, UeStruct? defaultsProps = null,
		Dictionary<int, (Ue4Package Package, UeExport Export)>? componentDefaults = null, UeRotator? defaultRelativeRotation = null )
	{
		var hasRoot = actorRootWorld.Rotation.M33 != 0 || actorRootWorld.Scale.X != 0 || actorRootWorld.Scale.Y != 0 || actorRootWorld.Scale.Z != 0;
		var rootWorld = hasRoot ? actorRootWorld : UeTrs.Identity;
		if ( depth > 32 ) return UeTrs.Identity;
		if ( componentRef <= 0 || componentRef > package.Exports.Count ) return rootWorld;
		if ( cdoRootRef > 0 && componentRef == cdoRootRef )
			return actorRootWorld;
		if ( cache.TryGetValue( componentRef, out var cached ) ) return cached;

		var comp = package.Exports[componentRef - 1];
		var props = package.GetProperties( comp );
		if ( defaultsProps == null && componentDefaults != null && componentDefaults.TryGetValue( componentRef, out var foundDefaults ) )
			defaultsProps = foundDefaults.Package.GetProperties( foundDefaults.Export );
		var locProp = props.Find( "RelativeLocation" ) ?? defaultsProps?.Find( "RelativeLocation" );
		var rotProp = props.Find( "RelativeRotation" ) ?? defaultsProps?.Find( "RelativeRotation" );
		var scaleProp = props.Find( "RelativeScale3D" ) ?? defaultsProps?.Find( "RelativeScale3D" );
		var loc = locProp is { } lp ? lp.AsVector() : default;
		var rot = rotProp is { } rp ? rp.AsRotator() : defaultRelativeRotation ?? default;
		var scale = scaleProp is { } sp ? sp.AsVector() : new UeVector3( 1, 1, 1 );
		if ( scale.X == 0 && scale.Y == 0 && scale.Z == 0 ) scale = new UeVector3( 1, 1, 1 );
		var local = UeTrs.FromTransform( loc, rot, scale );
		var attachProp = props.Find( "AttachParent" );
		var attach = attachProp?.ObjectRef ?? 0;
		var inheritedAttach = attachProp == null && defaultsProps != null && defaultsProps.GetObjectRef( "AttachParent" ) != 0;
		UeTrs world;
		if ( attach != 0 )
		{
			UeTrs parent;
			if ( cdoRootRef > 0 && attach == cdoRootRef ) parent = rootWorld;
			else if ( attach > 0 && attach <= package.Exports.Count )
				parent = ComputeComponentWorld( package, attach, cache, depth + 1, rootWorld, cdoRootRef,
					componentDefaults != null && componentDefaults.TryGetValue( attach, out var parentDefaults ) ? parentDefaults.Package.GetProperties( parentDefaults.Export ) : null,
					componentDefaults );
			else if ( attach < 0 )
				parent = rootWorld;
			else parent = UeTrs.Identity;
			world = UeTrs.Compose( local, parent );
		}
		else if ( inheritedAttach )
		{
			world = UeTrs.Compose( local, rootWorld );
		}
		else
		{
			world = local;
			if ( hasRoot && cdoRootRef > 0 )
				world = UeTrs.Compose( local, rootWorld );
		}
		cache[componentRef] = world;
		return world;
	}

	static void AddSkip( UeWorldScene scene, string reason )
	{
		scene.SkipReasons.TryGetValue( reason, out var count );
		scene.SkipReasons[reason] = count + 1;
	}

	static int FindActorOwner( Ue4Package package, UeExport export, HashSet<int> actorSet )
	{
		var current = export.OuterIndex;
		for ( var i = 0; i < 16 && current > 0 && current <= package.Exports.Count; i++ )
		{
			if ( actorSet.Contains( current ) ) return current;
			current = package.Exports[current - 1].OuterIndex;
		}
		return 0;
	}

	static bool IsComponentClass( string className ) =>
		className.Contains( "Component", StringComparison.OrdinalIgnoreCase ) || className.Equals( "Actor", StringComparison.OrdinalIgnoreCase );

	static bool IsSplineMeshComponent( string className ) =>
		className.Contains( "SplineMeshComponent", StringComparison.OrdinalIgnoreCase );

	static bool IsLandscapeComponent( string className ) =>
		className.Contains( "LandscapeComponent", StringComparison.OrdinalIgnoreCase )
		&& !className.Contains( "Heightfield", StringComparison.OrdinalIgnoreCase )
		&& !className.Contains( "Collision", StringComparison.OrdinalIgnoreCase );

	static bool IsFoliageComponent( string className ) =>
		className.Contains( "Foliage", StringComparison.OrdinalIgnoreCase );

	static bool IsCollisionEnabled( UeStruct props, UeStruct? defaults )
	{
		var body = props.Find( "BodyInstance" )?.Struct ?? defaults?.Find( "BodyInstance" )?.Struct;
		if ( body != null )
		{
			var enabled = body.Find( "CollisionEnabled" )?.StringValue ?? string.Empty;
			if ( enabled.Contains( "NoCollision", StringComparison.OrdinalIgnoreCase ) ) return false;
			var profile = body.Find( "CollisionProfileName" )?.StringValue ?? string.Empty;
			if ( profile.Equals( "NoCollision", StringComparison.OrdinalIgnoreCase ) ) return false;
		}
		var disabled = props.Find( "bDisableCollision" ) ?? defaults?.Find( "bDisableCollision" );
		if ( disabled != null && disabled.BoolValue ) return false;
		return true;
	}

	static void ProcessSplineMesh( Ue4Package package, UeExport component, UeStruct props, UeExport? defaultsComponent, Ue4Package? defaultsPackage,
		UeMatrix44 world, UeWorldScene scene )
	{
		var defaultsProps = defaultsComponent != null && defaultsPackage != null ? defaultsPackage.GetProperties( defaultsComponent ) : null;
		var ownMeshProp = props.Find( "StaticMesh" );
		var meshProp = ownMeshProp ?? defaultsProps?.Find( "StaticMesh" );
		var meshPackage = string.Empty;
		if ( meshProp != null && meshProp.ObjectRef != 0 )
		{
			meshPackage = ownMeshProp != null
				? package.ResolveObjectPackagePath( meshProp.ObjectRef )
				: defaultsPackage?.ResolveObjectPackagePath( meshProp.ObjectRef ) ?? string.Empty;
		}
		if ( string.IsNullOrEmpty( meshPackage ) ) { scene.SkippedComponents++; AddSkip( scene, "noMeshProp" ); return; }

		var spline = props.Find( "SplineParams" )?.Struct ?? defaultsProps?.Find( "SplineParams" )?.Struct;
		if ( spline == null ) { scene.SkippedComponents++; AddSkip( scene, "noSplineParams" ); return; }

		var overrides = ReadMaterialOverrides( package, props );
		if ( overrides.Length == 0 && defaultsProps != null && defaultsPackage != null )
			overrides = ReadMaterialOverrides( defaultsPackage, defaultsProps );

		var startPos = spline.Find( "StartPos" )?.AsVector() ?? default;
		var startTangent = spline.Find( "StartTangent" )?.AsVector() ?? default;
		var endPos = spline.Find( "EndPos" )?.AsVector() ?? default;
		var endTangent = spline.Find( "EndTangent" )?.AsVector() ?? default;
		var axisProp = props.Find( "ForwardAxis" ) ?? defaultsProps?.Find( "ForwardAxis" );
		var forwardAxis = ReadSplineAxis( axisProp );
		if ( forwardAxis < 0 || forwardAxis > 2 ) forwardAxis = DominantAxis( endPos - startPos );

		var startScaleProp = spline.Find( "StartScale" );
		var endScaleProp = spline.Find( "EndScale" );
		scene.Splines.Add( new UeSplineMesh
		{
			MeshPackage = meshPackage,
			MaterialOverrides = overrides,
			Transform = world,
			StartPos = startPos,
			StartTangent = startTangent,
			EndPos = endPos,
			EndTangent = endTangent,
			StartScale = startScaleProp != null ? startScaleProp.AsVector2() : new UeVector2( 1, 1 ),
			EndScale = endScaleProp != null ? endScaleProp.AsVector2() : new UeVector2( 1, 1 ),
			StartOffset = spline.Find( "StartOffset" )?.AsVector2() ?? default,
			EndOffset = spline.Find( "EndOffset" )?.AsVector2() ?? default,
			StartRoll = spline.Find( "StartRoll" )?.FloatValue ?? 0f,
			EndRoll = spline.Find( "EndRoll" )?.FloatValue ?? 0f,
			ForwardAxis = forwardAxis,
			Collidable = IsCollisionEnabled( props, defaultsProps )
		} );
		scene.RenderableComponents++;
	}

	static int ReadSplineAxis( UeProperty? prop )
	{
		if ( prop == null ) return -1;
		if ( prop.Kind == UePropertyKind.Byte ) return prop.ByteValue;
		if ( prop.Kind == UePropertyKind.Int ) return prop.IntValue;
		var name = prop.StringValue;
		if ( string.IsNullOrEmpty( name ) ) return -1;
		var split = name.LastIndexOf( "::", StringComparison.Ordinal );
		if ( split >= 0 ) name = name[( split + 2 )..];
		if ( name.StartsWith( "X", StringComparison.OrdinalIgnoreCase ) ) return 0;
		if ( name.StartsWith( "Y", StringComparison.OrdinalIgnoreCase ) ) return 1;
		if ( name.StartsWith( "Z", StringComparison.OrdinalIgnoreCase ) ) return 2;
		return int.TryParse( name, out var value ) ? value : -1;
	}

	static int ReadByteProperty( UeProperty? prop )
	{
		if ( prop == null ) return -1;
		if ( prop.Kind == UePropertyKind.Byte || prop.Kind == UePropertyKind.Int ) return prop.ByteValue;
		return int.TryParse( prop.StringValue, out var value ) ? value : -1;
	}

	static int DominantAxis( UeVector3 delta )
	{
		var ax = MathF.Abs( delta.X );
		var ay = MathF.Abs( delta.Y );
		var az = MathF.Abs( delta.Z );
		if ( ax >= ay && ax >= az ) return 0;
		if ( ay >= az ) return 1;
		return 2;
	}

	static void ProcessSkeletalMesh( Ue4Package package, UeExport component, UeStruct props, UeStruct? defaultsProps, Ue4Package? defaultsPackage, UeMatrix44 world, UeWorldScene scene, string actorClass, string actorName )
	{
		var ownMesh = props.Find( "SkeletalMesh" );
		var meshProp = ownMesh ?? defaultsProps?.Find( "SkeletalMesh" );
		var meshPackage = string.Empty;
		if ( meshProp != null && meshProp.ObjectRef != 0 )
		{
			meshPackage = ownMesh != null
				? package.ResolveObjectPackagePath( meshProp.ObjectRef )
				: defaultsPackage?.ResolveObjectPackagePath( meshProp.ObjectRef ) ?? string.Empty;
		}
		if ( string.IsNullOrEmpty( meshPackage ) ) { scene.SkippedComponents++; AddSkip( scene, "skeletalNoMeshProp" ); return; }
		var overrides = ReadMaterialOverrides( package, props );
		if ( overrides.Length == 0 && defaultsProps != null && defaultsPackage != null )
			overrides = ReadMaterialOverrides( defaultsPackage, defaultsProps );
		scene.SkeletalMeshes.Add( new UeSkeletalMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, ActorName = actorName, ComponentName = component.ObjectName, MaterialOverrides = overrides, Transform = world } );
		scene.RenderableComponents++;
	}

	static void ProcessReflectionCapture( Ue4Package package, UeExport component, UeStruct props, UeStruct? defaultsProps, UeMatrix44 world, UeWorldScene scene )
	{
		var brightness = ( props.Find( "Brightness" ) ?? defaultsProps?.Find( "Brightness" ) )?.FloatValue ?? 1f;
		if ( brightness <= 0 ) return;
		var trs = UeTrs.FromMatrix( world );
		scene.ReflectionCaptures.Add( new UeReflectionCapture
		{
			Box = component.ClassName.Contains( "Box", StringComparison.OrdinalIgnoreCase ),
			Transform = world,
			Extents = new UeVector3( MathF.Abs( trs.Scale.X ), MathF.Abs( trs.Scale.Y ), MathF.Abs( trs.Scale.Z ) ),
			InfluenceRadius = ( props.Find( "InfluenceRadius" ) ?? defaultsProps?.Find( "InfluenceRadius" ) )?.FloatValue ?? 0f,
			Brightness = brightness
		} );
	}

	static void ProcessDecal( Ue4Package package, UeExport component, UeStruct props, UeStruct? defaultsProps, Ue4Package? defaultsPackage, UeMatrix44 world, UeWorldScene scene )
	{
		var ownMaterial = props.Find( "DecalMaterial" );
		var materialProp = ownMaterial ?? defaultsProps?.Find( "DecalMaterial" );
		var materialPackage = string.Empty;
		if ( materialProp != null && materialProp.ObjectRef != 0 )
		{
			materialPackage = ownMaterial != null
				? package.ResolveObjectPackagePath( materialProp.ObjectRef )
				: defaultsPackage?.ResolveObjectPackagePath( materialProp.ObjectRef ) ?? string.Empty;
		}
		if ( string.IsNullOrEmpty( materialPackage ) || !materialPackage.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) )
		{
			scene.SkippedComponents++;
			AddSkip( scene, "decalNoMaterial" );
			return;
		}
		var size = ( props.Find( "DecalSize" ) ?? defaultsProps?.Find( "DecalSize" ) )?.AsVector() ?? new UeVector3( 128, 128, 128 );
		if ( size.X <= 0 && size.Y <= 0 && size.Z <= 0 ) size = new UeVector3( 128, 128, 128 );
		scene.Decals.Add( new UeDecalInstance { MaterialPackage = materialPackage, Transform = world, Size = size } );
		scene.RenderableComponents++;
	}

	static void ProcessLandscape( Ue4Package package, UeExport component, UeStruct props, UeMatrix44 world, UeWorldScene scene )
	{
		var heightmapRef = props.GetObjectRef( "HeightmapTexture" );
		if ( heightmapRef <= 0 || heightmapRef > package.Exports.Count ) { scene.SkippedComponents++; AddSkip( scene, "landscapeNoHeightmap" ); return; }
		var heightmapExport = package.Exports[heightmapRef - 1];
		if ( !heightmapExport.ClassName.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) )
		{
			scene.SkippedComponents++;
			AddSkip( scene, "landscapeHeightmapNotTexture" );
			return;
		}

		UeTextureData heightmap;
		try
		{
			heightmap = UeTexture.Parse( package, heightmapExport );
		}
		catch ( Exception )
		{
			scene.SkippedComponents++;
			AddSkip( scene, "landscapeBadHeightmap" );
			return;
		}
		if ( heightmap.Width <= 0 || heightmap.Height <= 0 || heightmap.Pixels.Length < heightmap.Width * heightmap.Height )
		{
			scene.SkippedComponents++;
			AddSkip( scene, "landscapeEmptyHeightmap" );
			return;
		}

		var scaleBias = props.Find( "HeightmapScaleBias" );
		var biasZ = 0f;
		var biasW = 0f;
		if ( scaleBias?.Raw is { Length: >= 16 } raw )
		{
			biasZ = BitConverter.ToSingle( raw, 8 );
			biasW = BitConverter.ToSingle( raw, 12 );
		}

		string? material = null;
		var matInstances = props.Find( "MaterialInstances" );
		if ( matInstances?.Elements != null )
		{
			foreach ( var element in matInstances.Elements )
			{
				if ( element.Kind != UePropertyKind.ObjectRef || element.ObjectRef == 0 ) continue;
				material = ResolveInlineMaterial( package, element.ObjectRef, 0 );
				if ( !string.IsNullOrEmpty( material ) ) break;
			}
		}
		if ( string.IsNullOrEmpty( material ) && component.OuterIndex > 0 && component.OuterIndex <= package.Exports.Count )
		{
			var actor = package.Exports[component.OuterIndex - 1];
			var actorMaterial = package.GetProperties( actor ).GetObjectRef( "LandscapeMaterial" );
			material = ResolveInlineMaterial( package, actorMaterial, 0 );
		}

		byte[]? visibility = null;
		var visibilityWidth = 0;
		var visibilityHeight = 0;
		var allocations = props.Find( "WeightmapLayerAllocations" )?.Elements;
		var weightTextures = props.Find( "WeightmapTextures" )?.Elements;
		if ( allocations != null && weightTextures is { Count: > 0 } )
		{
			foreach ( var allocation in allocations )
			{
				var layerInfo = allocation.Struct?.Find( "LayerInfo" );
				if ( layerInfo == null || layerInfo.ObjectRef >= 0 || -layerInfo.ObjectRef - 1 >= package.Imports.Count ) continue;
				var import = package.Imports[-layerInfo.ObjectRef - 1];
				if ( !import.ObjectName.Contains( "DataLayer", StringComparison.OrdinalIgnoreCase )
					&& !import.ObjectName.Contains( "Visibility", StringComparison.OrdinalIgnoreCase ) ) continue;
				var channel = ReadByteProperty( allocation.Struct?.Find( "WeightmapTextureChannel" ) );
				if ( channel < 0 || channel > 3 ) continue;
				var textureIndex = ReadByteProperty( allocation.Struct?.Find( "WeightmapTextureIndex" ) );
				if ( textureIndex < 0 || textureIndex >= weightTextures.Count ) textureIndex = 0;
				var textureRef = weightTextures[textureIndex].ObjectRef;
				if ( textureRef <= 0 || textureRef > package.Exports.Count ) continue;
				var textureExport = package.Exports[textureRef - 1];
				if ( !textureExport.ClassName.Equals( "Texture2D", StringComparison.OrdinalIgnoreCase ) ) continue;
				try
				{
					var weightmap = UeTexture.Parse( package, textureExport );
					if ( weightmap.Width <= 0 || weightmap.Height <= 0 || weightmap.Pixels.Length < weightmap.Width * weightmap.Height ) continue;
					visibility = new byte[weightmap.Width * weightmap.Height];
					for ( var i = 0; i < visibility.Length; i++ )
					{
						var pixel = weightmap.Pixels[i];
						visibility[i] = channel switch
						{
							0 => pixel.R,
							1 => pixel.G,
							2 => pixel.B,
							_ => pixel.A
						};
					}
					visibilityWidth = weightmap.Width;
					visibilityHeight = weightmap.Height;
				}
				catch ( Exception )
				{
					visibility = null;
				}
				break;
			}
		}

		scene.Landscapes.Add( new UeLandscapeComponent
		{
			Heightmap = heightmap,
			Transform = world,
			ComponentSizeQuads = props.GetInt( "ComponentSizeQuads", 0 ),
			SubsectionSizeQuads = props.GetInt( "SubsectionSizeQuads", 0 ),
			NumSubsections = Math.Max( 1, props.GetInt( "NumSubsections", 1 ) ),
			HeightmapOffsetX = (int)( heightmap.Width * biasZ ),
			HeightmapOffsetY = (int)( heightmap.Height * biasW ),
			MaterialPackage = material,
			Visibility = visibility,
			VisibilityWidth = visibilityWidth,
			VisibilityHeight = visibilityHeight
		} );
		scene.RenderableComponents++;
	}

	static string? ResolveInlineMaterial( Ue4Package package, int objectRef, int depth )
	{
		if ( depth > 16 || objectRef == 0 ) return null;
		if ( objectRef < 0 )
		{
			var path = package.ResolveObjectPackagePath( objectRef );
			return path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ? path : null;
		}
		if ( objectRef > package.Exports.Count ) return null;
		var export = package.Exports[objectRef - 1];
		if ( export.ClassName.Contains( "Material", StringComparison.OrdinalIgnoreCase ) )
		{
			var props = package.GetProperties( export );
			var parent = props.GetObjectRef( "Parent" );
			if ( parent != 0 ) return ResolveInlineMaterial( package, parent, depth + 1 );
		}
		return null;
	}

	static bool IsStaticMeshComponentClass( string className ) =>
		className.EndsWith( "StaticMeshComponent", StringComparison.OrdinalIgnoreCase )
		|| className.Contains( "InstancedStaticMeshComponent", StringComparison.OrdinalIgnoreCase )
		&& !className.Contains( "Skeletal", StringComparison.OrdinalIgnoreCase );

	static bool IsInstancedComponentClass( string className ) =>
		className.Contains( "InstancedStaticMeshComponent", StringComparison.OrdinalIgnoreCase );

	static string?[] ReadMaterialOverrides( Ue4Package package, UeStruct props )
	{
		if ( props.Find( "OverrideMaterials" ) is { Kind: UePropertyKind.Array, Elements: not null } arr )
		{
			var result = new string?[arr.Elements.Count];
			for ( var i = 0; i < arr.Elements.Count; i++ )
			{
				var element = arr.Elements[i];
				if ( element.Kind == UePropertyKind.ObjectRef && element.ObjectRef != 0 )
				{
					// Overrides can point at inline material instance exports whose Parent is the
					// actual material package. Resolve through the parent chain.
					var path = ResolveInlineMaterial( package, element.ObjectRef, 0 );
					result[i] = string.IsNullOrEmpty( path ) ? null : path;
				}
			}
			return result;
		}
		return [];
	}

	static bool TryReadInstanceTransforms( Ue4Package package, UeExport component, out List<UeMatrix44> result )
	{
		result = [];
		byte[] data;
		int cursor;
		try
		{
			data = package.GetExportDataWithProperties( component, out var tagEnd );
			cursor = tagEnd;
			Ue4Package.SkipObjectGuid( data, ref cursor, data.Length );
			var lodCount = Ue4Package.ReadInt( data, ref cursor );
			if ( lodCount < 0 || lodCount > 1_000_000 ) return false;
			for ( var i = 0; i < lodCount; i++ )
			{
				if ( cursor + 2 > data.Length ) return false;
				var globalStrip = data[cursor++];
				var classStrip = data[cursor++];
				if ( ( globalStrip & 2 ) == 0 )
				{
					if ( cursor + 16 > data.Length ) return false;
					cursor += 16; // MapBuildDataId
				}
				if ( ( classStrip & 1 ) == 0 )
				{
					if ( cursor >= data.Length ) return false;
					var loadVertexColors = data[cursor++];
					if ( loadVertexColors == 1 )
					{
						if ( cursor + 2 > data.Length ) return false;
						var colorGlobal = data[cursor++];
						cursor++; // class strip
						if ( cursor + 8 > data.Length ) return false;
						var stride = Ue4Package.ReadInt( data, ref cursor );
						var count = Ue4Package.ReadInt( data, ref cursor );
						if ( ( colorGlobal & 2 ) == 0 && count > 0 )
						{
							if ( cursor + 8 > data.Length ) return false;
							var elemSize = Ue4Package.ReadInt( data, ref cursor );
							var elemCount = Ue4Package.ReadInt( data, ref cursor );
							var bytes = checked( (long)elemSize * elemCount );
							if ( bytes < 0 || cursor + bytes > data.Length ) return false;
							cursor += (int)bytes;
						}
					}
				}
			}

			var hasInstanceData = Ue4Package.ReadInt( data, ref cursor ) != 0;
			if ( !hasInstanceData ) return false;
			if ( cursor + 8 > data.Length ) return false;
			var instanceElementSize = Ue4Package.ReadInt( data, ref cursor );
			var instanceCount = Ue4Package.ReadInt( data, ref cursor );
			if ( instanceElementSize != 64 || instanceCount < 0 || instanceCount > 1_000_000 ) return false;
			var bytesNeeded = checked( (long)instanceCount * 64 );
			if ( cursor + bytesNeeded > data.Length ) return false;
			for ( var i = 0; i < instanceCount; i++ )
				result.Add( ReadMatrix( data, cursor + i * 64 ) );
			return true;
		}
		catch ( InvalidDataException )
		{
			result = [];
			return false;
		}
	}

	static UeMatrix44 ReadMatrix( byte[] raw, int offset )
	{
		float F( int i ) => BitConverter.ToSingle( raw, offset + i * 4 );
		return new UeMatrix44
		{
			M00 = F( 0 ), M01 = F( 1 ), M02 = F( 2 ), M03 = F( 3 ),
			M10 = F( 4 ), M11 = F( 5 ), M12 = F( 6 ), M13 = F( 7 ),
			M20 = F( 8 ), M21 = F( 9 ), M22 = F( 10 ), M23 = F( 11 ),
			M30 = F( 12 ), M31 = F( 13 ), M32 = F( 14 ), M33 = F( 15 )
		};
	}

	static UeExport? ResolveExport( Ue4Package package, int index ) =>
		index > 0 && index <= package.Exports.Count ? package.Exports[index - 1] : null;

	static bool IsPlayerStartActor( Ue4Package package, UeExport actor, IUe4WorldContext context, Dictionary<string, bool> cache )
	{
		if ( actor.ClassName.Equals( "PlayerStart", StringComparison.OrdinalIgnoreCase ) ||
			actor.ClassName.Equals( "PlayerStartPIE", StringComparison.OrdinalIgnoreCase ) )
			return true;
		var classImport = ResolveBlueprintClassImport( package, actor.ClassIndex );
		if ( classImport == null ) return false;
		return IsPlayerStartBlueprint( classImport.PackagePath, classImport.ObjectName, context, cache, 0 );
	}

	static bool IsPlayerStartBlueprint( string packagePath, string className, IUe4WorldContext context, Dictionary<string, bool> cache, int depth )
	{
		var key = packagePath + "|" + className;
		if ( cache.TryGetValue( key, out var cached ) ) return cached;
		if ( depth > 16 )
		{
			cache[key] = false;
			return false;
		}
		var bpPackage = context.LoadPackage( packagePath );
		var classExport = bpPackage?.FindExport( className );
		if ( bpPackage == null || classExport == null )
		{
			cache[key] = false;
			return false;
		}
		var super = classExport.SuperIndex;
		var result = false;
		if ( super < 0 )
		{
			var importIndex = -super - 1;
			if ( importIndex >= 0 && importIndex < bpPackage.Imports.Count )
			{
				var import = bpPackage.Imports[importIndex];
				if ( import.ObjectName.Equals( "PlayerStart", StringComparison.OrdinalIgnoreCase )
					&& import.ClassName.Equals( "Class", StringComparison.OrdinalIgnoreCase ) )
					result = true;
				else if ( import.ClassName.Equals( "BlueprintGeneratedClass", StringComparison.OrdinalIgnoreCase )
					&& import.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) )
					result = IsPlayerStartBlueprint( import.PackagePath, import.ObjectName, context, cache, depth + 1 );
			}
		}
		else if ( super > 0 && super <= bpPackage.Exports.Count )
		{
			var superExport = bpPackage.Exports[super - 1];
			result = superExport.ObjectName.Equals( "PlayerStart", StringComparison.OrdinalIgnoreCase )
				|| IsPlayerStartBlueprint( packagePath, superExport.ObjectName, context, cache, depth + 1 );
		}
		cache[key] = result;
		return result;
	}

	static UeImport? ResolveBlueprintClassImport( Ue4Package package, int classIndex )
	{
		if ( classIndex >= 0 || classIndex < -package.Imports.Count ) return null;
		var import = package.Imports[-classIndex - 1];
		if ( !import.ClassName.Equals( "BlueprintGeneratedClass", StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( string.IsNullOrEmpty( import.PackagePath ) || !import.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return null;
		return import;
	}

	static bool IsIdentityTransform( UeMatrix44 m ) =>
		m.M00 == 1 && m.M01 == 0 && m.M02 == 0 && m.M03 == 0
		&& m.M10 == 0 && m.M11 == 1 && m.M12 == 0 && m.M13 == 0
		&& m.M20 == 0 && m.M21 == 0 && m.M22 == 1 && m.M23 == 0
		&& m.M30 == 0 && m.M31 == 0 && m.M32 == 0 && m.M33 == 1;

	static UeMatrix44 ReadLevelTransform( UeStruct props )
	{
		var prop = props.Find( "LevelTransform" );
		if ( prop == null ) return UeMatrix44.Identity;
		var translation = new UeVector3( 0, 0, 0 );
		var scale = new UeVector3( 1, 1, 1 );
		var qx = 0f; var qy = 0f; var qz = 0f; var qw = 1f;
		if ( prop.Raw is { Length: >= 40 } raw )
		{
			qx = BinaryPrimitives.ReadSingleLittleEndian( raw );
			qy = BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 4 ) );
			qz = BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 8 ) );
			qw = BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 12 ) );
			translation = new UeVector3(
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 16 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 20 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 24 ) ) );
			scale = new UeVector3(
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 28 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 32 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 36 ) ) );
		}
		else if ( prop.Struct != null )
		{
			if ( prop.Struct.Find( "Translation" ) is { } tp ) translation = tp.AsVector();
			if ( prop.Struct.Find( "Scale3D" ) is { } sp ) scale = sp.AsVector();
			if ( prop.Struct.Find( "Rotation" ) is { } rp )
			{
				if ( rp.Raw is { Length: >= 16 } rq )
				{
					qx = BinaryPrimitives.ReadSingleLittleEndian( rq );
					qy = BinaryPrimitives.ReadSingleLittleEndian( rq.AsSpan( 4 ) );
					qz = BinaryPrimitives.ReadSingleLittleEndian( rq.AsSpan( 8 ) );
					qw = BinaryPrimitives.ReadSingleLittleEndian( rq.AsSpan( 12 ) );
				}
				else if ( rp.Struct != null )
				{
					qx = rp.Struct.GetFloat( "X", 0f );
					qy = rp.Struct.GetFloat( "Y", 0f );
					qz = rp.Struct.GetFloat( "Z", 0f );
					qw = rp.Struct.GetFloat( "W", 1f );
				}
			}
		}
		if ( scale.X == 0 && scale.Y == 0 && scale.Z == 0 ) scale = new UeVector3( 1, 1, 1 );
		var len = MathF.Sqrt( qx * qx + qy * qy + qz * qz + qw * qw );
		if ( len > 1e-8f ) { qx /= len; qy /= len; qz /= len; qw /= len; }
		else { qx = qy = qz = 0; qw = 1; }
		var xx = qx * qx; var yy = qy * qy; var zz = qz * qz;
		var xy = qx * qy; var xz = qx * qz; var yz = qy * qz;
		var wx = qw * qx; var wy = qw * qy; var wz = qw * qz;
		var r00 = 1 - 2 * ( yy + zz ); var r01 = 2 * ( xy - wz ); var r02 = 2 * ( xz + wy );
		var r10 = 2 * ( xy + wz ); var r11 = 1 - 2 * ( xx + zz ); var r12 = 2 * ( yz - wx );
		var r20 = 2 * ( xz - wy ); var r21 = 2 * ( yz + wx ); var r22 = 1 - 2 * ( xx + yy );
		return new UeMatrix44
		{
			M00 = r00 * scale.X, M01 = r10 * scale.X, M02 = r20 * scale.X,
			M10 = r01 * scale.Y, M11 = r11 * scale.Y, M12 = r21 * scale.Y,
			M20 = r02 * scale.Z, M21 = r12 * scale.Z, M22 = r22 * scale.Z,
			M30 = translation.X, M31 = translation.Y, M32 = translation.Z,
			M33 = 1
		};
	}

	public static UeVector3 GetStreamingLevelTranslation( Ue4Package package, string levelPackagePath )
	{
		var worldExport = package.FindExportByClass( "World" );
		if ( worldExport == null ) return default;
		var worldData = package.GetExportDataWithProperties( worldExport, out var cursor );
		Ue4Package.SkipObjectGuid( worldData, ref cursor, worldData.Length );
		cursor += 4;
		var extraObjectsCount = Ue4Package.ReadInt( worldData, ref cursor );
		if ( extraObjectsCount < 0 || extraObjectsCount > 10_000_000 ) return default;
		cursor += extraObjectsCount * 4;
		var streamingCount = Ue4Package.ReadInt( worldData, ref cursor );
		if ( streamingCount < 0 || streamingCount > 1_000_000 ) return default;
		for ( var i = 0; i < streamingCount; i++ )
		{
			var streamingRef = Ue4Package.ReadInt( worldData, ref cursor );
			var streamingExport = ResolveExport( package, streamingRef );
			if ( streamingExport == null ) continue;
			var props = package.GetProperties( streamingExport );
			var target = ResolveStreamingLevelPackage( package, props );
			if ( !target.Equals( levelPackagePath, StringComparison.OrdinalIgnoreCase ) ) continue;
			var transform = props.Find( "LevelTransform" );
			if ( transform == null ) return default;
			var translation = transform.Struct?.Find( "Translation" );
			if ( translation != null )
			{
				if ( translation.Raw is { Length: >= 12 } raw )
					return new UeVector3(
						BinaryPrimitives.ReadSingleLittleEndian( raw ),
						BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 4 ) ),
						BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 8 ) ) );
				return translation.AsVector();
			}
			if ( transform.Raw is { Length: >= 40 } tr )
				return new UeVector3(
					BinaryPrimitives.ReadSingleLittleEndian( tr.AsSpan( 16 ) ),
					BinaryPrimitives.ReadSingleLittleEndian( tr.AsSpan( 20 ) ),
					BinaryPrimitives.ReadSingleLittleEndian( tr.AsSpan( 24 ) ) );
			return default;
		}
		return default;
	}

	static List<UeVector3[]> ReadStreamingVolumes( Ue4Package package, UeStruct streamingProps, UeMatrix44 levelTransform )
	{
		var result = new List<UeVector3[]>();
		foreach ( var reference in streamingProps.Find( "EditorStreamingVolumes" )?.Elements ?? [] )
		{
			if ( reference.ObjectRef <= 0 || reference.ObjectRef > package.Exports.Count ) continue;
			var componentRef = package.GetProperties( package.Exports[reference.ObjectRef - 1] ).GetObjectRef( "BrushComponent" );
			if ( componentRef <= 0 || componentRef > package.Exports.Count ) continue;
			var bodyRef = package.GetProperties( package.Exports[componentRef - 1] ).GetObjectRef( "BrushBodySetup" );
			if ( bodyRef <= 0 || bodyRef > package.Exports.Count ) continue;
			var shapes = UeCollision.ParseAggGeom( package.GetProperties( package.Exports[bodyRef - 1] ).Find( "AggGeom" )?.Struct );
			var world = UeMatrix44.Multiply( ComputeComponentWorld( package, componentRef, [], 0 ).ToMatrix(), levelTransform );
			foreach ( var convex in shapes.Convexes )
				result.Add( convex.Vertices.Select( v => world.TransformPosition( v ) ).ToArray() );
		}
		return result;
	}

	static string ResolveStreamingLevelPackage( Ue4Package package, UeStruct props )
	{
		var packageName = props.Find( "PackageName" )?.StringValue;
		if ( !string.IsNullOrEmpty( packageName ) && !packageName.Equals( "None", StringComparison.OrdinalIgnoreCase ) )
			return packageName;
		var worldAsset = props.Find( "WorldAsset" );
		if ( worldAsset != null && worldAsset.Raw is { Length: >= 8 } raw )
		{
			var index = BinaryPrimitives.ReadInt32LittleEndian( raw );
			var number = BinaryPrimitives.ReadInt32LittleEndian( raw.AsSpan( 4 ) );
			if ( index >= 0 && index < package.Names.Length )
			{
				var path = package.Names[index];
				if ( number > 0 ) path = $"{path}_{number - 1}";
				var slash = path.LastIndexOf( '/' );
				var dot = path.LastIndexOf( '.' );
				if ( dot > slash ) path = path[..dot];
				return path;
			}
		}
		return string.Empty;
	}
}
