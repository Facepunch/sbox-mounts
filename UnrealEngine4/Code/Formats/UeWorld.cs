using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine4.Formats;

public interface IUe4WorldContext
{
	Ue4Package? LoadPackage( string packagePath );
}

public sealed class UeMeshInstance
{
	public string MeshPackage = string.Empty;
	public string ActorClass = string.Empty;
	public string?[] MaterialOverrides = [];
	public UeMatrix44 Transform = UeMatrix44.Identity;
	public bool Collidable = true;
	public bool ActorHidden;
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
	public string?[] MaterialOverrides = [];
	public UeMatrix44 Transform = UeMatrix44.Identity;
}

public sealed class UeWorldScene
{
	public List<UeMeshInstance> Meshes = [];
	public List<UeSplineMesh> Splines = [];
	public List<UeLandscapeComponent> Landscapes = [];
	public List<UeLight> Lights = [];
	public List<UeSpawn> Spawns = [];
	public List<UeDecalInstance> Decals = [];
	public List<UeSkeletalMeshInstance> SkeletalMeshes = [];
	public HashSet<string> LoadedPackages = new( StringComparer.OrdinalIgnoreCase );
	public int RenderableComponents;
	public int SkippedComponents;
	public Dictionary<string, int> SkipReasons = new( StringComparer.OrdinalIgnoreCase );
}

public static class UeWorld
{
	public static UeWorldScene Parse( Ue4Package rootPackage, IUe4WorldContext context )
	{
		var scene = new UeWorldScene();
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		ParseMapPackage( rootPackage, context, scene, visited, 0 );
		return scene;
	}

	static void ParseMapPackage( Ue4Package package, IUe4WorldContext context, UeWorldScene scene, HashSet<string> visited, int depth )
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
			ExtractLevel( package, levelExport, context, scene, visited, depth );

		foreach ( var streamingRef in streamingRefs )
		{
			if ( streamingRef <= 0 || streamingRef > package.Exports.Count ) continue;
			var streamingExport = package.Exports[streamingRef - 1];
			var streamingProps = package.GetProperties( streamingExport );
			var alwaysLoaded = streamingExport.ClassName.Contains( "AlwaysLoaded", StringComparison.OrdinalIgnoreCase );
			var shouldLoad = streamingProps.GetBool( "bShouldBeLoaded", false ) || streamingProps.GetBool( "bShouldBeVisible", false );
			if ( !alwaysLoaded && !shouldLoad ) continue;

			var targetPackage = ResolveStreamingLevelPackage( package, streamingProps );
			if ( string.IsNullOrEmpty( targetPackage ) ) continue;
			var stem = targetPackage[( targetPackage.LastIndexOf( '/' ) + 1 )..];
			if ( stem.EndsWith( "_BuiltData", StringComparison.OrdinalIgnoreCase ) || stem.EndsWith( "_HLOD", StringComparison.OrdinalIgnoreCase ) ) continue;
			var levelPackage = context.LoadPackage( targetPackage );
			if ( levelPackage != null ) ParseMapPackage( levelPackage, context, scene, visited, depth + 1 );
		}
	}

	static void ExtractLevel( Ue4Package package, UeExport levelExport, IUe4WorldContext context, UeWorldScene scene, HashSet<string> visited, int depth )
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

		var transformCache = new Dictionary<int, UeMatrix44>();
		var blueprintCache = new Dictionary<string, BlueprintDefaults?>( StringComparer.OrdinalIgnoreCase );
		var templateCache = new Dictionary<string, (UeExport Export, Ue4Package Package)?>( StringComparer.OrdinalIgnoreCase );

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

			var rootWorld = ComputeComponentWorld( package, rootRef, transformCache, 0, componentDefaults: componentDefaults );
			if ( componentDefaults.TryGetValue( rootRef, out var rootDefaults ) )
				rootWorld = ComputeComponentWorld( package, rootRef, new Dictionary<int, UeMatrix44>(), 0, defaultsProps: rootDefaults.Package.GetProperties( rootDefaults.Export ), componentDefaults: componentDefaults );

			if ( components != null )
			{
				foreach ( var comp in components )
				{
					componentDefaults.TryGetValue( comp.Index, out var defaults );
					UeExport? defComp = defaults.Export;
					Ue4Package? defPkg = defaults.Package;
					ProcessComponent( package, comp, rootWorld, transformCache, scene, 0, defComp, defPkg, componentDefaults, actor.ClassName, actorHidden );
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
					ProcessComponent( bp.Package, defComp, rootWorld, new Dictionary<int, UeMatrix44>(), scene, cdoRootRef, templateComp, templatePkg, null, actor.ClassName, actorHidden );
				}
			}

			if ( actor.ClassName.Equals( "PlayerStart", StringComparison.OrdinalIgnoreCase ) ||
				actor.ClassName.Equals( "PlayerStartPIE", StringComparison.OrdinalIgnoreCase ) )
			{
				scene.Spawns.Add( new UeSpawn { Transform = rootWorld } );
			}
		}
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

	static void ProcessComponent( Ue4Package package, UeExport component, UeMatrix44 actorRootWorld, Dictionary<int, UeMatrix44> cache, UeWorldScene scene,
		int cdoRootRef = 0, UeExport? defaultsComponent = null, Ue4Package? defaultsPackage = null,
		Dictionary<int, (Ue4Package Package, UeExport Export)>? componentDefaults = null, string actorClass = "", bool actorHidden = false )
	{
		var props = package.GetProperties( component );
		var defaultsProps = defaultsComponent != null && defaultsPackage != null ? defaultsPackage.GetProperties( defaultsComponent ) : null;
		var ownHidden = props.Find( "bHiddenInGame" );
		if ( ownHidden != null && ownHidden.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "hiddenOwn" ); return; }
		var inheritedHidden = defaultsProps?.Find( "bHiddenInGame" );
		if ( ownHidden == null && inheritedHidden != null && inheritedHidden.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "hiddenInherited" ); return; }
		var visible = props.Find( "bVisible" ) ?? defaultsProps?.Find( "bVisible" );
		if ( visible != null && !visible.BoolValue ) { scene.SkippedComponents++; AddSkip( scene, "notVisible" ); return; }
		if ( actorHidden && !IsStaticMeshComponentClass( component.ClassName ) ) { scene.SkippedComponents++; AddSkip( scene, "actorHidden" ); return; }

		var world = ComputeComponentWorld( package, component.Index, cache, 0, actorRootWorld, cdoRootRef, defaultsProps, componentDefaults );
		if ( IsSplineMeshComponent( component.ClassName ) )
		{
			ProcessSplineMesh( package, component, props, defaultsComponent, defaultsPackage, world, scene );
			return;
		}
		if ( IsLandscapeComponent( component.ClassName ) )
		{
			ProcessLandscape( package, component, props, world, scene );
			return;
		}
		if ( component.ClassName.Contains( "DecalComponent", StringComparison.OrdinalIgnoreCase ) )
		{
			ProcessDecal( package, component, props, defaultsProps, defaultsPackage, world, scene );
			return;
		}
		if ( component.ClassName.Contains( "SkeletalMeshComponent", StringComparison.OrdinalIgnoreCase ) )
		{
			ProcessSkeletalMesh( package, component, props, defaultsProps, defaultsPackage, world, scene );
			return;
		}
		if ( IsStaticMeshComponentClass( component.ClassName ) )
		{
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
					scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, MaterialOverrides = overrides, Transform = world, Collidable = collidable, ActorHidden = actorHidden } );
				}
				else
				{
					foreach ( var local in instances )
						scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, MaterialOverrides = overrides, Transform = UeMatrix44.Multiply( local, world ), Collidable = collidable, ActorHidden = actorHidden } );
				}
			}
			else
			{
				scene.Meshes.Add( new UeMeshInstance { MeshPackage = meshPackage, ActorClass = actorClass, MaterialOverrides = overrides, Transform = world, Collidable = collidable, ActorHidden = actorHidden } );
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
			Transform = world,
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

	static UeMatrix44 ComputeComponentWorld( Ue4Package package, int componentRef, Dictionary<int, UeMatrix44> cache, int depth,
		UeMatrix44 actorRootWorld = default, int cdoRootRef = 0, UeStruct? defaultsProps = null,
		Dictionary<int, (Ue4Package Package, UeExport Export)>? componentDefaults = null )
	{
		if ( depth > 32 ) return UeMatrix44.Identity;
		if ( componentRef <= 0 || componentRef > package.Exports.Count )
			return actorRootWorld.Equals( default ) ? UeMatrix44.Identity : actorRootWorld;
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
		var rot = rotProp is { } rp ? rp.AsRotator() : default;
		var scale = scaleProp is { } sp ? sp.AsVector() : new UeVector3( 1, 1, 1 );
		if ( scale.X == 0 && scale.Y == 0 && scale.Z == 0 ) scale = new UeVector3( 1, 1, 1 );
		var local = UeMatrix44.FromTransform( loc, rot, scale );
		var attachProp = props.Find( "AttachParent" );
		var attach = attachProp?.ObjectRef ?? 0;
		var inheritedAttach = attachProp == null && defaultsProps != null && defaultsProps.GetObjectRef( "AttachParent" ) != 0;
		UeMatrix44 world;
		if ( attach != 0 )
		{
			UeMatrix44 parent;
			if ( cdoRootRef > 0 && attach == cdoRootRef ) parent = actorRootWorld;
			else if ( attach > 0 && attach <= package.Exports.Count )
				parent = ComputeComponentWorld( package, attach, cache, depth + 1, actorRootWorld, cdoRootRef,
					componentDefaults != null && componentDefaults.TryGetValue( attach, out var parentDefaults ) ? parentDefaults.Package.GetProperties( parentDefaults.Export ) : null,
					componentDefaults );
			else if ( attach < 0 )
				parent = actorRootWorld.Equals( default ) ? UeMatrix44.Identity : actorRootWorld;
			else parent = UeMatrix44.Identity;
			world = UeMatrix44.Multiply( local, parent );
		}
		else if ( inheritedAttach )
		{
			world = actorRootWorld.Equals( default ) ? local : UeMatrix44.Multiply( local, actorRootWorld );
		}
		else
		{
			world = local;
			if ( !actorRootWorld.Equals( default ) && cdoRootRef > 0 )
				world = UeMatrix44.Multiply( local, actorRootWorld );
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

	static void ProcessSkeletalMesh( Ue4Package package, UeExport component, UeStruct props, UeStruct? defaultsProps, Ue4Package? defaultsPackage, UeMatrix44 world, UeWorldScene scene )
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
		scene.SkeletalMeshes.Add( new UeSkeletalMeshInstance { MeshPackage = meshPackage, MaterialOverrides = overrides, Transform = world } );
		scene.RenderableComponents++;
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
					var path = package.ResolveObjectPackagePath( element.ObjectRef );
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

	static UeImport? ResolveBlueprintClassImport( Ue4Package package, int classIndex )
	{
		if ( classIndex >= 0 || classIndex < -package.Imports.Count ) return null;
		var import = package.Imports[-classIndex - 1];
		if ( !import.ClassName.Equals( "BlueprintGeneratedClass", StringComparison.OrdinalIgnoreCase ) ) return null;
		if ( string.IsNullOrEmpty( import.PackagePath ) || !import.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return null;
		return import;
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
