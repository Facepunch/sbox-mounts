namespace Quake;

partial class MapBuilder
{
	private Mods.Hipnotic.Earthquake shaking;

	private void AddHipnoticEarthquake( BSP.Entity entity, GameObject world )
	{
		if ( !shaking.IsValid() )
		{
			var controller = new GameObject( world, true, "Earthquake" ) { NetworkMode = NetworkMode.Object };
			shaking = controller.AddComponent<Mods.Hipnotic.Earthquake>();
			shaking.Rumble = Host.AssetPath( PakDir, "sound/misc/quake.wav", "vsnd" );
			shaking.EndSound = Host.AssetPath( PakDir, "sound/misc/quakeend.wav", "vsnd" );
		}
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
		var trigger = go.AddComponent<Mods.Hipnotic.EarthquakeTrigger>();
		trigger.Controller = shaking;
		trigger.Duration = entity.GetNonZeroFloat( "dmg", 0.8f );
		RegisterInput( entity.TargetName, trigger, nameof( trigger.Activate ) );
		RegisterRemoval( entity.TargetName, trigger );
	}
}
