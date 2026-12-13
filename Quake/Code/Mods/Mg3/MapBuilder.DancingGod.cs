using Sandbox.Animation;

namespace Quake;

partial class MapBuilder
{
	private void AddDancingGod( BSP.File file, BSP.Entity entity, GameObject world )
	{
		var path = Host.AssetPath( PakDir, "progs/oldone.mdl", "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "npc", "quake_dancing_god", "quake_oldone_family" );
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		bool small = (entity.SpawnFlags & 128) != 0;
		hull.Center = small ? new Vector3( 1, 1, -12 ) : Vector3.Up * 116;
		hull.Scale = small ? new Vector3( 0.1f, 0.1f, 24 ) : new Vector3( 256, 256, 280 );
		var boss = go.AddComponent<Mods.Mg3.DancingGod>();
		boss.Body = go.AddComponent<SkinnedModelRenderer>();
		boss.Body.Model = model;
		boss.Body.UseAnimGraph = true;
		boss.Body.Animation.Graph = boss.Idle = Graph.Load( $"{path}/0-45.loop.ag" );
		boss.Thrash = Graph.Load( $"{path}/46-65.frames.ag" );
		if ( Host.AssetPath( PakDir, "progs/diamond.mdl", "vmdl" ) is { } diamond ) boss.Diamond = Model.Load( diamond );
		if ( Host.AssetPath( PakDir, "progs/teleporter_eye.mdl", "vmdl" ) is { } eye ) boss.Eye = Model.Load( eye );
		if ( Host.AssetPath( PakDir, "progs/rogue/sphere.mdl", "vmdl" ) is { } sphere ) boss.Sphere = Model.Load( sphere );
		if ( Host.AssetPath( PakDir, "progs/rogue/plasma.mdl", "vmdl" ) is { } plasma ) boss.Plasma = Model.Load( plasma );
		if ( Host.AssetPath( PakDir, "maps/bmodel/b_splash.bsp", "vmdl" ) is { } puddle ) boss.Puddle = Model.Load( puddle );
		if ( Host.AssetPath( PakDir, "progs/bolt.mdl", "vmdl" ) is { } spark ) boss.Spark = Model.Load( spark );
		boss.EyePulse = Host.AssetPath( PakDir, "sound/misc/power.wav", "vsnd" );
		boss.LobSound = Host.AssetPath( PakDir, "sound/weapons/grenade.wav", "vsnd" );
		boss.TeleportColors = TeleportColors();
		boss.EyeDeathColors = PaletteBurst.Colors( Host.GetPalette( PakDir ), 244, 3 );
		boss.ShotSound = Host.AssetPath( PakDir, "sound/weapons/spike2.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/bolt3.mdl", "vmdl" ) is { } bolt ) boss.Bolt = Model.Load( bolt );
		boss.SweepStart = Host.AssetPath( PakDir, "sound/weapons/lstart.wav", "vsnd" );
		boss.SweepHit = Host.AssetPath( PakDir, "sound/weapons/lhit.wav", "vsnd" );
		boss.PainSound = Host.AssetPath( PakDir, "sound/orb/orb_pain.wav", "vsnd" );
		boss.DeathSound = Host.AssetPath( PakDir, "sound/boss2/death.wav", "vsnd" );
		boss.ZombieSpawns = file.Entities.Where( x => x.TypeName == "info_szombie_spawn" ).Select( x => x.Position - Vector3.Up * 24 ).ToArray();
		boss.ZombiePrefab = MonsterPath( "monster_zombie" );
		boss.Level = transition;
		boss.StartMap = Host.AssetPath( PakDir, "maps/start.bsp", "scene" );
		boss.Ending = CampaignText( "map_dopa_endtext_final" );
		if ( transition.IsValid() )
		{
			transition.TotalMonsters++;
			transition.FinaleArt = Host.AssetPath( PakDir, "gfx/finale.lmp", "vtex" );
		}
		Wire( entity.GetString( "wave1" ), null, 0, x => boss.Wave1 = x );
		Wire( entity.GetString( "wave2" ), null, 0, x => boss.Wave2 = x );
		RegisterInput( entity.TargetName, boss, nameof( boss.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, boss );
	}
}
