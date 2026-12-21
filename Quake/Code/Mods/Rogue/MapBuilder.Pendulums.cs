namespace Quake;

partial class MapBuilder
{
	private void AddPendulum( BSP.Entity entity, GameObject world )
	{
		if ( Host.AssetPath( PakDir, "progs/pendulum.mdl", "vmdl" ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		int flags = entity.SpawnFlags;
		bool alongX = (flags & 3) == 1;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
		{ WorldPosition = entity.Position, WorldRotation = Rotation.FromYaw( alongX ? 270 : 0 ), NetworkMode = NetworkMode.Object };
		var blade = go.AddComponent<SkinnedModelRenderer>();
		blade.Model = model;
		blade.UseAnimGraph = false;
		var field = go.AddComponent<BoxCollider>();
		field.Scale = new Vector3( 16, 48, 200 );
		field.IsTrigger = true;
		var trap = go.AddComponent<Mods.Rogue.Pendulum>();
		trap.Blade = blade;
		trap.Field = field;
		trap.AlongX = alongX;
		trap.Automatic = (flags & 8) == 0;
		trap.Delay = entity.GetFloat( "delay" );
		trap.Damage = entity.GetFloat( "currentammo" );
		trap.SwingSound = Host.AssetPath( PakDir, "sound/pendulum/swing.wav", "vsnd" );
		trap.HitSound = Host.AssetPath( PakDir, "sound/pendulum/hit.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/zom_gib.mdl", "vmdl" ) is { } debris ) trap.Debris = Model.Load( debris );
		if ( !trap.Automatic ) RegisterInput( entity.TargetName, trap, nameof( trap.Activate ) );
		RegisterRemoval( entity.TargetName, trap );
	}
}
