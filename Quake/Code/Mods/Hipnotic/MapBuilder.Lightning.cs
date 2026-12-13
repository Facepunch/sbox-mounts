using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private void AddHipnoticLightning( BSP.File file, BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
			{ WorldPosition = entity.Position, WorldRotation = entity.Rotation, NetworkMode = NetworkMode.Object };
		var trap = go.AddComponent<LightningTrap>();
		if ( entity.GetString( "target" ) is { Length: > 0 } name )
			trap.Endpoint = file.Entities.FirstOrDefault( e => e.TargetName == name ).Position;
		int flags = entity.SpawnFlags;
		trap.RandomInterval = (flags & 1) != 0;
		trap.Sound = Host.AssetPath( PakDir, (flags & 2) != 0 ? "sound/weapons/lstart.wav" : "sound/weapons/lhit.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/bolt2.mdl", "vmdl" ) is { } path ) trap.Bolt = Model.Load( path );
		float damage = entity.GetFloat( "dmg" ), duration = entity.GetFloat( "duration" ), wait = entity.GetFloat( "wait" );
		trap.Damage = damage == 0 ? 30 : damage;
		trap.Duration = duration == 0 ? 0.1f : duration;
		trap.Interval = wait == 0 ? 1 : wait;
		trap.StartOffset = entity.GetFloat( "nextthink" );
		trap.Automatic = entity.TypeName != "trap_lightning_triggered";
		trap.StartsOn = entity.TypeName == "trap_lightning" || entity.GetInt( "state" ) != 0;
		RegisterInput( entity.TargetName, trap, entity.TypeName == "trap_lightning_switched"
			? nameof( trap.Toggle ) : nameof( trap.Fire ) );
		RegisterRemoval( entity.TargetName, trap );
	}
}
