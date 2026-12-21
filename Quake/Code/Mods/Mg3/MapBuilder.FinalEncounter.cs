namespace Quake;

partial class MapBuilder
{
	private void AddFinalEncounter( BSP.File file, BSP.Entity entity, Chthon boss, GameObject world )
	{
		var encounter = boss.GameObject.AddComponent<Mods.Mg3.FinalEncounter>();
		encounter.Boss = boss;
		encounter.StartMap = Host.AssetPath( PakDir, "maps/start.bsp", "scene" );
		encounter.NewGameMap = Host.AssetPath( PakDir, "maps/map1.bsp", "scene" );
		encounter.RematchMap = Host.AssetPath( PakDir, "maps/boss2.bsp", "scene" );
		encounter.Ending = CampaignText( "mg3_qc_boss_finale" );
		if ( transition.IsValid() ) transition.FinaleArt = Host.AssetPath( PakDir, "gfx/finale.lmp", "vtex" );
		var warp = new GameObject( world, true, "Arena arrival" ).AddComponent<Mods.Mg3.ArenaTeleport>();
		warp.Spots = file.Entities.Where( spot => spot.TypeName == "info_boss_teleport_first" ).Select( spot => spot.Transform ).ToArray();
		warp.Colors = TeleportColors();
		encounter.FirstArena = warp;
		Wire( entity.GetString( "wave1" ), null, 0, action => encounter.Wave1 = action );
		Wire( entity.GetString( "wave2" ), null, 0, action => encounter.Wave2 = action );
		Wire( entity.GetString( "wave3" ), null, 0, action => encounter.Wave3 = action );
		Wire( entity.GetString( "tele_target" ), null, 0, action => encounter.ChangeArena = action );
	}
}
