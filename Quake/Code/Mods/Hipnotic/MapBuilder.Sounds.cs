using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private void AddHipnoticSound( BSP.Entity entity, GameObject world )
	{
		bool thunder = entity.TypeName == "random_thunder_triggered";
		var noise = thunder ? "ambience/thunder1.wav" : entity.GetString( "noise" );
		var sound = AddTriggeredSound( entity, world, noise );
		if ( !sound.IsValid() ) return;
		sound.Volume = entity.GetNonZeroFloat( "volume", 1 );
		var speed = entity.GetFloat( "speed" );
		sound.Attenuation = speed == -1 ? 0 : speed == 0 ? 1 : speed;
		sound.Toggle = (entity.SpawnFlags & 1) != 0;
		sound.Replace = thunder || sound.Toggle || entity.GetInt( "impulse" ) != 0;
	}
}
