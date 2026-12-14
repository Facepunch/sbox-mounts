using System;

namespace Quake;

partial class MapBuilder
{
	private void AddRogueEarthquake( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
		{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		var quake = go.AddComponent<Mods.Rogue.Earthquake>();
		ConfigureEarthquake( quake, entity );
		quake.Duration = entity.GetFloat( "delay" );
		quake.Interval = entity.GetFloat( "wait" );
		quake.RandomTiming = (entity.SpawnFlags & 1) != 0;
		RegisterRemoval( entity.TargetName, quake );
	}

	private void AddRogueEarthquakeField( BSP.Entity entity, GameObject go )
	{
		if ( entity.TypeName == "trigger_earthquake_kill" )
		{
			go.AddComponent<Mods.Rogue.EarthquakeStop>();
			return;
		}
		go.NetworkMode = NetworkMode.Object;
		var quake = go.AddComponent<Mods.Rogue.Earthquake>();
		ConfigureEarthquake( quake, entity );
		quake.Field = go.GetComponent<BoxCollider>();
		quake.Shaking = string.IsNullOrEmpty( entity.TargetName );
		RegisterInput( entity.TargetName, quake, nameof( quake.Toggle ) );
		RegisterRemoval( entity.TargetName, quake );
	}

	private void ConfigureEarthquake( Mods.Rogue.Earthquake quake, BSP.Entity entity )
	{
		// The start map supplies three numbers for this scalar. Quake reads the first.
		var text = entity.GetString( "weapon", "" ).AsSpan().Trim();
		int end = text.IndexOfAny( ' ', '\t' );
		float.TryParse( end < 0 ? text : text[..end], System.Globalization.NumberStyles.Float,
			System.Globalization.CultureInfo.InvariantCulture, out float strength );
		quake.Intensity = strength == 0 ? 20 : strength * 0.5f;
		quake.Sound = Host.AssetPath( PakDir, "sound/equake/rumble.wav", "vsnd" );
	}
}
