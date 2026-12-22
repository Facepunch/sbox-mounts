using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal sealed class TowerUniteLightTarget
{
	public int LightActorIndex;
	public int LightSourceActorIndex;
	public int EmissiveMaterialIndex = -1;
}

internal sealed class TowerUniteLightSwitch
{
	public string ActorName = string.Empty;
	public string ManagerActorName = string.Empty;
	public List<int> LightActorIndices = [];
	public List<TowerUniteLightTarget> Targets = [];
}

internal static class TowerUniteWorldPolicy
{
	// Large underground attractions that the game marks as always loaded but can only be seen from inside.
	static readonly HashSet<string> EnclosedAttractions = new( StringComparer.OrdinalIgnoreCase )
	{
		"L_RailShootingGalleryMansion",
		"L_RailShootingGalleryWildWest",
		"L_RailShootingGalleryHell",
		"L_LazerTag2020"
	};

	internal static UeLevelLoading GetLevelLoading( string levelPackage, bool initiallyLoaded, bool hasVolumes )
	{
		var stem = levelPackage[( levelPackage.LastIndexOf( '/' ) + 1 )..];
		// The top of the tower is visible from the whole plaza.
		if ( stem.Equals( "L_TowerRooftop2018", StringComparison.OrdinalIgnoreCase ) ) return UeLevelLoading.WithMap;
		if ( hasVolumes && EnclosedAttractions.Contains( stem ) ) return UeLevelLoading.InVolume;
		return initiallyLoaded ? UeLevelLoading.WithMap : hasVolumes ? UeLevelLoading.InVolume : UeLevelLoading.Skip;
	}

	/// <summary>Where a camera above sea level looks down into rooms below it.</summary>
	internal static UeSpawn? TryGetCustomSpawn( Ue4Package package, UeExport actor, UeStruct actorProps, UeMatrix44 worldTransform, out bool preferred )
	{
		preferred = false;
		if ( actor.ClassName.Contains( "SDNL_Spawn", StringComparison.OrdinalIgnoreCase ) )
			return new UeSpawn { Transform = worldTransform };
		if ( actor.ClassName.Contains( "BallRaceStart", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( actorProps.GetInt( "Level", 1 ) > 1 ) return null;
			preferred = true;
			return new UeSpawn { Transform = worldTransform };
		}
		if ( actor.ClassName.Contains( "GolfStart", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( actorProps.GetInt( "Hole", 1 ) > 1 ) return null;
			preferred = true;
			return new UeSpawn { Transform = worldTransform };
		}
		if ( actor.ClassName.Contains( "ACCEL_PlayerCar", StringComparison.OrdinalIgnoreCase ) )
		{
			preferred = true;
			return new UeSpawn { Transform = worldTransform };
		}
		return null;
	}

	internal static List<TowerUniteLightSwitch> ReadLightSwitches( Ue4Package package )
	{
		var result = new List<TowerUniteLightSwitch>();
		var managers = new Dictionary<int, List<TowerUniteLightTarget>>();
		foreach ( var actor in package.Exports )
		{
			if ( !actor.ClassName.Contains( "LightSwitch", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( actor.ObjectName.StartsWith( "Default__", StringComparison.OrdinalIgnoreCase ) ) continue;
			var props = package.GetProperties( actor );
			var managerRef = props.GetObjectRef( "TargetLightManager" );
			var managerName = managerRef > 0 && managerRef <= package.Exports.Count ? package.Exports[managerRef - 1].ObjectName : string.Empty;
			var targets = ReadManagerTargets( package, managerRef, managers );
			result.Add( new TowerUniteLightSwitch
			{
				ActorName = actor.ObjectName,
				ManagerActorName = managerName,
				LightActorIndices = targets.Where( t => t.LightActorIndex > 0 ).Select( t => t.LightActorIndex ).Distinct().ToList(),
				Targets = targets.Select( t => new TowerUniteLightTarget
				{
					LightActorIndex = t.LightActorIndex,
					LightSourceActorIndex = t.LightSourceActorIndex,
					EmissiveMaterialIndex = t.EmissiveMaterialIndex
				} ).ToList()
			} );
		}
		return result;
	}

	static List<TowerUniteLightTarget> ReadManagerTargets( Ue4Package package, int managerRef, Dictionary<int, List<TowerUniteLightTarget>> cache )
	{
		if ( managerRef <= 0 || managerRef > package.Exports.Count ) return [];
		if ( cache.TryGetValue( managerRef, out var cached ) ) return cached;
		var export = package.Exports[managerRef - 1];
		if ( !export.ClassName.Contains( "LightManager", StringComparison.OrdinalIgnoreCase ) )
			return cache[managerRef] = [];
		var targets = package.GetProperties( export ).Find( "TargetLightsToManage" );
		if ( targets?.Elements == null ) return cache[managerRef] = [];
		var list = new List<TowerUniteLightTarget>();
		foreach ( var element in targets.Elements )
		{
			var fields = element.Struct?.Properties;
			if ( fields == null ) continue;
			var target = new TowerUniteLightTarget();
			foreach ( var field in fields )
			{
				if ( field.Kind == UePropertyKind.ObjectRef && field.ObjectRef > 0 )
				{
					if ( field.Name.StartsWith( "LightSource", StringComparison.OrdinalIgnoreCase ) )
						target.LightSourceActorIndex = field.ObjectRef;
					else if ( field.Name.Equals( "Light", StringComparison.OrdinalIgnoreCase )
						|| field.Name.StartsWith( "Light_", StringComparison.OrdinalIgnoreCase ) )
						target.LightActorIndex = field.ObjectRef;
				}
				else if ( field.Kind == UePropertyKind.Int
					&& field.Name.StartsWith( "EmissiveMaterialID", StringComparison.OrdinalIgnoreCase ) )
					target.EmissiveMaterialIndex = field.IntValue;
			}
			if ( target.LightActorIndex > 0 || target.LightSourceActorIndex > 0 )
				list.Add( target );
		}
		return cache[managerRef] = list;
	}
}
