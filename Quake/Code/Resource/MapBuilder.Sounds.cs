using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private static readonly Dictionary<string, (string Path, float Volume)> AmbientSounds = new()
	{
		["light_fluoro"] = ("sound/ambience/fl_hum1.wav", 0.5f),
		["light_fluorospark"] = ("sound/ambience/buzz1.wav", 0.5f),
		["ambient_drone"] = ("sound/ambience/drone6.wav", 0.5f),
		["ambient_drip"] = ("sound/ambience/drip1.wav", 0.5f),
		["ambient_comp_hum"] = ("sound/ambience/comp1.wav", 1.0f),
		["ambient_flouro_buzz"] = ("sound/ambience/buzz1.wav", 1.0f),
		["ambient_light_buzz"] = ("sound/ambience/fl_hum1.wav", 0.5f),
		["ambient_suck_wind"] = ("sound/ambience/suck1.wav", 1.0f),
		["ambient_swamp1"] = ("sound/ambience/swamp1.wav", 0.5f),
		["ambient_swamp2"] = ("sound/ambience/swamp2.wav", 0.5f),
		["ambient_thunder"] = ("sound/ambience/thunder1.wav", 0.5f),
	};

	private void SpawnAmbientSound( BSP.Entity entity, string wavPath, float volume, float attenuation = 0 )
	{
		var go = new GameObject( true, entity.TypeName );
		go.WorldPosition = entity.Position;

		AddAmbientSound( go, wavPath, volume, attenuation );
	}

	private void AddAmbientSound( GameObject go, string wavPath, float volume, float attenuation = 0 )
	{
		if ( Host.SoundEvent( PakDir, wavPath, ambient: true ) is not { } soundEvent ) return;
		var component = go.AddComponent<SoundPointComponent>();
		component.SoundEvent = soundEvent;
		component.SoundOverride = volume != 1;
		component.Volume = volume;
		if ( attenuation < 0 )
		{
			component.DistanceAttenuationOverride = true;
			component.DistanceAttenuation = false;
		}
		else if ( attenuation > 0 && attenuation != 3 )
		{
			component.DistanceAttenuationOverride = component.DistanceAttenuation = true;
			component.Distance = 1000 / attenuation;
			component.Falloff = soundEvent.Falloff;
		}
		component.PlayOnStart = true;
		component.Repeat = false;
	}

	private TriggeredSound AddTriggeredSound( BSP.Entity entity, GameObject world, string noise )
	{
		if ( string.IsNullOrEmpty( noise ) ||
			Host.SoundEvent( PakDir, $"sound/{noise}", ambient: true ) is not { } sample ) return null;

		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
			{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		var sound = go.AddComponent<TriggeredSound>();
		sound.Sample = sample;
		RegisterInput( entity.TargetName, sound, nameof( sound.Activate ) );
		RegisterRemoval( entity.TargetName, sound );
		return sound;
	}

	private SoundEvent BuildSoundEvent( string wavPath ) => Host.SoundEvent( PakDir, wavPath );
}
