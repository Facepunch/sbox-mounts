namespace Quake;

partial class MapBuilder
{
	private void AddTeslaCoil( BSP.Entity entity, GameObject world )
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		var coil = go.AddComponent<Mods.Hipnotic.TeslaCoil>();
		coil.Triggered = entity.TypeName == "trap_gods_wrath";
		coil.StartsOn = entity.GetInt( "state" ) != 0;
		coil.Monsters = (entity.SpawnFlags & 1) != 0;
		coil.Radius = entity.GetNonZeroFloat( "distance", 600 );
		coil.Damage = entity.GetNonZeroFloat( "dmg", 2 + 5 * (int)skill );
		coil.Duration = entity.GetNonZeroFloat( "duration", -1 );
		coil.Wait = coil.Triggered ? 0 : entity.GetNonZeroFloat( "wait", 2 );
		coil.SearchTime = entity.GetNonZeroFloat( "delay", coil.Triggered ? 5 : -1 );
		coil.Limit = entity.GetInt( "count" );
		coil.ChargeSound = Host.AssetPath( PakDir, "sound/misc/tesla.wav", "vsnd" );
		coil.FireSound = Host.AssetPath( PakDir, "sound/hipweap/mjolhit.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/bolt2.mdl", "vmdl" ) is { } bolt ) coil.Bolt = Model.Load( bolt );
		RegisterInput( entity.TargetName, coil, nameof( coil.Activate ), passUser: coil.Triggered );
		RegisterRemoval( entity.TargetName, coil );
	}
}
