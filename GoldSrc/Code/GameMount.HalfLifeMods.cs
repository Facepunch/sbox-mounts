namespace GoldSrc;

/// <summary>GoldSrc mods whose content is installed beside Half-Life's valve directory.</summary>
public abstract class HalfLifeModMount : HalfLifeMount
{
	internal override int GrenadeAmmoCapacity => 999;
	public override long AppId => 70;
	public override IReadOnlyList<string> GameDirs => [Ident, "valve"];

	protected override void Initialize( InitializeContext context )
	{
		base.Initialize( context );
		IsInstalled = FileSystem?.DirectoryExists( Ident ) == true;
	}
}

public sealed class ScientistSlaughterhouseMount : HalfLifeModMount
{
	public override string Ident => "ssh";
	public override string Title => "Scientist Slaughterhouse";

	internal override int GrenadeAmmoCapacity => 50;

	internal override Maps.MapEntity CreatePointEntity( Bsp.Entity entity )
	{
		var component = base.CreatePointEntity( entity );
		if ( component is HalfLife.PlayerEquip equip ) equip.EquipOnSoloSpawn = true;
		return component;
	}

	internal override void MountGameEntities( MountContext context, Dictionary<string, string> models )
	{
		base.MountGameEntities( context, models );
		context.Add( ResourceType.GameResource, ScientistSlaughterhouse.Flamethrower.AcidAmmoPath, new AmmoLoader( "acid", 250 ) );
	}

	internal override void MountAmmoPickups( MountContext context, Dictionary<string, string> models )
	{
		(string Name, string Model, string Pool, int Amount)[] pickups =
		[
			("ammo_9mmclip", "w_9mmclip", "9mm", 18),
			("ammo_9mmar", "w_9mmarclip", "9mm", 50),
			("ammo_9mmbox", "w_chainammo", "9mm", 200),
			("ammo_argrenades", "w_argrenade", "argrenades", 4),
			("ammo_buckshot", "w_shotbox", "buckshot", 12),
			("ammo_357", "w_357ammobox", "357", 12),
			("ammo_crossbow", "w_crossbow_clip", "bolts", 10),
			("ammo_rpgclip", "w_rpgammo", "rockets", 5),
			("ammo_gaussclip", "w_gaussammo", "uranium", 100),
			("ammo_sniperclip", "w_m40a1clip", "m40", 5),
			("ammo_egonclip", "w_isotopebox", "uranium", 250),
			("ammo_vortexclip", "w_rpgammo", "vortex_m", 5),
			("ammo_fireballclip", "w_weaponbox", "ffuel", 20),
			("ammo_acidtank", "w_weaponbox", "acid", 30),
			("ammo_laserclip", "w_9mmclip", "uranium", 20),
		];
		foreach ( var (name, model, pool, amount) in pickups )
		{
			if ( !models.TryGetValue( $"models/{model}.mdl", out var path ) ) continue;
			var loader = new GoldSrc.HalfLife.AmmoPickupLoader( pool, path, pool, amount, 0 );
			context.Add( ResourceType.PrefabFile, $"entities/items/{name}.prefab", loader );
		}
	}

	internal override bool IsLoopingSound( string path ) => path == "sound/ambience/screammachine.wav";
}
