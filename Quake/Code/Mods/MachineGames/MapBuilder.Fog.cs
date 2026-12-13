using System;
using Sandbox.Rendering;
using FogTransition = Quake.Mods.MachineGames.FogTransition;
using FogZone = Quake.Mods.MachineGames.FogZone;

namespace Quake;

partial class MapBuilder
{
	private void AddMapFog( GameObject world, BSP.File file )
	{
		var profiles = new Dictionary<string, Vector4>( StringComparer.Ordinal );
		foreach ( var entity in file.Entities )
		{
			if ( entity.TypeName != "info_fog" || string.IsNullOrEmpty( entity.TargetName ) ) continue;
			float density = entity.GetFloat( "fog_density" );
			var color = entity.GetVector( "fog_color" );
			if ( color.x > 1 || color.y > 1 || color.z > 1 ) color /= 255;
			if ( float.IsFinite( density ) && density >= 0 )
				profiles.TryAdd( entity.TargetName, new Vector4( density == 0 ? 0.05f : density, color.x, color.y, color.z ) );
		}

		var map = file.Entities[0];
		var initial = map.GetVector4( "_fog" );
		if ( map.GetString( "fog_info_entity" ) is { } name && profiles.TryGetValue( name, out var profile ) ) initial = profile;
		List<FogZone> zones = [];
		foreach ( var entity in file.Entities )
		{
			if ( entity.TypeName is not ("trigger_fog" or "trigger_fog_transition") ) continue;
			int flags = entity.SpawnFlags;
			string model = entity.GetString( "model" );
			int axis = entity.GetInt( "style" );
			if ( model is not { Length: > 1 } || model[0] != '*'
				|| !int.TryParse( model.AsSpan( 1 ), out int index ) || index <= 0 || index >= file.Models.Length ) continue;
			var brush = file.Models[index];
			var bounds = new BBox( entity.Position + brush.Mins, entity.Position + brush.Maxs );
			Vector4 from = default, to;
			float duration = 0;
			if ( entity.TypeName == "trigger_fog" )
			{
				if ( !profiles.TryGetValue( entity.GetString( "fog_info_entity", "" ), out to ) ) continue;
				float delay = entity.GetFloat( "delay" );
				duration = delay > 0 ? delay : 0.5f;
			}
			else
			{
				if ( axis is < 0 or > 2 || bounds.Size[axis] <= 0 ) continue;
				from = profiles.GetValueOrDefault( entity.GetString( "fog_info_entity", "" ) );
				to = profiles.GetValueOrDefault( entity.GetString( "target", "" ) );
			}
			var zone = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<FogZone>();
			zone.Bounds = bounds;
			zone.Axis = axis;
			zone.From = from;
			zone.To = to;
			zone.Duration = duration;
			zone.TouchEnabled = duration == 0 || (flags & 1) == 0;
			if ( duration > 0 && !string.IsNullOrEmpty( entity.TargetName ) )
			{
				zone.GameObject.NetworkMode = NetworkMode.Object;
				RegisterInput( entity.TargetName, zone, nameof( zone.Activate ), passUser: true );
			}
			zones.Add( zone );
			RegisterRemoval( entity.TargetName, zone );
		}
		if ( initial.x <= 0 && zones.Count == 0 ) return;
		var fog = world.AddComponent<Fog>();
		fog.Mode = FogMode.Exponential;
		fog.DistanceMetric = FogDistanceMetric.ViewDepth;
		fog.StartDistance = 0;
		fog.ColorSource = FogColorSource.Constant;
		fog.SkyAffect = map.GetFloat( "_skyfog", 0.5f ).Clamp( 0, 1 );
		fog.SunLightingEnabled = false;
		FogTransition.Apply( fog, initial );
		if ( zones.Count == 0 ) return;
		var transition = world.AddComponent<FogTransition>();
		transition.Fog = fog;
		transition.Initial = initial;
		transition.Zones = zones.ToArray();
	}
}
