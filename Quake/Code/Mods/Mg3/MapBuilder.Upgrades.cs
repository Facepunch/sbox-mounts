namespace Quake;

partial class MapBuilder
{
	private void AddUpgrade( BSP.Entity entity, GameObject world )
	{
		var (asset, ammo) = entity.TypeName switch
		{
			"item_upgrade_shells" => ("backpackshells", Ammo.Types[0]),
			"item_upgrade_nails" => ("backpacknails", Ammo.Types[1]),
			"item_upgrade_rockets" => ("backpacker", Ammo.Types[2]),
			"item_upgrade_cells" => ("backpackcells", Ammo.Types[3]),
			_ => ("item_h_player", null)
		};
		var pool = ammo is null ? null : GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{ammo.Pool}" );
		if ( ammo is not null && pool is null ) return;
		var path = Host.AssetPath( PakDir, $"progs/{asset}.mdl", "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		int flag = entity.GetInt( "upgrade_flag" );
		if ( flag == 0 )
		{
			int index = System.Array.IndexOf( UpgradeMaps, System.IO.Path.GetFileNameWithoutExtension( FileName ) );
			if ( index >= 0 ) flag = 1 << index;
		}
		var go = new GameObject( world, true, entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		if ( ammo is null ) go.WorldPosition += Vector3.Up * 8;
		go.AddComponent<ModelRenderer>().Model = model;
		BoxPickupPrefab.AddTrigger( go, Vector3.Up * (ammo is null ? 20 : 28) );
		var upgrade = go.AddComponent<Mods.Mg3.CapacityPickup>();
		upgrade.Flag = flag;
		upgrade.Pool = pool;
		upgrade.Sound = Host.AssetPath( PakDir, ammo is null ? "sound/player/tornoff2.wav" : "sound/weapons/lock4.wav", "vsnd" );
		Wire( entity, action => upgrade.OnPickup = action );
		RegisterRemoval( entity.TargetName, upgrade );
	}

	private static readonly string[] UpgradeMaps = ["map1", "map2", "map3", "map4", "map5", "map6", "map7", "map8",
		"secret1", "secret2", "secret3", "secret4", "secret5", "map2b", "secret6"];
}
