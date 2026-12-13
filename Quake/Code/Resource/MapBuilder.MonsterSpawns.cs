using System;

namespace Quake;

partial class MapBuilder
{
	private string MonsterPath( string name )
	{
		if ( MonsterDefinition.ByClass.TryGetValue( name == "monster_boss_final" ? "monster_boss" : name, out var npc ) ) return Host.PrefabPath( PakDir, npc.Model, npc.Path );
		if ( mg3Campaign && name == "monster_slime" ) return $"mount://{Host.Ident}/{PakDir}/{Mods.Mg3.Slime.Item}";
		if ( !Mods.Mg3.InfectedPrefab.Types.ContainsKey( name ) ) return null;
		var path = $"mount://{Host.Ident}/{PakDir}/{Mods.Mg3.InfectedPrefab.Item( name )}";
		return Host.GetByPath( path ) is Mods.Mg3.InfectedPrefab ? path : null;
	}

	private void SpawnMonster( BSP.File file, BSP.Entity entity, GameObject world, string monsterClass, string npcPath )
	{
		if ( PrefabFile.Load( npcPath ) is not { } npc ) return;
		if ( copperCampaign && (entity.SpawnFlags & 16) != 0
			&& monsterClass is not ("monster_boss" or "monster_oldone" or "monster_boss_final") )
		{
			AddCopperMonsterSpawn( entity, npcPath, monsterClass, world );
			return;
		}
		if ( monsterClass == "monster_lava_man" && (entity.SpawnFlags & 2) != 0 )
		{
			var spot = new GameObject( world, true, entity.TargetName ?? monsterClass ) { WorldTransform = entity.Transform };
			var spawn = spot.AddComponent<Mods.Rogue.LavaManSpawn>();
			spawn.Prefab = npcPath;
			spawn.Level = transition;
			spawn.Skill = skill;
			Game.ActiveScene.NavMesh.IsEnabled = true;
			if ( transition.IsValid() ) transition.TotalMonsters++;
			RegisterInput( entity.TargetName, spawn, nameof( spawn.Activate ), passUser: true );
			RegisterRemoval( entity.TargetName, spawn );
			Wire( entity, action => spawn.OnKilled = action );
			return;
		}
		var instance = GameObject.Clone( npc, new Transform( entity.Position - Vector3.Up * 24, entity.Rotation ) );
		if ( instance.GetComponent<Mods.Rogue.Dragon>() is { } dragon )
		{
			dragon.Level = transition;
			dragon.Health = dragon.MaxHealth = 3000 + 1000 * (int)skill;
			dragon.Route = ReadRoute( entity, corner => corner.Position, out var loop );
			dragon.LoopTo = loop;
			dragon.Triggered = !string.IsNullOrEmpty( entity.TargetName );
			if ( transition.IsValid() ) transition.TotalMonsters++;
			RegisterInput( entity.TargetName, dragon, nameof( dragon.Activate ) );
			RegisterRemoval( entity.TargetName, dragon );
			Wire( "dragondoor", null, 0, action => dragon.OnDeathFinished = action );
		}
		if ( instance.GetComponent<Chthon>() is { } chthon )
		{
			chthon.Level = transition;
			if ( transition.IsValid() ) transition.TotalMonsters++;
			if ( monsterClass == "monster_boss_final" )
			{
				finalBoss = chthon;
				AddFinalEncounter( file, entity, chthon, world );
			}
			else lavaBoss ??= chthon;
			chthon.Skill = skill;
			chthon.Triggered = true;
			RegisterInput( entity.TargetName, chthon, nameof( chthon.Activate ) );
			Wire( entity, action => chthon.OnKilled = action );
		}
		if ( instance.GetComponent<Shambler>() is { } shambler ) shambler.Nightmare = skill == Skill.Nightmare && programDirectory != "rerelease/id1";
		if ( skill == Skill.Nightmare && programDirectory == "id1" && instance.GetComponent<Vore>()?.Weapon is VoreSpike spike )
			spike.HomingSpeed = 350;
		if ( instance.GetComponent<Mods.Rogue.PhantomSwordsman>() is { } phantom
			&& entity.TryGetFloat( "delay", out var wakeDelay ) && wakeDelay != 0 ) phantom.WakeDelay = wakeDelay;
		if ( instance.GetComponent<Mods.Rogue.Mummy>() is { } mummy )
		{
			int flags = entity.SpawnFlags;
			mummy.StartsLying = (flags & 2) != 0;
			if ( (flags & 4) != 0 ) mummy.Health = mummy.MaxHealth = 1000;
		}
		if ( instance.GetComponent<OldOne>() is { Renderer: { } body } boss )
		{
			if ( transition.IsValid() ) transition.TotalMonsters++;
			boss.Level = transition;
			instance.WorldRotation = Rotation.Identity;
			body.WorldRotation = entity.Rotation;
			wiring.Add( () => { boss.Viewpoint = finaleView; boss.Orb = teleportTrain; } );
		}
		if ( instance.GetComponent<NavMeshAgent>().IsValid() ) Game.ActiveScene.NavMesh.IsEnabled = true;
		if ( instance.GetComponent<Monster>() is { } monster )
		{
			monster.Level = transition;
			monster.MapTarget = entity.TargetName;
			FilterMonster( entity, monster );
			if ( entity.GetString( "health_target" ) is { Length: > 0 } healthTarget )
				wiring.Add( () =>
				{
					if ( inputs.TryGetValue( healthTarget, out var targets ) )
						monster.HealthRelays = targets.Select( t => t.Target ).OfType<Mods.Mg3.HealthRelay>().ToArray();
				} );
			if ( monster is Mods.Mg3.RangedKnight && (entity.SpawnFlags & 2) != 0 )
			{
				monster.Run = monster.Walk;
				monster.Movement.RunSpeed = monster.Movement.WalkSpeed;
			}
			if ( monster is Mods.Rogue.Overlord bossWrath && (entity.SpawnFlags & 2) != 0 )
			{
				bossWrath.Destinations = ArenaDestinations( file );
				bossWrath.TeleportColors = TeleportColors();
			}
			if ( copperCampaign )
			{
				if ( entity.GetString( "target" ) is { Length: > 0 } name && copperCorners.TryGetValue( name, out var starts ) )
				{
					monster.PatrolCorner = starts[0];
					if ( monsterClass == "monster_ogre" )
						monster.CornerSound = Host.AssetPath( PakDir, "sound/ogre/ogdrag.wav", "vsnd" );
				}
			}
			else
			{
				monster.Patrol = ReadRoute( entity, corner => corner.Position, out var loopTo );
				monster.LoopTo = loopTo;
			}
			if ( monster is Mods.Hipnotic.Armagon armagon ) armagon.SetSkill( skill );
			if ( monster is Mods.Rogue.LavaMan lava )
				lava.SetSkill( skill );
			int corpseFlags = entity.SpawnFlags & (65536 | 8388608);
			if ( monsterClass == "monster_hell_knight_infected" && corpseFlags != 0 && monster is DeathKnight knight )
			{
				var corpse = instance.AddComponent<Mods.Mg3.DormantKnight>();
				corpse.Knight = knight;
				corpse.SecondPose = (corpseFlags & 65536) == 0;
				corpse.RiseSound = Host.AssetPath( PakDir, "sound/infected/death1_rev.wav", "vsnd" );
				corpse.SetDormant();
				RegisterInput( entity.TargetName, corpse, nameof( corpse.Activate ), passUser: true );
			}
			else if ( mg3Campaign && (entity.SpawnFlags & 4) != 0 )
				AddTriggeredMonster( entity, monster, world );
			else RegisterInput( entity.TargetName, monster, nameof( monster.Wake ), passUser: true );
			RegisterRemoval( entity.TargetName, monster );
			if ( transition.IsValid() ) transition.TotalMonsters++;
			Wire( entity, action => monster.OnKilled = action );
		}
	}
}
