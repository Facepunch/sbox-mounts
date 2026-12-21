using System;
using Door = Sandbox.Mapping.Door;

namespace Quake;

partial class MapBuilder
{
	private readonly Dictionary<string, GameObject> destinations = new( StringComparer.Ordinal );
	private readonly List<(Teleporter Portal, string Target)> portals = [];
	private string[] teleportSounds;
	private Color32[] teleportColors;
	private Transform[] arenaDestinations;
	private Transform[] ArenaDestinations( BSP.File file ) => arenaDestinations ??= file.Entities
		.Where( e => e.TypeName == "info_overlord_destination" )
		.Select( e => new Transform( e.Position + Vector3.Up * 3, e.Rotation ) ).ToArray();

	private string[] TeleportSounds() => teleportSounds ??= Enumerable.Range( 1, 5 )
		.Select( n => Host.AssetPath( PakDir, $"sound/misc/r_tele{n}.wav", "vsnd" ) ).Where( path => path is not null ).ToArray();

	private Color32[] TeleportColors() => teleportColors ??= Host.GetPalette( PakDir ) is { Length: >= 45 } palette
		? Enumerable.Range( 7, 8 ).Select( i => new Color32( palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2] ) ).ToArray() : [];

	private readonly HashSet<int> lightSwitches = [];

	private GameObject finaleView, teleportTrain;
	private readonly List<Door> electrodes = [];
	private Chthon lavaBoss, finalBoss;
	private MapSecrets secrets;
	private LevelTransition transition;
	private RuneProgress runes;
	private Mods.MachineGames.CoopSpawns coopSpawns;
	private Mods.MachineGames.Horde horde;
	private Mods.Copper.CampaignDifficulty copperDifficulty;
	private readonly string programDirectory = Host.ProgramDirectory( PakDir );
	private bool stockProgram => programDirectory is "id1" or "rerelease/id1";

	private void SpawnEntities( Quake.BSP.File file, GameObject world )
	{
		if ( copperCampaign )
		{
			FindCopperLockTargets( file );
			copperDifficulty = campaign.AddComponent<Mods.Copper.CampaignDifficulty>();
			copperDifficulty.Current = skill;
			var keys = campaign.AddComponent<Mods.Copper.CampaignKeys>();
			keys.Cooperative = mode == MatchMode.Cooperative;
			keys.Deathmatch = deathmatch;
			var theme = KeyStyle.FromWorld( file.Entities[0].GetInt( "worldtype" ) );
			keys.Sound = Host.AssetPath( PakDir, $"sound/misc/{theme.Sound}.wav", "vsnd" );
			copperDifficulty.Keys = keys;
			copperDifficulty.Liquids = world.GetComponent<LiquidMap>();
		}
		if ( arcaneDimensions )
		{
			foreach ( var entity in file.Entities.Where( e => e.TypeName == "trigger_entitystate_reset" ) )
			{
				if ( entity.GetString( "target" ) is { } first ) resetNames.Add( first );
				if ( entity.GetString( "target2" ) is { } second ) resetNames.Add( second );
			}
		}
		var messages = campaign.AddComponent<CenterMessage>();
		messages.Charset = Host.HudPicture( PakDir, "conchars" );
		runes = campaign.AddComponent<RuneProgress>();
		runes.CopperFlags = copperCampaign;
		if ( deathmatch || file.Entities.Any( e => e.TypeName == "info_player_start" ) )
		{
			var loadout = campaign.AddComponent<CampaignLoadout>();
			loadout.CopperDifficulty = copperDifficulty;
			if ( (machineCampaign || mg3Campaign) && file.Entities.Any( e => e.TypeName == "trigger_activate_coop_spawns" ) )
			{
				coopSpawns = world.AddComponent<Mods.MachineGames.CoopSpawns>();
				coopSpawns.Loadout = loadout;
				loadout.CoopSpawns = coopSpawns;
			}
			if ( mode is MatchMode.CaptureTheFlag or MatchMode.OneFlag )
			{
				flags = campaign.AddComponent<FlagMatch>();
				loadout.FlagMatch = flags;
			}
			loadout.UsesStockArsenal = stockProgram;
			loadout.Mode = mode;
			if ( stockProgram )
			{
				loadout.Backpack = Host.PrefabPath( PakDir, GruntPrefab.BackpackModel, PlayerBackpackPrefab.Item );
				loadout.Rerelease = programDirectory == "rerelease/id1";
				loadout.NightmareHealth = loadout.Rerelease && !deathmatch && skill == Skill.Nightmare;
			}
			loadout.UsesCapacityUpgrades = mg3Campaign;
			loadout.Weapons = Gun.Types.Select( gun => Host.WeaponPath( PakDir, gun ) ).ToArray();
			loadout.AmmoPools = Ammo.All.Select( ammo => $"mount://{Host.Ident}/{ammo.Pool}" )
				.Where( path => Host.GetByPath( path ) is AmmoPool ).Select( path => GameResource.Load<BaseAmmoResource>( path ) ).ToArray();
		}
		if ( file.Entities.Any( e => e.TypeName == "trigger_secret" ) )
			secrets = campaign.AddComponent<MapSecrets>();
		if ( deathmatch || file.Entities.Any( e => e.TypeName is "trigger_changelevel" or "hub_trigger_changelevel" or "monster_oldone" or "monster_oldone_new" || (copperCampaign && e.TypeName == "target_changelevel") ) )
		{
			transition = campaign.AddComponent<LevelTransition>();
			transition.Charset = messages.Charset;
			transition.CompletionArt = Host.AssetPath( PakDir, deathmatch ? "gfx/ranking.lmp" : "gfx/complete.lmp", "vtex" );
			if ( !deathmatch ) SetEpisodeEnding( transition, file );
			transition.Mode = mode;
			transition.CopperDamageTraces = copperCampaign;
			if ( flags.IsValid() ) flags.Score = transition;
			if ( Host.MusicPath( PakDir, 3 ) is { } track )
				campaign.GetOrAddComponent<MapMusic>().IntermissionTrack = track;
			transition.Skill = skill;
			transition.Secrets = secrets;
			transition.Runes = runes;
		}
		if ( copperCampaign )
			AddCopperPathCorners( file, world );
		foreach ( var corner in file.Entities )
			if ( (corner.TypeName is "path_corner" or "dragon_corner" or "path_rotate") && !string.IsNullOrEmpty( corner.TargetName ) )
				corners.TryAdd( corner.TargetName, corner );

		foreach ( var entity in file.Entities )
			SpawnEntity( file, entity, world );

		foreach ( var (portal, target) in portals )
			portal.Destination = destinations.GetValueOrDefault( target );

		if ( _doors.Count > 0 ) LinkDoors( _doors, file.Entities[0].GetInt( "worldtype" ) );
		foreach ( var wire in wiring ) wire();
		wiring.Clear();
	}

	private void SpawnEntity( Quake.BSP.File file, BSP.Entity entity, GameObject world )
	{
		if ( entity.TypeName is { } entityClass && Ammo.ByClass.TryGetValue( entityClass, out var ammo ) )
		{
			var large = (entity.SpawnFlags & 1) != 0;
			if ( copperCampaign && AddCopperAmmo( world, entity, ammo, large ) ) return;
			SpawnAmmo( entity, ammo, large );
			return;
		}

		if ( entity.TypeName is "light" or "light_fluoro" && !string.IsNullOrEmpty( entity.TargetName ) )
		{
			int style = entity.GetInt( "style" );
			if ( style is >= 32 and < 64 && lightSwitches.Add( style ) )
			{
				var go = new GameObject( world, true, entity.TargetName ) { NetworkMode = NetworkMode.Object };
				var light = go.AddComponent<SwitchableLight>();
				light.Style = style;
				light.StartsOff = (entity.SpawnFlags & 1) != 0;
				RegisterInput( entity.TargetName, light, nameof( light.Toggle ) );
				if ( arcaneDimensions ) RegisterStateTarget( entity.TargetName, light );
			}
		}

		if ( copperCampaign && TrySpawnCopperEntity( entity, world ) ) return;

		switch ( entity.TypeName == "monster_ogre_marksman" ? "monster_ogre" : entity.TypeName )
		{
			case "trigger_entitystate_on" or "trigger_entitystate_off" or "trigger_entitystate_aframe" or "trigger_entitystate_reset":
				AddStateRelay( world, entity );
				return;
			case "dynamiclight":
				AddDynamicLight( file, entity, world );
				return;
			case "trigger_explode":
				AddArcaneExplosion( world, entity );
				return;
			case "ambient_custom_sound":
				AddCustomSound( entity, world );
				return;
			case "ambient_custom_loop":
				if ( entity.GetString( "noise" ) is { Length: > 0 } loop )
				{
					float volume = entity.GetFloat( "volume" );
					float attenuation = entity.GetFloat( "speed" );
					SpawnAmbientSound( entity, $"sound/{loop}", volume is > 0 and <= 1 ? volume : 1, attenuation == 0 ? 1 : attenuation );
				}
				return;
			case "ambient_generic":
				if ( entity.GetString( "noise" ) is { Length: > 0 } noise )
				{
					SpawnAmbientSound( entity, $"sound/{noise}", entity.GetNonZeroFloat( "volume", 0.5f ), entity.GetFloat( "delay" ) );
				}
				return;
			case "horde_manager":
				var manager = new GameObject( world, true, "horde_manager" ) { NetworkMode = NetworkMode.Object }.AddComponent<Mods.MachineGames.Horde>();
				horde = manager;
				manager.Display = campaign.GetComponent<CenterMessage>();
				manager.Fight = CampaignText( "qc_horde_fight" );
				manager.BossWave = CampaignText( "qc_horde_boss_wave" );
				manager.Cue = Host.AssetPath( PakDir, "sound/misc/talk.wav", "vsnd" );
				manager.KeyStarts = file.Entities.Where( x => x.TypeName == "info_horde_key" )
					.Select( x => new Mods.MachineGames.Horde.KeyStart( x.Position, x.SpawnFlags ) ).ToArray();
				var keyStyle = KeyStyle.FromWorld( file.Entities[0].GetInt( "worldtype" ) );
				if ( Host.AssetPath( PakDir, keyStyle.Model( true ), "vmdl" ) is { } silverPath ) manager.SilverModel = Model.Load( silverPath );
				if ( Host.AssetPath( PakDir, keyStyle.Model( false ), "vmdl" ) is { } goldPath ) manager.GoldModel = Model.Load( goldPath );
				manager.KeySound = BuildSoundEvent( $"sound/misc/{keyStyle.Sound}.wav" );
				manager.Level = transition;
				manager.ItemStarts = file.Entities.Where( x => x.TypeName == "info_horde_item" )
					.Select( x => x.Position ).ToArray();
				var rewardHealth = HealthBox.FromFlags( 0 );
				manager.HealthBoxPath = Host.PrefabPath( PakDir, rewardHealth.Model, rewardHealth.Prefab );
				manager.ArmorPath = Host.PrefabPath( PakDir, ArmorGrades.Model, Armor.Tier.Green.Item() );
				manager.SpawnColors = TeleportColors();
				manager.OnMonsterKilled = new Doo { Body = [Invoke( manager, nameof( manager.CheckWave ) )] };
				RegisterInput( "horde_manager", manager, nameof( manager.CheckWave ) );
				manager.Monsters = new[] { "army", "dog", "enforcer", "ogre", "knight", "hell_knight", "zombie", "wizard", "shambler", "demon1", "shalrath" }
					.ToDictionary( name => name, name => MonsterPath( "monster_" + name ) );
				Wire( entity.GetString( "target" ) ?? "horde_event", null, 0, action => manager.OnWave = action );
				Game.ActiveScene.NavMesh.IsEnabled = true;
				return;
			case "info_monster_start" or "info_monster_start_ranged" or "info_monster_start_flying" or "info_monster_start_boss":
				var point = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform };
				var start = point.AddComponent<Mods.MachineGames.HordeStart>();
				start.Group = entity.TypeName switch { "info_monster_start_ranged" => Mods.MachineGames.HordeStart.Kind.Ranged,
					"info_monster_start_flying" => Mods.MachineGames.HordeStart.Kind.Flying, "info_monster_start_boss" => Mods.MachineGames.HordeStart.Kind.Boss,
					_ => Mods.MachineGames.HordeStart.Kind.Ground };
				int markerFlags = entity.SpawnFlags;
				start.Closed = (markerFlags & 1) != 0;
				start.AllowOccupied = (markerFlags & 2) != 0;
				Wire( entity, action => start.OnSpawn = action );
				RegisterInput( entity.TargetName, start, nameof( start.Toggle ) );
				return;
			case "info_horde_ammo":
				var supply = new GameObject( world, true, entity.TypeName ) { WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
				var ammoMarker = supply.AddComponent<Mods.MachineGames.HordeAmmo>();
				ammoMarker.Boxes = Ammo.Types.SelectMany( a => new[] { Host.PrefabPath( PakDir, a.Model( false ), a.Prefab( false ) ),
					Host.PrefabPath( PakDir, a.Model( true ), a.Prefab( true ) ) } ).ToArray();
				ammoMarker.Colors = TeleportColors();
				ammoMarker.OnCollected = new Doo { Body = [Invoke( ammoMarker, nameof( ammoMarker.Refill ) )] };
				return;
			case "trigger_fade" when entity.GetString( "target" ) is { Length: > 0 } fadeTarget:
				var fade = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.MachineGames.FadeTargets>();
				fade.Target = fadeTarget;
				float fadeTime = entity.GetFloat( "delay" );
				fade.Duration = fadeTime > 0 ? fadeTime : 1;
				wiring.Add( () => fade.Counters = removals.GetValueOrDefault( fadeTarget )?.OfType<MapTrigger>().ToArray() );
				RegisterInput( entity.TargetName, fade, nameof( fade.Activate ) );
				RegisterRemoval( entity.TargetName, fade );
				return;
			case "trigger_cleanup_corpses":
				var cleanup = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.MachineGames.CorpseCleanup>();
				RegisterInput( entity.TargetName, cleanup, nameof( cleanup.Activate ) );
				RegisterRemoval( entity.TargetName, cleanup );
				return;
			case "misc_corpse":
				var style = entity.GetInt( "style" );
				if ( Mods.MachineGames.Corpse.TryGetPose( style, out var pose ) )
					SpawnScenery( entity, $"progs/{pose.Model}.mdl", pose.Frame );
				return;
			case "misc_gtkmodel" or "misc_model" when entity.GetString( "mdl" ) is { } sceneryFile:
				SpawnCustomScenery( entity, sceneryFile );
				return;
			case "misc_model" when entity.GetString( "model" ) is { } scenery && scenery.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ):
				SpawnScenery( entity, scenery );
				return;
			case "effect_finale":
				AddFinaleView( file, entity, world );
				return;
			case "effect_teleport":
				var effect = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
					{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object }.AddComponent<Mods.Hipnotic.TeleportEffect>();
				effect.Colors = TeleportColors();
				effect.Sound = Host.AssetPath( PakDir, "sound/misc/r_tele1.wav", "vsnd" );
				RegisterInput( entity.TargetName, effect, nameof( effect.Activate ) );
				RegisterRemoval( entity.TargetName, effect );
				return;
			case "info_startendtext":
				RegisterInput( entity.TargetName, transition, nameof( transition.FinishEpisode ) );
				return;
			case "func_exploder":
				AddHipnoticExploder( entity, world );
				return;
			case "trigger_explosion" or "trigger_explosion_repeater":
				Mods.Hipnotic.Exploder explosion;
				if ( entity.TypeName == "trigger_explosion_repeater" )
				{
					var repeater = CreateExploder<Mods.Mg3.RepeatingExplosion>( entity, world, fireTargets: false );
					repeater.Interval = entity.GetNonZeroFloat( "wait", 0.8f );
					repeater.Variation = entity.GetFloat( "pausetime" );
					if ( (entity.SpawnFlags & 4) != 0 ) repeater.Count = entity.GetInt( "count" );
					explosion = repeater;
				}
				else explosion = CreateExploder<Mods.Hipnotic.Exploder>( entity, world );
				explosion.Damage = explosion is Mods.Mg3.RepeatingExplosion || (entity.SpawnFlags & 1) == 0 ? 120 : 0;
				explosion.Sound = Host.AssetPath( PakDir, "sound/weapons/r_exp3.wav", "vsnd" );
				explosion.Volume = explosion.Attenuation = 1;
				explosion.Particles = true;
				return;
			case "trap_gods_wrath" or "trap_tesla_coil":
				AddTeslaCoil( entity, world );
				return;
			case "trap_gravity_well":
				AddGravityWell( entity, world );
				return;
			case "trap_lightning_triggered" or "trap_lightning_switched" or "trap_lightning":
				AddHipnoticLightning( file, entity, world );
				return;
			case "ltrail_start" or "ltrail_relay" or "ltrail_end":
				AddLightningTrail( entity, world );
				return;
			case "item_time_machine" or "item_time_core":
				AddTimeMachinePart( file, entity, world );
				return;
			case "pendulum":
				AddPendulum( entity, world );
				return;
			case "buzzsaw":
				AddBuzzsaw( entity, world );
				return;
			case "earthquake":
				AddRogueEarthquake( entity, world );
				return;
			case "func_earthquake":
				AddHipnoticEarthquake( entity, world );
				return;
			case "func_rubble" or "func_rubble1" or "func_rubble2" or "func_rubble3":
				AddHipnoticRubble( entity, world );
				return;
			case "func_rotate_entity" or "func_rotate_door" or "func_rotate_train" or "func_clock":
				AddHipnoticRotator( entity, world );
				return;
			case "trigger_sound":
				AddTriggeredSound( entity, world, entity.GetString( "noise" ) );
				return;
			case "play_sound_triggered" or "random_thunder_triggered":
				AddHipnoticSound( entity, world );
				return;
			case "func_ctf_wall":
				if ( flags.IsValid() ) SpawnBrushModel( file, entity );
				return;
			case "info_player_team1" or "info_player_team2" when flags.IsValid():
				AddTeamStart( entity, world );
				return;
			case "item_flag_team1" or "item_flag_team2" when mode == MatchMode.OneFlag:
				AddFlagGoal( entity, world );
				return;
			case "item_flag" when mode == MatchMode.OneFlag:
			case "item_flag_team1" or "item_flag_team2" when flags.IsValid():
				AddTeamFlag( entity, world );
				return;
			case "func_counter" or "func_oncount":
				AddHipnoticCounter( entity, world );
				return;
			case "trap_spike_mine":
				var mine = SpawnPrefab( entity.Transform, Mods.Hipnotic.SpikeMinePrefab.ModelFile, Mods.Hipnotic.SpikeMinePrefab.Item )?.GetComponent<Mods.Hipnotic.SpikeMine>();
				if ( mine.IsValid() )
				{
					mine.Level = transition;
					if ( transition.IsValid() ) transition.TotalMonsters++;
					RegisterRemoval( entity.TargetName, mine );
					Wire( entity, action => mine.OnKilled = action );
				}
				return;
			case "func_spawn" or "func_spawn_small":
				AddHipnoticSpawner( entity, world );
				return;
			case "info_player_start" or "info_player_start_hub" or "info_player_start2" or "info_player_deathmatch" or "info_player_coop":
				SpawnPlayerStart( entity );
				return;
			case "light_flame_gas":
				AddGasFlame( world, entity );
				return;
			case "light_torch_small_walltorch" or "light_flame_small_yellow" or "light_flame_large_yellow" or "light_flame_small_white":
				SpawnFlame( entity );
				return;
			case "air_bubbles":
				if ( Host.AssetPath( PakDir, "progs/s_bubble.spr", "sprite" ) is { } bubblePath && GameResource.Load<Sprite>( bubblePath ) is { } bubbles )
				{
					var source = new GameObject( world, true, "Air bubbles" ) { WorldPosition = entity.Position };
					var emitter = source.AddComponent<BubbleEmitter>();
					emitter.Sprite = bubbles;
					RegisterRemoval( entity.TargetName, emitter );
				}
				return;
			case "light_globe":
				if ( Host.AssetPath( PakDir, "progs/s_light.spr", "sprite" ) is { } spritePath && GameResource.Load<Sprite>( spritePath ) is { } sprite
					&& sprite.Animations.FirstOrDefault()?.Frames.FirstOrDefault()?.Texture is { } texture )
				{
					var globe = new GameObject( true, "Light globe" ) { WorldPosition = entity.Position };
					var renderer = globe.AddComponent<SpriteRenderer>();
					renderer.Sprite = sprite;
					renderer.Size = new Vector2( Math.Max( texture.Width, texture.Height ) );
					renderer.Shadows = false;
				}
				return;
			case "misc_fireball":
				if ( Host.AssetPath( PakDir, "progs/lavaball.mdl", "vmdl" ) is { } ballPath && Model.Load( ballPath ) is { IsError: false } modelBall )
				{
					var vent = new GameObject( true, "Lava vent" ) { WorldPosition = entity.Position };
					var emitter = vent.AddComponent<LavaVent>();
					emitter.Ball = modelBall;
					var speed = entity.GetFloat( "speed" );
					emitter.Speed = speed == 0 && programDirectory == "rerelease/id1" ? 1000 : speed;
				}
				return;
			case "item_weapon":
				SpawnLegacyAmmo( entity );
				return;
			case "trap_shooter" or "trap_spikeshooter":
				SpawnSpikeTrap( entity );
				return;
			case "monster_zombie" when (entity.SpawnFlags & (copperCampaign ? 16385 : 1)) != 0:
				if ( Host.AssetPath( PakDir, "progs/zombie.mdl", "vmdl" ) is { } zombiePath && Model.Load( zombiePath ) is { IsError: false } zombieModel )
				{
					var captive = new GameObject( true, "Crucified zombie" ) { WorldTransform = entity.Transform };
					var hull = captive.AddComponent<BoxCollider>();
					hull.Center = Vector3.Up * 8;
					hull.Scale = new Vector3( 32, 32, 64 );
					hull.Static = true;
					var renderer = captive.AddComponent<SkinnedModelRenderer>();
					renderer.Model = zombieModel;
					renderer.UseAnimGraph = true;
					renderer.Animation.Graph = Sandbox.Animation.Graph.Load( $"{zombiePath}/cruc.frames.ag" );
					var idle = captive.AddComponent<CrucifiedZombie>();
					idle.Renderer = renderer;
					idle.Moan = Host.AssetPath( PakDir, "sound/zombie/idle_w2.wav", "vsnd" );
				}
				return;
			case "monster_ghost" when mg3Campaign:
				var ghost = SpawnPrefab( entity.Transform, $"mount://{Host.Ident}/{PakDir}/{Mods.Mg3.GhostPrefab.Item}" )?.GetComponent<Mods.Mg3.Ghost>();
				if ( ghost.IsValid() )
				{
					ghost.Radius = entity.GetNonZeroFloat( "wait", 128 );
					FilterMonster( entity, ghost );
					RegisterRemoval( entity.TargetName, ghost );
				}
				return;
			case "monster_oldone_new":
				AddDancingGod( file, entity, world );
				return;
			case "monster_morph":
				foreach ( var (flag, variant, _) in Mods.Rogue.GuardianPrefab.Types )
				{
					if ( (entity.SpawnFlags & flag) == 0 ) continue;
					if ( Host.PrefabPath( PakDir, $"progs/morph_{variant}.mdl", $"npcs/guardian_{variant}.prefab" ) is not { } path ) return;
					var spot = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform };
					var spawn = spot.AddComponent<Mods.Rogue.GuardianSpawn>();
					spawn.Prefab = path;
					spawn.Delay = entity.GetFloat( "delay" );
					spawn.Destinations = ArenaDestinations( file );
					spawn.Level = transition;
					Game.ActiveScene.NavMesh.IsEnabled = true;
					if ( transition.IsValid() ) transition.TotalMonsters++;
					if ( string.IsNullOrEmpty( entity.TargetName ) ) spawn.Activate();
					else RegisterInput( entity.TargetName, spawn, nameof( spawn.Activate ) );
					RegisterRemoval( entity.TargetName, spawn );
					Wire( entity, action => spawn.OnKilled = action );
					break;
				}
				return;
			case { } monsterClass when MonsterPath( monsterClass ) is { } npcPath:
				SpawnMonster( file, entity, world, monsterClass, npcPath );
				return;
			case { } name when Gun.ByClass.TryGetValue( name, out var weapon ):
				if ( copperCampaign && AddCopperWeapon( world, entity, weapon ) ) return;
				var gun = SpawnPrefab( entity.Transform, Host.WeaponPath( PakDir, weapon ) )?.GetComponent<Weapon>();
				if ( gun.IsValid() )
				{
					gun.CampaignPickup = true;
					Host.ApplyPickupSpin( gun.PickupRenderer );
					if ( stockProgram )
					{
						string pickupName = weapon == Gun.Double ? "Double-barrelled Shotgun" :
							weapon == Gun.Nail && programDirectory == "id1" ? "nailgun" : weapon.Title;
						gun.PickupMessage = $"You got the {pickupName}";
						gun.StockPickup = deathmatch ? Weapon.StockRules.Deathmatch : mode == MatchMode.Cooperative
							? Weapon.StockRules.Cooperative : Weapon.StockRules.Campaign;
						gun.GameObject.AddComponent<TouchSupply>();
					}
					gun.StaysInCoop = !deathmatch;
					gun.PickupSound = Host.AssetPath( PakDir, "sound/weapons/pkup.wav", "vsnd" );
					RegisterSupply( entity.TargetName, gun );
					Wire( entity, action => gun.OnPickup = action );
				}
				return;
			case "trigger_changetarget" when machineCampaign:
				var checkpoint = new GameObject( world, true, entity.TargetName ).AddComponent<Mods.MachineGames.TeleportCheckpoint>();
				RegisterInput( entity.TargetName, checkpoint, nameof( checkpoint.Activate ) );
				RegisterRemoval( entity.TargetName, checkpoint );
				wiring.Add( () =>
				{
					if ( entity.GetString( "target" ) is { } name && inputs.TryGetValue( name, out var targets ) )
						checkpoint.Portals = targets.Select( t => t.Target ).OfType<Teleporter>().ToArray();
					if ( entity.GetString( "killtarget" ) is { } destination )
						checkpoint.Destination = destinations.GetValueOrDefault( destination );
				} );
				return;
			case "target_lightramp" when machineCampaign:
				var ramp = new GameObject( world, true, entity.TargetName ).AddComponent<Mods.MachineGames.LightRamp>();
				float duration = entity.GetFloat( "delay" );
				ramp.Duration = duration > 0 ? duration : 1;
				ramp.Steps = (entity.SpawnFlags & 1) != 0 ? 26 : 13;
				RegisterInput( entity.TargetName, ramp, nameof( ramp.Activate ) );
				wiring.Add( () =>
				{
					if ( entity.GetString( "target" ) is not { } target || !inputs.TryGetValue( target, out var lights ) ) return;
					ramp.Light = lights.Select( t => t.Target ).OfType<SwitchableLight>().FirstOrDefault();
					if ( ramp.Light.IsValid() ) ramp.Light.Levels = world.GetOrAddComponent<LightLevels>();
				} );
				return;
			case "mge2m2_rune_pickup_fixer" when machineCampaign:
				var pickupLock = new GameObject( world, true, entity.TargetName ).AddComponent<Mods.MachineGames.RunePickupLock>();
				pickupLock.Progress = runes;
				RegisterInput( entity.TargetName, pickupLock, nameof( pickupLock.Activate ) );
				return;
			case "misc_rune_indicator":
				AddRuneIndicator( entity, world );
				return;
			case "item_upgrade_health" or "item_upgrade_shells" or "item_upgrade_nails" or "item_upgrade_rockets" or "item_upgrade_cells":
				AddUpgrade( entity, world );
				return;
			case "item_head_hellknight":
				AddKnightHead( entity, world );
				return;
			case "item_sigil":
				if ( copperCampaign ) AddCopperSigil( world, entity );
				else SpawnRune( entity );
				return;
			case "item_key1" or "item_key2":
				int keyTheme = file.Entities[0].GetInt( "worldtype" );
				if ( copperCampaign ) AddCopperKey( world, entity, keyTheme );
				else SpawnKey( entity, keyTheme );
				return;
			case "item_armor_shard" or "item_armor1" or "item_armor2" or "item_armorInv":
				var (armorModel, armorItem) = entity.TypeName switch
				{
					"item_armor_shard" => (Mods.Mg3.ArmorShardPrefab.ModelFile, Mods.Mg3.ArmorShardPrefab.Item),
					"item_armor2" => (ArmorGrades.Model, Armor.Tier.Yellow.Item()),
					"item_armorInv" => (ArmorGrades.Model, Armor.Tier.Red.Item()),
					_ => (ArmorGrades.Model, Armor.Tier.Green.Item())
				};
				var armor = SpawnPrefab( entity.Transform, armorModel, armorItem )?.GetComponent<ArmorPickup>();
				if ( armor.IsValid() )
				{
					RegisterSupply( entity.TargetName, armor );
					Wire( entity, action => armor.OnPickup = action );
				}
				return;
			case "misc_explobox" or "misc_explobox2":
				var crate = ExplosiveBoxPrefab.Types[entity.TypeName == "misc_explobox" ? 0 : 1];
				SpawnPrefab( entity.Transform, crate.Model, crate.Prefab );
				return;
			case { } artifactClass when ArtifactItem.Types.TryGetValue( artifactClass, out var item ):
				if ( copperCampaign && AddCopperArtifact( world, entity, item ) ) return;
				var powerup = SpawnPrefab( entity.Transform, item.Model, item.Item )?.GetComponent<PowerupPickup>();
				if ( powerup.IsValid() )
				{
					RegisterSupply( entity.TargetName, powerup );
					Wire( entity, action => powerup.OnPickup = action );
				}
				return;
			case "item_hornofconjuring":
				var horn = SpawnPrefab( entity.Transform, Mods.Hipnotic.HornPrefab.ModelFile, Mods.Hipnotic.HornPrefab.Item )?.GetComponent<Mods.Hipnotic.Horn>();
				if ( horn.IsValid() ) Wire( entity, action => horn.OnPickup = action );
				return;
			case "item_health":
				var box = HealthBox.FromFlags( entity.SpawnFlags );
				var health = SpawnPrefab( entity.Transform, box.Model, box.Prefab )?.GetComponent<HealthPickup>();
				if ( health.IsValid() )
				{
					RegisterSupply( entity.TargetName, health );
					Wire( entity, action => health.OnPickup = action );
				}
				return;
			case "event_lightning":
				var discharge = new GameObject( true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
				var controller = discharge.AddComponent<Electrodes>();
				controller.PowerSound = Host.AssetPath( PakDir, "sound/misc/power.wav", "vsnd" );
				if ( Host.AssetPath( PakDir, "progs/bolt3.mdl", "vmdl" ) is { } bolt ) controller.Bolt = Model.Load( bolt );
				RegisterInput( entity.TargetName, controller, nameof( controller.Activate ) );
				wiring.Add( () =>
				{
					controller.First = electrodes.ElementAtOrDefault( 0 );
					controller.Second = electrodes.ElementAtOrDefault( 1 );
					controller.Boss = lavaBoss;
				} );
				return;
			case "misc_teleporttrain":
				AddTeleportTrain( entity );
				return;
			case "info_teleport_destination" when !string.IsNullOrEmpty( entity.TargetName ):
				var marker = new GameObject( true, entity.TargetName );
				// Marker origins are raised 27 units by Quake; our player transform is at the feet.
				marker.WorldPosition = entity.Position + Vector3.Up * 3;
				marker.WorldRotation = entity.Rotation;
				destinations.TryAdd( entity.TargetName, marker );
				return;
			case "particle_embers" or "particle_embers_tall" or "particle_tele" or "particle_tele_fountain" when machineCampaign || mg3Campaign:
				AddAmbientParticles( entity, world );
				return;
			case "trigger_activate_coop_spawns" when coopSpawns.IsValid():
				if ( entity.GetString( "target" ) is not { Length: > 0 } group ) return;
				var checkpointRelay = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<MapTrigger>();
				var activateGroup = Invoke( coopSpawns, nameof( coopSpawns.SelectGroup ) );
				activateGroup.Arguments = [new Doo.LiteralExpression { LiteralValue = group }];
				checkpointRelay.OnTriggered = new Doo { Body = [activateGroup] };
				RegisterInput( entity.TargetName, checkpointRelay, nameof( checkpointRelay.Activate ), passUser: true );
				RegisterRemoval( entity.TargetName, checkpointRelay );
				return;
			case "trigger_screenshake" when machineCampaign || mg3Campaign:
				var shakeObject = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
					{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
				var shake = shakeObject.AddComponent<Mods.MachineGames.ScreenShake>();
				float seconds = entity.GetFloat( "wait" );
				float strength = entity.GetFloat( "dmg" );
				shake.Duration = seconds == 0 ? 2 : seconds;
				shake.Strength = strength == 0 ? 3 : strength;
				if ( (entity.SpawnFlags & 1) != 0 )
				{
					shake.StartSound = Host.AssetPath( PakDir, "sound/misc/quake.wav", "vsnd" );
					shake.EndSound = Host.AssetPath( PakDir, "sound/misc/quakeend.wav", "vsnd" );
				}
				RegisterInput( entity.TargetName, shake, nameof( shake.Activate ) );
				RegisterRemoval( entity.TargetName, shake );
				return;
			case "item_draught_insight" or "item_draught_stupor" when mg3Campaign:
				AddRing( entity, world );
				return;
			case "misc_rope" when mg3Campaign:
				if ( Host.AssetPath( PakDir, "progs/ropex.mdl", "vmdl" ) is { } ropePath )
				{
					var rope = new GameObject( world, true, entity.TypeName ) { WorldPosition = entity.Position };
					rope.AddComponent<Mods.Mg3.Rope>().Model = Model.Load( ropePath );
				}
				return;
			case "misc_sacrifice" when mg3Campaign:
				AddSacrifice( entity, world );
				return;
			case "trigger_sacrifice_counter" when mg3Campaign:
				AddSacrificeCounter( entity, world );
				return;
			case "trigger_music" when mg3Campaign:
				if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
				if ( Host.MusicPath( PakDir, entity.GetNonZeroInt( "style", 3 ) ) is not { } cueTrack ) return;
				var cue = new GameObject( world, true, entity.TargetName ).AddComponent<MapTrigger>();
				var select = Invoke( campaign.GetOrAddComponent<MapMusic>(), nameof( MapMusic.SelectTrack ) );
				select.Arguments = [new Doo.LiteralExpression { LiteralValue = cueTrack }];
				cue.OnTriggered = new Doo { Body = [select] };
				RegisterInput( entity.TargetName, cue, nameof( cue.Activate ), passUser: true );
				RegisterRemoval( entity.TargetName, cue );
				return;
			case "trigger_repeater":
				AddRepeater( entity, world );
				return;
			case "trigger_lightning":
				AddLightning( file, entity, world );
				return;
			case "trigger_rune_relay" or "trigger_rune_counter" or "trigger_bloodynightmare_relay":
				AddRuneRelay( entity, world );
				return;
			case "trigger_relay_setskill":
				if ( !int.TryParse( entity.GetString( "message" ), out var choice ) || choice is < 0 or > 4 ) return;
				var selector = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.Mg3.SkillRelay>();
				selector.Level = transition;
				selector.Selection = (Skill)Math.Min( choice, 3 );
				selector.Bloody = choice == 4;
				RegisterInput( entity.TargetName, selector, nameof( selector.Activate ), passUser: true );
				RegisterRemoval( entity.TargetName, selector );
				return;
			case "trigger_boss_teleport":
				var warp = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.Mg3.ArenaTeleport>();
				var markerClass = (entity.SpawnFlags & 1) != 0 ? "info_boss_teleport_second" : "info_boss_teleport_first";
				warp.Spots = file.Entities.Where( spot => spot.TypeName == markerClass ).Select( spot => spot.Transform ).ToArray();
				warp.Colors = TeleportColors();
				if ( markerClass == "info_boss_teleport_second" )
				{
					if ( file.Entities.FirstOrDefault( x => x.TypeName == "info_boss_teleport_boss" ) is { TypeName: not null } bossMarker )
					{
						warp.BossOrigin = bossMarker.Position;
						wiring.Add( () => warp.Boss = finalBoss );
					}
				}
				RegisterInput( entity.TargetName, warp, nameof( warp.Activate ) );
				RegisterRemoval( entity.TargetName, warp );
				return;
			case "trigger_door_relay":
				AddDoorRelay( entity, world );
				return;
			case "trigger_health_relay":
				var relay = new GameObject( world, true, entity.TargetName ?? entity.TypeName ).AddComponent<Mods.Mg3.HealthRelay>();
				relay.Fraction = entity.GetNonZeroFloat( "health", 0.5f );
				relay.TargetHost = runes;
				RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), passUser: true );
				RegisterRemoval( entity.TargetName, relay );
				Wire( entity, action => relay.OnTriggered = action );
				return;
			case "trigger_counter" when arcaneDimensions:
				AddArcaneCounter( world, entity );
				return;
			case "info_notnull" when entity.GetString( "think" ) == "SUB_UseTargets" && entity.GetFloat( "nextthink" ) > 0:
			case "trigger_always" or "trigger_relay" or "trigger_counter" or "trigger_counter_timed":
				AddMapTrigger( new GameObject( true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position }, entity );
				return;
			case "info_intermission":
				var view = SpawnPreview( entity );
				finaleView ??= view;
				return;
		}

		if ( entity.TypeName is not null && AmbientSounds.TryGetValue( entity.TypeName, out var ambient ) )
		{
			if ( copperCampaign && entity.TypeName.StartsWith( "ambient_", StringComparison.Ordinal ) )
				AddCopperAmbience( entity, ambient.Path, ambient.Volume );
			else SpawnAmbientSound( entity, ambient.Path, ambient.Volume );
			return;
		}

		if ( Mods.Hipnotic.Ambience.Sound( entity.TypeName ) is { } sound )
		{
			SpawnAmbientSound( entity, sound, entity.GetNonZeroFloat( "volume", 0.5f ) );
			return;
		}

		if ( Mods.Rogue.Scenery.ModelFile( entity.TypeName ) is { } modelFile ) SpawnScenery( entity, modelFile );
		else SpawnBrushModel( file, entity );
	}

	private ModelRenderer SpawnScenery( BSP.Entity entity, string file, int frame = 0 )
	{
		if ( Host.AssetPath( PakDir, file, "vmdl" ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return null;
		var go = new GameObject( true, entity.TargetName ?? entity.TypeName ) { WorldTransform = entity.Transform };
		ModelRenderer renderer;
		if ( frame > 0 )
		{
			var posed = go.AddComponent<SkinnedModelRenderer>();
			posed.Model = model;
			posed.UseAnimGraph = false;
			posed.Morphs.Set( AliasModel.Channel( frame ), 1, 0 );
			renderer = posed;
		}
		else
		{
			renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
		}
		RegisterRemoval( entity.TargetName, renderer );
		return renderer;
	}

	private void SpawnLegacyAmmo( BSP.Entity entity )
	{
		var flags = entity.SpawnFlags;
		int type = (flags & 2) != 0 ? 2 : (flags & 4) != 0 ? 1 : (flags & 1) != 0 ? 0 : -1;
		if ( type < 0 ) return;
		var ammo = Ammo.Types[type];
		bool large = (flags & 8) != 0;
		var pickup = SpawnAmmo( entity, ammo, large );
		if ( !pickup.IsValid() ) return;
		pickup.Amount = (type == 2 ? 5 : 20) * (large ? 2 : 1);
		if ( type == 1 ) pickup.PickupMessage = "You got the spikes";
	}

	private AmmoPickup SpawnAmmo( BSP.Entity entity, Ammo ammo, bool large )
	{
		var pickup = SpawnPrefab( entity.Transform, ammo.Model( large ), ammo.Prefab( large ) )?.GetComponent<AmmoPickup>();
		if ( pickup.IsValid() )
		{
			pickup.SelectStockWeapon = stockProgram;
			RegisterSupply( entity.TargetName, pickup );
			Wire( entity, action => pickup.OnPickup = action );
		}
		return pickup;
	}

	private void SpawnRune( BSP.Entity entity )
	{
		int mask = entity.SpawnFlags & (machineCampaign ? 63 : 15);
		if ( machineCampaign ) mask = FirstRune( mask );
		if ( mask == 0 ) return;
		var path = RuneModel( mask );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( true, "Rune" ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		Host.AddPickupModel( go, model );
		var rune = RunePrefab.AddPickup( go, Host, PakDir, machineCampaign ? mask & 31 : mask, 4 );
		rune.Progress = runes;
		rune.RememberPickup = machineCampaign;
		Wire( entity, action => rune.OnPickup = action );
	}

	private void SpawnKey( BSP.Entity entity, int theme )
	{
		var style = KeyStyle.FromWorld( theme );
		bool silver = entity.TypeName == "item_key1";
		var path = Host.AssetPath( PakDir, style.Model( silver ), "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( true, entity.TypeName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		Host.AddPickupModel( go, model );
		var pickup = style.AddPickup( go, Host, PakDir, silver, stockProgram, mode );
		Wire( entity, action => pickup.OnPickup = action );
		RegisterRemoval( entity.TargetName, pickup );
	}

	private void SpawnSpikeTrap( BSP.Entity entity )
	{
		int flags = entity.SpawnFlags;
		bool laser = (flags & 2) != 0;
		var path = Host.AssetPath( PakDir, laser ? "progs/laser.mdl" : "progs/spike.mdl", "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( true, entity.TargetName ?? entity.TypeName )
		{
			WorldPosition = entity.Position,
			WorldRotation = Rotation.LookAt( MoveDirection( entity ) )
		};
		var trap = go.AddComponent<SpikeTrap>();
		trap.Projectile = model;
		trap.Kind = laser ? SpikeTrap.ProjectileKind.Laser : (flags & 1) != 0 ? SpikeTrap.ProjectileKind.SuperSpike : SpikeTrap.ProjectileKind.Spike;
		trap.FireSound = Host.AssetPath( PakDir, laser ? "sound/enforcer/enfire.wav" : "sound/weapons/spike2.wav", "vsnd" );
		if ( laser ) trap.ImpactSound = Host.AssetPath( PakDir, "sound/enforcer/enfstop.wav", "vsnd" );
		else trap.Ricochets = Nail.RicochetSounds( Host, PakDir );
		Mods.Hipnotic.Shooters.Configure( PakDir, trap, flags );
		if ( entity.TypeName == "trap_shooter" )
		{
			var wait = entity.GetFloat( "wait" );
			trap.Interval = wait > 0 ? wait : 1f;
			trap.InitialDelay = MathF.Max( 0, trap.Interval + entity.GetFloat( "ltime" ) + entity.GetFloat( "nextthink" ) );
		}
		RegisterInput( entity.TargetName, trap, nameof( trap.Activate ) );
		RegisterRemoval( entity.TargetName, trap );
	}

	private void SpawnFlame( BSP.Entity entity )
	{
		var file = entity.TypeName == "light_torch_small_walltorch" ? "progs/flame.mdl" : "progs/flame2.mdl";
		var path = Host.AssetPath( PakDir, file, "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( true, entity.TypeName ) { WorldTransform = entity.Transform };
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		int frame = entity.TypeName == "light_flame_large_yellow" ? 1 : 0;
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = Sandbox.Animation.Graph.Load( $"{path}/frame[{frame}].loop.ag" );
		AddAmbientSound( go, "sound/ambience/fire1.wav", 0.5f );
	}

	private GameObject SpawnPrefab( Transform transform, string model, string item ) => SpawnPrefab( transform, Host.PrefabPath( PakDir, model, item ) );

	private static GameObject SpawnPrefab( Transform transform, string path )
	{
		if ( path is not null && PrefabFile.Load( path ) is { } prefab )
			return GameObject.Clone( prefab, transform );
		return null;
	}

	private void AddSkillGate( GameObject go, BSP.Entity entity )
	{
		var value = entity.GetString( "message" );
		if ( copperCampaign && string.IsNullOrEmpty( value ) ) value = "0";
		if ( !int.TryParse( value, out var selection ) || selection is < 0 or > 3 ) { go.Destroy(); return; }
		var gate = go.AddComponent<SkillGate>();
		gate.Selection = (Skill)selection;
		gate.Exit = transition;
		gate.CopperDifficulty = copperDifficulty;
		if ( entity.TypeName == "target_setskill" ) RegisterInput( entity.TargetName, gate, nameof( gate.Activate ) );
		RegisterRemoval( entity.TargetName, gate );
	}

	private void SpawnPlayerStart( BSP.Entity entity )
	{
		var go = new GameObject( true, entity.TypeName );
		go.WorldPosition = entity.Position;
		go.WorldRotation = entity.Rotation;
		var spawn = go.AddComponent<SpawnPoint>();
		if ( copperCampaign && entity.TypeName == "info_player_coop" )
		{
			bool triggerFirst = (entity.SpawnFlags & 1) != 0;
			spawn.Enabled = !triggerFirst;
			if ( !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var start = go.AddComponent<Mods.Copper.CoopStart>();
				start.Point = spawn;
				start.AwaitingUse = triggerFirst;
				RegisterInput( entity.TargetName, start, nameof( start.Activate ) );
				RegisterRemoval( entity.TargetName, start );
			}
		}
		if ( entity.TypeName == "info_player_coop" && coopSpawns.IsValid() )
		{
			bool initial = string.IsNullOrEmpty( entity.TargetName ) || (entity.SpawnFlags & 1) != 0;
			coopSpawns.Starts.Add( new( spawn, entity.TargetName, initial ) );
			spawn.Enabled = false;
		}
		if ( entity.TypeName == "info_player_start_hub" && entity.GetString( "netname" ) is { } name &&
			name.StartsWith( "start_", StringComparison.Ordinal ) && int.TryParse( name.AsSpan( 6 ), out int number ) && number is >= 1 and <= 5 )
		{
			if ( runes.HubSpawns.Length == 0 ) runes.HubSpawns = new SpawnPoint[5];
			runes.HubSpawns[number - 1] = spawn;
		}
		if ( entity.TypeName == "info_player_start2" ) runes.ReturnSpawn = spawn;
		spawn.Priority = entity.TypeName switch
		{
			"info_player_deathmatch" when deathmatch => 4,
			"info_player_coop" when mode == MatchMode.Cooperative => 4,
			"info_player_start" => 3,
			"info_player_coop" => 2,
			"info_player_start2" => 1,
			_ => 0
		};
	}

	private static GameObject SpawnPreview( BSP.Entity entity )
	{
		var go = new GameObject( true, entity.TypeName );
		go.WorldTransform = entity.Transform;

		go.WorldRotation = Rotation.From( entity.GetAngles( "mangle", entity.Angles ) );

		go.Tags.Add( "map_preview" );
		return go;
	}
}
