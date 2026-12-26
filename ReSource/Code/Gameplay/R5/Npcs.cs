using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Respawn.R5;

/// <summary>
/// Apex Legends NPCs: Shielded Combat &amp; Firing Range Dummies (with Death Box drops), IMC Spectres,
/// Stalkers, Interactive Loot MRVN, Loot Tick, Aerial Loot Flyer, Playable Legend NPCs, and Wildlife (Prowler, Spider).
/// </summary>
[Library]
public static class Npcs
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		// Firing Range & Combat Dummies (with real Apex Evo Shields & Death Box drops!)
		yield return Humanoid( "dummie_combat", "Combat Dummy (Blue Shield)", "mdl/Humans/class/medium/dummie_medium_combat.rmdl", "mp_weapon_rspn101", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "dummie_training", "Training Dummy (White Shield)", "mdl/Humans/class/medium/dummie_medium_training.rmdl", "mp_weapon_vinson", Factions.Enemy, health: 100, armor: ApexArmorTier.Common );
		yield return Humanoid( "dummie_v20", "Firing Range Dummy (Purple Shield)", "mdl/Humans/class/medium/dummy_v20_base_w.rmdl", "mp_weapon_r97", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "dummie_red", "Red Evo Combat Dummy", "mdl/Humans/class/medium/dummie_medium_combat.rmdl", "mp_weapon_nemesis", Factions.Enemy, health: 100, armor: ApexArmorTier.Mythic );

		// Robots
		yield return Humanoid( "spectre_corporate", "Corporate Spectre", "mdl/Humans/class/medium/spectre_v20_corporate_ai.rmdl", "mp_weapon_rspn101", Factions.Enemy, health: 100, armor: ApexArmorTier.Common );
		yield return Humanoid( "spectre_imc", "IMC Spectre", "mdl/Humans/class/medium/spectre_v20_orange_ai.rmdl", "mp_weapon_hemlok", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "stalker", "Stalker", "mdl/Humans/class/medium/stalker_base_w.rmdl", "mp_weapon_lstar", Factions.Enemy, health: 150, armor: ApexArmorTier.Epic );
		yield return Humanoid( "marvin", "MRVN (Combat Ally)", "mdl/robots/marvin/marvin_base_v2.rmdl", "mp_weapon_semipistol", Factions.Ally, health: 120, armor: ApexArmorTier.Common );

		// Interactive Loot MRVN (spin the rarity wheel!)
		yield return new( "r5", EntityKind.Npc, "r5_loot_mrvn", "Loot MRVN (Press E for Loot!)", "mdl/robots/marvin/marvin_base_v2.rmdl", null )
		{
			Description = "Press E when its screen flashes Gold/Purple/Blue/White to dispense matching-tier Apex loot!",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 36 );
				col.Scale = new Vector3( 32, 32, 72 );
				p.Root.AddComponent<ApexLootMrvn>();
			}
		};

		// Interactive Loot Tick
		yield return new( "r5", EntityKind.Npc, "r5_loot_tick", "Apex Loot Tick", "mdl/robots/drone_ticky/drone_ticky.rmdl", null )
		{
			Description = "Shoot or press E to crack open guaranteed Epic / Legendary Apex loot!",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<SphereCollider>();
				col.Center = new Vector3( 0, 0, 14 );
				col.Radius = 18f;
				p.Root.AddComponent<ApexLootTick>();
			}
		};

		// Aerial Loot Flyer
		yield return new( "r5", EntityKind.Npc, "r5_flyer", "Apex Loot Flyer", "mdl/creatures/flyer/flyer_kingscanyon_animated.rmdl", null )
		{
			Description = "Circles overhead carrying a Death Box — shoot twice within 3s or kill to drop tiered loot!",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<SphereCollider>();
				col.Radius = 42f;
				p.Root.AddComponent<ApexLootFlyer>();
			}
		};

		// Interactive Spider Egg Sack (Storm Point Wildlife)
		yield return new( "r5", EntityKind.Npc, "r5_spider_egg", "Apex Spider Egg", "mdl/tropics/tropics_spider_eggs_whole_01.rmdl", null )
		{
			Description = "Shoot to crack open aggressive Jungle Spiders and tiered Apex loot!",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<SphereCollider>();
				col.Center = new Vector3( 0, 0, 20 );
				col.Radius = 24f;
				p.Root.AddComponent<ApexSpiderEgg>();
			}
		};

		// Playable Legend NPCs (with real Apex Shields & Signature Weapons!)
		yield return Humanoid( "legend_wraith", "Wraith", "mdl/humans/class/light/pilot_light_wraith.rmdl", "mp_weapon_wingman", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_bloodhound", "Bloodhound", "mdl/humans/class/medium/pilot_medium_bloodhound.rmdl", "mp_weapon_pdw", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_pathfinder", "Pathfinder", "mdl/humans/class/heavy/pilot_heavy_pathfinder.rmdl", "mp_weapon_rspn101", Factions.Ally, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_revenant", "Revenant", "mdl/humans/class/heavy/pilot_heavy_revenant_reborn.rmdl", "mp_weapon_vinson", Factions.Enemy, health: 100, armor: ApexArmorTier.Mythic );
		yield return Humanoid( "legend_octane", "Octane", "mdl/humans/class/medium/pilot_medium_stim.rmdl", "mp_weapon_r97", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_fuse", "Fuse", "mdl/humans/class/medium/pilot_medium_fuse.rmdl", "mp_weapon_3030", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_valkyrie", "Valkyrie", "mdl/humans/class/medium/pilot_medium_valkyrie.rmdl", "mp_weapon_volt_smg", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_horizon", "Horizon", "mdl/humans/class/medium/pilot_medium_nova_01.rmdl", "mp_weapon_energy_ar", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_crypto", "Crypto", "mdl/humans/class/medium/pilot_medium_crypto.rmdl", "mp_weapon_g2", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_rampart", "Rampart", "mdl/humans/class/medium/pilot_medium_rampart.rmdl", "mp_weapon_lmg", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_bangalore", "Bangalore", "mdl/techart/mshop/characters/legends/bangalore/pilot_medium_bangalore.rmdl", "mp_weapon_rspn101", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_mirage", "Mirage", "mdl/Humans/class/medium/pilot_medium_holo.rmdl", "mp_weapon_wingman", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_ash", "Ash", "mdl/techart/mshop/characters/legends/ash/ash_base_w.rmdl", "mp_weapon_car", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_seer", "Seer", "mdl/techart/mshop/characters/legends/seer/seer_base_w.rmdl", "mp_weapon_hemlok", Factions.Enemy, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_alter", "Alter", "mdl/techart/mshop/characters/legends/alter/alter_base_w.rmdl", "mp_weapon_nemesis", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_madmaggie", "Mad Maggie", "mdl/techart/mshop/characters/legends/madmaggie/madmaggie_base_w.rmdl", "mp_weapon_mastiff", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_newcastle", "Newcastle", "mdl/techart/mshop/characters/legends/newcastle/newcastle_base_w.rmdl", "mp_weapon_peacekeeper", Factions.Ally, health: 100, armor: ApexArmorTier.Mythic );
		yield return Humanoid( "legend_conduit", "Conduit", "mdl/techart/mshop/characters/legends/conduit/conduit_base_w.rmdl", "mp_weapon_volt_smg", Factions.Ally, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_vantage", "Vantage", "mdl/techart/mshop/characters/legends/vantage/vantage_base_w.rmdl", "mp_weapon_sentinel", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_lifeline", "Lifeline", "mdl/humans/class/light/pilot_light_lifeline.rmdl", "mp_weapon_alternator_smg", Factions.Ally, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_gibraltar", "Gibraltar", "mdl/humans/class/heavy/pilot_heavy_gibraltar.rmdl", "mp_weapon_energy_shotgun", Factions.Ally, health: 100, armor: ApexArmorTier.Mythic );
		yield return Humanoid( "legend_loba", "Loba", "mdl/humans/class/medium/pilot_medium_loba.rmdl", "mp_weapon_r97", Factions.Ally, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_caustic", "Caustic", "mdl/humans/class/heavy/pilot_heavy_caustic.rmdl", "mp_weapon_esaw", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_wattson", "Wattson", "mdl/humans/class/light/pilot_light_wattson.rmdl", "mp_weapon_r97", Factions.Ally, health: 100, armor: ApexArmorTier.Rare );
		yield return Humanoid( "legend_ballistic", "Ballistic", "mdl/techart/mshop/characters/legends/ballistic/ballistic_base_w.rmdl", "mp_weapon_car", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_catalyst", "Catalyst", "mdl/techart/mshop/characters/legends/catalyst/catalyst_base_w.rmdl", "mp_weapon_nemesis", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_sparrow", "Sparrow", "mdl/techart/mshop/characters/legends/sparrow/sparrow_base_w.rmdl", "mp_weapon_bow", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_axle", "Axle", "mdl/techart/mshop/characters/legends/overdrive/overdrive_base_w.rmdl", "mp_weapon_r97", Factions.Enemy, health: 100, armor: ApexArmorTier.Epic );
		yield return Humanoid( "legend_shadow", "Shadow", "mdl/humans/class/heavy/pilot_heavy_revenant_legacy.rmdl", "mp_weapon_wingman", Factions.Enemy, health: 50, armor: ApexArmorTier.None, materialGroup: "Skin 1" );

		// Wildlife Creatures
		yield return new( "r5", EntityKind.Npc, "prowler", "Apex Prowler", "mdl/Creatures/prowler/prowler_apex.rmdl", "pr_idle_alert" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( radius: 30, height: 64 );
				p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 160;
				npc.Health = 120;
				npc.AttackDamage = 20;
				npc.AttackRange = 80;
				npc.MeleeRange = 60;
				npc.AttackInterval = 1.4f;
				npc.EyeHeight = 48;
				var leap = p.Root.AddComponent<ApexStrike>();
				leap.Activity = "ACT_MELEE_CHARGE";
				leap.HitActivity = "ACT_MELEE_CHARGE_HIT";
				leap.MissActivity = "ACT_MELEE_CHARGE_MISS";
				leap.MinRange = 55;
				leap.MaxRange = 280;
				leap.Interval = 2.5f;
				leap.Damage = 25;
				leap.Radius = 64;
				leap.Travels = false;
				leap.Knockback = 0;
				var motion = p.Root.AddComponent<ApexCreatureAttackMotion>();
				motion.ChargeSpeed = 520f;
				motion.MeleeLungeSpeed = 280f;
				motion.LeapArcHeight = 26f;
				motion.StopDistance = 38f;
				p.Root.AddComponent<ApexDeathAnimation>();
				p.Box( 60, 64 );
			}
		};

		yield return new( "r5", EntityKind.Npc, "spider", "Apex Spider", "mdl/creatures/spider/spider_jungle.rmdl", "spdr_idle_alert" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( radius: 20, height: 32 );
				p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 160;
				npc.Health = 45;
				npc.AttackDamage = 12;
				npc.AttackRange = 64;
				npc.MeleeRange = 48;
				npc.AttackInterval = 1.2f;
				npc.EyeHeight = 24;
				var leap = p.Root.AddComponent<ApexStrike>();
				leap.Activity = "ACT_MELEE_CHARGE";
				leap.MinRange = 45;
				leap.MaxRange = 230;
				leap.Interval = 2.2f;
				leap.Damage = 16;
				leap.Radius = 52;
				leap.Travels = false;
				leap.Knockback = 0;
				var motion = p.Root.AddComponent<ApexCreatureAttackMotion>();
				motion.ChargeSpeed = 420f;
				motion.MeleeLungeSpeed = 230f;
				motion.LeapArcHeight = 20f;
				motion.StopDistance = 28f;
				p.Root.AddComponent<ApexDeathAnimation>();
				p.Box( 40, 32 );
			}
		};
	}

	private static EntityDefinition Humanoid( string name, string title, string model, string weapon, string faction, float health, ApexArmorTier armor = ApexArmorTier.Rare, string materialGroup = null ) =>
		new( "r5", EntityKind.Npc, name, title, model, "stand_idle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CombatNpc>();
				if ( !string.IsNullOrEmpty( materialGroup ) && p.Root.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>() is { IsValid: true } sr )
					sr.MaterialGroup = materialGroup;
				p.Navigation( radius: 16, height: 72, opensDoors: true );
				var senses = p.Root.GetComponent<SensesLayer>( true );
				senses.FieldOfView = 180;
				senses.SightRange = 4000;
				npc.Faction = faction;
				npc.HostileTo = [Factions.Monster];
				npc.Health = health;
				npc.Kicks = true;
				npc.KickDamage = 30;
				npc.PainThreshold = 45;
				npc.PainWindow = 6;
				p.Root.AddComponent<ApexSoldierAnimator>();
				p.Root.AddComponent<ApexDeathAnimation>();
				var shield = p.Root.AddComponent<ApexNpcShield>();
				shield.ArmorTier = armor;
				p.Box( 32, 72 );
				if ( p.WeaponChoices( weapon ).Count > 0 )
					npc.Weapon = p.Equip( weapon );
			}
		};
}

/// <summary>
/// Propels Apex wildlife NPCs (Prowlers, Spiders) physically forward in sync with their leap, pounce, and claw lunge
/// animations instead of playing attacks in place, stopping cleanly before walls and targets.
/// </summary>
[Title( "Apex Creature Attack Motion" ), Category( "Respawn" ), Hide]
public sealed class ApexCreatureAttackMotion : Component
{
	[Property] public float ChargeSpeed { get; set; } = 520f;
	[Property] public float MeleeLungeSpeed { get; set; } = 280f;
	[Property] public float LeapArcHeight { get; set; } = 24f;
	[Property] public float StopDistance { get; set; } = 38f;

	private CreatureNpc _npc;
	private ApexStrike _strike;
	private NavMeshAgent _agent;
	private string _lastAnim;
	private TimeSince _animAge;
	private float _baseGroundZ;
	private bool _inLeapArc;

	protected override void OnStart()
	{
		_npc = Components.GetInAncestorsOrSelf<CreatureNpc>();
		_strike = Components.GetInAncestorsOrSelf<ApexStrike>();
		_agent = Components.GetInAncestorsOrSelf<NavMeshAgent>();
		if ( _strike.IsValid() )
			_strike.Travels = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_npc.IsValid() || _npc.Health <= 0f )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f ) return;

		var strikeAnim = _strike.IsValid() ? _strike.Animation : null;
		var isChargeEnd = !string.IsNullOrEmpty( strikeAnim )
			&& (strikeAnim.Contains( "failure", StringComparison.OrdinalIgnoreCase )
				|| strikeAnim.Contains( "fail", StringComparison.OrdinalIgnoreCase )
				|| strikeAnim.Contains( "miss", StringComparison.OrdinalIgnoreCase )
				|| strikeAnim.Contains( "recover", StringComparison.OrdinalIgnoreCase ));
		var isCharge = !string.IsNullOrEmpty( strikeAnim ) && !isChargeEnd;

		// Also detect CreatureNpc close melee lunge (when Navigation stops while facing a close enemy).
		var target = FindClosestEnemy( 320f );
		var isCloseMelee = !isCharge && string.IsNullOrEmpty( strikeAnim ) && target.IsValid()
			&& _npc.Animation?.MoveVelocity.WithZ( 0 ).Length < 25f
			&& WorldPosition.Distance( target.WorldPosition ) is > 28f and < 125f;

		var curKey = strikeAnim ?? (isCloseMelee ? "melee_lunge" : null);
		if ( curKey != _lastAnim )
		{
			if ( _inLeapArc )
				SnapToGround();
			_lastAnim = curKey;
			_animAge = 0;
			_baseGroundZ = WorldPosition.z;
			_inLeapArc = false;
		}

		if ( isCharge )
		{
			// Smooth leaping lunge envelope over ~0.62s with forward pounce velocity and a crisp vertical hop arc.
			var t = Math.Clamp( (float)_animAge / 0.62f, 0f, 1f );
			var env = MathF.Sin( t * MathF.PI );
			_inLeapArc = t < 0.98f;
			var hopOffset = LeapArcHeight * env;
			AdvanceForward( target, ChargeSpeed * (0.45f + 0.85f * env) * dt, hopOffset );
			return;
		}

		if ( _inLeapArc )
			SnapToGround();

		if ( isCloseMelee && _animAge < 0.44f )
		{
			// Short forward step during claw/bite swipes so the creature lunges into the hit instead of swiping air in place.
			var t = Math.Clamp( (float)_animAge / 0.44f, 0f, 1f );
			var env = MathF.Sin( t * MathF.PI );
			if ( env > 0.08f )
				AdvanceForward( target, MeleeLungeSpeed * env * dt, 0f );
			return;
		}
	}

	private void SnapToGround()
	{
		_inLeapArc = false;
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 48f, WorldPosition - Vector3.Up * 84f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "trigger", "ragdoll" )
			.Run();
		if ( floor.Hit )
		{
			var landed = WorldPosition.WithZ( floor.HitPosition.z );
			WorldPosition = landed;
			if ( _agent.IsValid() )
				_agent.SetAgentPosition( landed );
		}
	}

	private GameObject FindClosestEnemy( float maxDist )
	{
		GameObject best = null;
		var bestSq = maxDist * maxDist;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !p.IsValid() ) continue;
			var dSq = WorldPosition.DistanceSquared( p.WorldPosition );
			if ( dSq < bestSq ) { bestSq = dSq; best = p.GameObject; }
		}
		foreach ( var other in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( !other.IsValid() || other == _npc || other.Health <= 0f ) continue;
			if ( _npc.GetDisposition( other.GameObject ) != Disposition.Hostile ) continue;
			var dSq = WorldPosition.DistanceSquared( other.WorldPosition );
			if ( dSq < bestSq ) { bestSq = dSq; best = other.GameObject; }
		}
		return best;
	}

	private void AdvanceForward( GameObject target, float step, float hopOffset )
	{
		var dir = WorldRotation.Forward.WithZ( 0 );
		if ( target.IsValid() )
		{
			var to = (target.WorldPosition - WorldPosition).WithZ( 0 );
			var dist = to.Length;
			if ( dist > 1f )
			{
				dir = to / dist;
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( dir ), 0.35f );
			}
			step = dist <= StopDistance ? 0f : MathF.Min( step, dist - StopDistance );
		}
		if ( dir.LengthSquared < 1e-4f ) return;
		dir = dir.Normal;

		var next = WorldPosition + dir * step;
		if ( step > 0.1f )
		{
			var wall = Scene.Trace.Ray( WorldPosition + Vector3.Up * 26f, next + Vector3.Up * 26f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "trigger", "ragdoll" )
				.Run();
			if ( wall.Hit )
				next = WorldPosition;
		}

		// Follow uneven ground underneath while adding the pounce arc height.
		var floor = Scene.Trace.Ray( next + Vector3.Up * 48f, next - Vector3.Up * 84f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "trigger", "ragdoll" )
			.Run();
		var groundZ = floor.Hit ? floor.HitPosition.z : _baseGroundZ;
		_baseGroundZ = groundZ;
		next = next.WithZ( groundZ + hopOffset );

		WorldPosition = next;
		if ( _agent.IsValid() )
			_agent.SetAgentPosition( next.WithZ( groundZ ) );
	}
}

/// <summary>
/// Gives Apex Legends NPCs &amp; Firing Range Dummies authentic Evo/Body Shields that absorb damage first,
/// shatter with shield-crack VFX &amp; audio, and drop a real interactive <see cref="ApexDeathBox"/> on elimination!
/// </summary>
[Title( "Apex NPC Body Shield" ), Category( "Respawn" )]
public sealed class ApexNpcShield : Component
{
	[Property] public ApexArmorTier ArmorTier { get; set; } = ApexArmorTier.Rare;
	public float Shield { get; private set; }
	public Color TierColor => ApexLoot.ArmorColor( ArmorTier );

	private BaseNpc _npc;
	private float _lastHealth;
	private bool _droppedDeathBox;

	protected override void OnStart()
	{
		_npc = Components.GetInAncestorsOrSelf<BaseNpc>();
		Shield = ArmorTier switch
		{
			ApexArmorTier.Common => 50f,
			ApexArmorTier.Rare => 75f,
			ApexArmorTier.Epic => 100f,
			ApexArmorTier.Legendary => 100f,
			ApexArmorTier.Mythic => 125f,
			_ => 0f
		};
		_lastHealth = _npc.IsValid() ? _npc.Health : 100f;
	}

	protected override void OnUpdate()
	{
		if ( !_npc.IsValid() ) return;

		var hp = _npc.Health;
		if ( hp < _lastHealth - 0.05f && Shield > 0f )
		{
			var dmg = _lastHealth - hp;
			var absorb = MathF.Min( Shield, dmg );
			Shield -= absorb;
			_npc.Health = _lastHealth - (dmg - absorb);
			if ( Shield <= 0.01f )
			{
				Shield = 0f;
				ApexEffects.SpawnShieldCrack( Scene, WorldPosition + Vector3.Up * 44f, TierColor );
				ApexMilesPlayer.PlayAt( "UI_InGame_Inventory_Select", WorldPosition, 0.9f );
			}
		}
		_lastHealth = _npc.Health;

		if ( !_droppedDeathBox && _npc.Health <= 0f )
		{
			_droppedDeathBox = true;
			SpawnDeathBox();
		}
	}

	private void SpawnDeathBox()
	{
		if ( !Scene.IsValid() ) return;
		var box = new GameObject( Scene, false, "r5_death_box" );
		box.WorldPosition = WorldPosition + Vector3.Up * 16f;
		box.WorldRotation = WorldRotation;
		var r = box.AddComponent<SkinnedModelRenderer>();
		var m = box.AddComponent<MountedModel>();
		m.MountName = "r5";
		m.ModelPath = "mdl/props/death_box/death_box_01.rmdl";
		m.Renderer = r;
		var col = box.AddComponent<BoxCollider>();
		col.Center = new Vector3( 0, 0, 12 );
		col.Scale = new Vector3( 30, 22, 24 );
		box.AddComponent<Rigidbody>();
		var db = box.AddComponent<ApexDeathBox>();
		db.StoredArmor = ArmorTier;
		box.Enabled = true;
	}
}

/// <summary>Interactive Apex Loot MRVN: plays real RPak animations &amp; cycles White / Blue / Purple / Gold rarity light — press E to dispense matching loot!</summary>
[Title( "Apex Loot MRVN" ), Category( "Respawn" )]
public sealed class ApexLootMrvn : Component, Component.IPressable
{
	private PointLight _screenLight;
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private string _idleClip;
	private string _activateClip;
	private string _clapClip;
	private bool _dispensed;
	private ApexLootRarity _currentRarity = ApexLootRarity.Common;

	protected override void OnStart()
	{
		_screenLight = AddComponent<PointLight>();
		_screenLight.Radius = 90f;
		_screenLight.Shadows = false;
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
	}

	private void EnsureAnim()
	{
		if ( _anim is not null || !_renderer.IsValid() || _renderer.Model is not { IsValid: true } model )
			return;
		var seqs = ModelSequences.Of( model );
		if ( seqs.All.Count == 0 ) return;
		string Pick( params string[] keys )
		{
			foreach ( var k in keys )
				if ( seqs.All.FirstOrDefault( s => s.Name.Contains( k, StringComparison.OrdinalIgnoreCase ) ) is { } found )
					return found.Name;
			return null;
		}
		_idleClip = Pick( "mrvn_lobby_s20_idle", "mrvn_loot_bounce", "idle" ) ?? seqs.All[0].Name;
		_activateClip = Pick( "mrvn_loot_activate", "mrvn_giveloot_wave", "mrvn_giveloot_gesture" );
		_clapClip = Pick( "mrvn_giveloot_clap", "mrvn_giveloot_wave" );
		var list = new List<(string, bool)> { (_idleClip, true) };
		if ( _activateClip is not null ) list.Add( (_activateClip, false) );
		if ( _clapClip is not null && _clapClip != _activateClip ) list.Add( (_clapClip, false) );
		_anim = new AnimationPlayer();
		_anim.Ensure( _renderer, list.ToArray(), _idleClip );
		_anim.Play( _idleClip );
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		_anim?.Tick();
		if ( _dispensed ) return;
		var cycle = ((int)(Time.Now * 1.4f)) % 4;
		_currentRarity = cycle switch
		{
			0 => ApexLootRarity.Common,
			1 => ApexLootRarity.Rare,
			2 => ApexLootRarity.Epic,
			_ => ApexLootRarity.Legendary
		};
		if ( _screenLight.IsValid() )
			_screenLight.LightColor = ApexAttachments.RarityColor( _currentRarity ) * 3.2f;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_dispensed;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		_dispensed ? null : new( $"Activate MRVN ({_currentRarity} Loot!)", "card_giftcard", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _dispensed ) return false;
		_dispensed = true;
		if ( _anim is not null && (_activateClip ?? _clapClip) is { } clip )
			_anim.Play( clip );
		var origin = WorldPosition + WorldRotation.Forward * 36f + Vector3.Up * 36f;
		for ( var i = -1; i <= 1; i++ )
			ApexLoot.SpawnTieredLoot( Scene, origin + WorldRotation.Right * (i * 22f), WorldRotation, _currentRarity );
		ApexEffects.SpawnExplosion( Scene, origin, ApexAttachments.RarityColor( _currentRarity ), 110f, 0.35f );
		ApexMilesPlayer.PlayAt( "Door_Lootbin_Open", WorldPosition, 0.9f );
		return true;
	}
}

/// <summary>Apex Loot Tick: chirps with Epic/Legendary glow — shoot or press E to burst open into high-tier loot!</summary>
[Title( "Apex Loot Tick" ), Category( "Respawn" )]
public sealed class ApexLootTick : Component, Component.IDamageable, Component.IPressable
{
	private ApexLootRarity _rarity;
	private PointLight _glow;
	private bool _broken;

	protected override void OnStart()
	{
		_rarity = Random.Shared.Float() < 0.35f ? ApexLootRarity.Legendary : ApexLootRarity.Epic;
		_glow = AddComponent<PointLight>();
		_glow.LightColor = ApexAttachments.RarityColor( _rarity ) * 3.5f;
		_glow.Radius = 96f;
		_glow.Shadows = false;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_broken;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( $"Crack {_rarity} Loot Tick", "star", null );
	bool IPressable.Press( IPressable.Event e ) { CrackOpen(); return true; }
	void IDamageable.OnDamage( in DamageInfo damage ) => CrackOpen();

	private void CrackOpen()
	{
		if ( _broken ) return;
		_broken = true;
		var pos = WorldPosition + Vector3.Up * 16f;
		ApexEffects.SpawnExplosion( Scene, pos, ApexAttachments.RarityColor( _rarity ), 140f, 0.4f );
		ApexMilesPlayer.PlayAt( "JumpPad_Explo", pos, 0.8f );
		for ( var i = 0; i < 3; i++ )
		{
			var rot = Rotation.FromYaw( i * 120f + Random.Shared.Float( -20f, 20f ) );
			ApexLoot.SpawnTieredLoot( Scene, pos, rot, _rarity );
		}
		GameObject.Destroy();
	}
}

public enum ApexFlyerMode { Circling, Perched, Caged }

/// <summary>
/// Live Animated Apex Legends Flyer (Circling with hanging Death Box, Perched-then-Takeoff, or Caged):
/// drives real RPak wing-flap, perch, scream, takeoff, caged-aggro, and death sequences on
/// <see cref="SkinnedModelRenderer"/> with distance throttling for 100+ FPS on Kings Canyon!
/// </summary>
[Title( "Apex Loot Flyer" ), Category( "Respawn" )]
public sealed class ApexLootFlyer : Component, Component.IDamageable
{
	[Property] public ApexFlyerMode Mode { get; set; } = ApexFlyerMode.Circling;
	[Property] public bool CarryDeathBox { get; set; } = true;
	[Property] public float CircleRadius { get; set; } = 420f;
	[Property] public float CircleSpeed { get; set; } = 0.42f;
	[Property] public bool AutoDetectPerch { get; set; }

	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private string _flapClip;
	private string _carryClip;
	private string _perchClip;
	private string _perchLookClip;
	private string _screamClip;
	private string _takeoffClip;
	private string _cagedAggroClip;
	private string _deathClip;

	private GameObject _carriedBox;
	private Vector3 _anchor;
	private float _angle;
	private float _bobPhase;
	private float _hp = 250f;
	private bool _dropped;
	private bool _dead;
	private bool _takingOff;
	private TimeSince _sinceTakeoff;
	private TimeSince _sinceDeath;
	private float _nextIdleAction;
	private float _nextFarCheck;
	private bool _sleepingFar;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		_hp = Mode == ApexFlyerMode.Caged ? 100f : 250f;
		_angle = Random.Shared.Float( 0f, MathF.Tau );
		_bobPhase = Random.Shared.Float( 0f, MathF.Tau );
		_nextIdleAction = Time.Now + Random.Shared.Float( 3f, 9f );

		if ( AutoDetectPerch && Mode != ApexFlyerMode.Caged )
		{
			// If solid ground / roof / Supply Ship deck sits directly beneath its claws, start Perched; otherwise circle overhead!
			var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 24f, WorldPosition - Vector3.Up * 150f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player" )
				.Run();
			Mode = tr.Hit ? ApexFlyerMode.Perched : ApexFlyerMode.Circling;
		}

		if ( Mode == ApexFlyerMode.Circling )
		{
			_anchor = WorldPosition + Vector3.Up * (AutoDetectPerch ? 48f : 240f);
			if ( CarryDeathBox )
				AttachCarriedDeathBox();
		}
		else
		{
			_anchor = WorldPosition;
		}
	}

	private void AttachCarriedDeathBox()
	{
		if ( _carriedBox.IsValid() || !Scene.IsValid() ) return;
		var box = new GameObject( GameObject, true, "carried_death_box" );
		box.LocalPosition = new Vector3( 0f, 0f, -34f );
		box.LocalRotation = Rotation.FromPitch( 12f );
		var r = box.AddComponent<ModelRenderer>();
		r.Model = Model.Load( "mount://r5/mdl/props/death_box/death_box_01.rmdl.vmdl" );
		r.RenderType = ModelRenderer.ShadowRenderType.Off;
		_carriedBox = box;
	}

	private void EnsureAnim()
	{
		if ( _anim is not null || !_renderer.IsValid() || _renderer.Model is not { IsValid: true } model )
			return;
		var seqs = ModelSequences.Of( model );
		if ( seqs.All.Count == 0 ) return;

		string Pick( params string[] keys )
		{
			foreach ( var k in keys )
				if ( seqs.All.FirstOrDefault( s => s.Name.Contains( k, StringComparison.OrdinalIgnoreCase ) ) is { } found )
					return found.Name;
			return null;
		}

		_flapClip = Pick( "fl_flap_cycle.rseq", "fl_flap_cycle", "fl_idle_flap_half", "flap" ) ?? seqs.All[0].Name;
		_carryClip = Pick( "fl_flap_cycle_carry_rotate_R", "fl_flap_cycle_carry", "fl_flap_cycle" ) ?? _flapClip;
		_perchClip = Pick( "fl_perched_idle_look_loop", "fl_perched_idle", "perched" ) ?? _flapClip;
		_perchLookClip = Pick( "fl_perched_idle_look", "fl_perched_feed" ) ?? _perchClip;
		_screamClip = Pick( "fl_perched_scream", "flyer_caged_aggro_01" ) ?? _perchClip;
		_takeoffClip = Pick( "fl_perched_takeoff_attacked", "fl_perched_takeoff" ) ?? _flapClip;
		_cagedAggroClip = Pick( "flyer_caged_aggro_01", "flyer_caged_aggro_02", "fl_perched_scream" ) ?? _perchClip;
		_deathClip = Mode switch
		{
			ApexFlyerMode.Caged => Pick( "flyer_caged_death", "fl_perched_death", "fl_fly_death" ),
			ApexFlyerMode.Perched => Pick( "fl_perched_death", "fl_fly_death" ),
			_ => Pick( "fl_fly_death", "fl_perched_death" )
		};

		var unique = new Dictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
		void Add( string clip, bool loop )
		{
			if ( !string.IsNullOrEmpty( clip ) && !unique.ContainsKey( clip ) )
				unique[clip] = loop;
		}
		Add( _flapClip, true );
		Add( _carryClip, true );
		Add( _perchClip, true );
		Add( _perchLookClip, false );
		Add( _screamClip, false );
		Add( _takeoffClip, false );
		Add( _cagedAggroClip, false );
		Add( _deathClip, false );

		var startClip = Mode switch
		{
			ApexFlyerMode.Caged => _perchClip,
			ApexFlyerMode.Perched => _perchClip,
			_ => CarryDeathBox ? _carryClip : _flapClip
		};
		_anim = new AnimationPlayer();
		_anim.Ensure( _renderer, unique.Select( kv => (kv.Key, kv.Value) ).ToArray(), startClip );
		_anim.Play( startClip );
		_renderer.PlaybackRate = Random.Shared.Float( 0.90f, 1.12f );
	}

	protected override void OnUpdate()
	{
		if ( _dead )
		{
			if ( Mode == ApexFlyerMode.Circling )
				WorldPosition -= Vector3.Up * (260f * Time.Delta);
			if ( _sinceDeath > 2.4f )
				GameObject.Destroy();
			return;
		}

		// Distance-aware throttling so 107 flyers on Kings Canyon cost almost zero CPU/GPU!
		var cam = Scene?.Camera;
		if ( cam.IsValid() )
		{
			if ( _sleepingFar && Time.Now < _nextFarCheck )
				return;
			var distSq = WorldPosition.DistanceSquared( cam.WorldPosition );
			if ( distSq > 9500f * 9500f )
			{
				_sleepingFar = true;
				if ( _renderer.IsValid() ) _renderer.LowDetailAnimation = true;
				_nextFarCheck = Time.Now + 0.65f + (GetHashCode() & 31) * 0.02f;
				return;
			}
			_sleepingFar = false;
			if ( _renderer.IsValid() )
				_renderer.LowDetailAnimation = distSq > 2600f * 2600f;
		}

		EnsureAnim();

		if ( _takingOff )
		{
			WorldPosition += (Vector3.Up * 165f + WorldRotation.Forward * 190f) * Time.Delta;
			if ( _sinceTakeoff > 1.35f )
			{
				_takingOff = false;
				Mode = ApexFlyerMode.Circling;
				_anchor = WorldPosition + Vector3.Up * 120f;
				_anim?.Play( CarryDeathBox && !_dropped ? _carryClip : _flapClip );
			}
			return;
		}

		if ( Mode == ApexFlyerMode.Circling )
		{
			_angle += Time.Delta * CircleSpeed;
			var next = _anchor + new Vector3(
				MathF.Cos( _angle ) * CircleRadius,
				MathF.Sin( _angle ) * CircleRadius,
				MathF.Sin( _angle * 2f + _bobPhase ) * 36f );
			var dir = (next - WorldPosition).Normal;
			if ( dir.LengthSquared > 0.001f )
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( dir ), Math.Clamp( Time.Delta * 4f, 0f, 1f ) );
			WorldPosition = next;
		}
		else if ( Mode == ApexFlyerMode.Perched )
		{
			// Exact sh_flyers.gnut constant: FLYER_PERCHED_APPROACH_DISTANCE_THRESHOLD = 1024!
			if ( cam.IsValid() && WorldPosition.DistanceSquared( cam.WorldPosition ) < 1024f * 1024f )
			{
				StartTakeoff();
				return;
			}
			if ( Time.Now >= _nextIdleAction )
			{
				_nextIdleAction = Time.Now + Random.Shared.Float( 4f, 10f );
				_anim?.Play( Random.Shared.Float() < 0.35f ? _screamClip : _perchLookClip );
			}
		}
		else if ( Mode == ApexFlyerMode.Caged )
		{
			// Authentic sh_flyers.gnut Caged Flyer state machine: IDLE -> CAUTIOUS (<=900u) -> ANGRY (<=275u or damaged, 10s)!
			var distSq = cam.IsValid() ? WorldPosition.DistanceSquared( cam.WorldPosition ) : float.MaxValue;
			var angry = distSq < 275f * 275f || (_cagedDamagedAgo < 10f);
			var cautious = distSq < 900f * 900f;
			if ( Time.Now >= _nextIdleAction )
			{
				_nextIdleAction = Time.Now + (angry ? Random.Shared.Float( 1.6f, 3.0f ) : Random.Shared.Float( 3.5f, 7.5f ));
				if ( angry )
				{
					_anim?.Play( _cagedAggroClip );
					ApexMilesPlayer.PlayAt( "AI_Flyer_AttackScream_Cage_3P", WorldPosition, 0.85f );
				}
				else
				{
					_anim?.Play( cautious ? _screamClip : _perchLookClip );
				}
			}
		}
	}

	private TimeSince _sinceFirstHit = 10f;
	private TimeSince _cagedDamagedAgo = 20f;
	private int _recentHits;

	private void StartTakeoff()
	{
		if ( _takingOff || _dead || Mode == ApexFlyerMode.Caged ) return;
		_takingOff = true;
		_sinceTakeoff = 0;
		_anim?.Play( _takeoffClip );
		ApexMilesPlayer.PlayAt( "AI_Flyer_StartToFlyScream_3P", WorldPosition, 0.85f );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _dead ) return;
		_hp -= damage.Damage;

		if ( Mode == ApexFlyerMode.Caged )
		{
			_cagedDamagedAgo = 0;
			_anim?.Play( _cagedAggroClip );
			ApexMilesPlayer.PlayAt( "AI_Flyer_AttackScream_Cage_3P", WorldPosition, 0.95f );
		}
		else
		{
			if ( Mode == ApexFlyerMode.Perched && !_takingOff )
				StartTakeoff();

			// Exact sh_flyers.gnut 2-shot Death Box drop window (TIME_BEFORE_FLYER_DROPS_LOOT = 3.0s):
			// Hit 1 startles the flyer; a 2nd hit within 3.0s (or lethal/heavy hit >= 60 dmg) drops the Death Box!
			if ( _sinceFirstHit > 3.0f )
			{
				_recentHits = 1;
				_sinceFirstHit = 0;
			}
			else
			{
				_recentHits++;
			}

			if ( !_dropped && (_recentHits >= 2 || damage.Damage >= 60f || _hp <= 0f) )
			{
				DropDeathBox();
			}
		}

		if ( _hp <= 0f )
		{
			_dead = true;
			_sinceDeath = 0;
			if ( _anim is not null && !string.IsNullOrEmpty( _deathClip ) )
				_anim.Play( _deathClip );
			ApexMilesPlayer.PlayAt( "Flyer_Cage_Vocal_DeathScream", WorldPosition, 0.95f );
			ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.85f, 0.35f, 0.2f ), 110f, 0.35f );
		}
	}

	private void DropDeathBox()
	{
		_dropped = true;
		if ( _carriedBox.IsValid() )
			_carriedBox.Destroy();

		// Exact sh_flyers.gnut loot rarity probabilities: 2% Legendary, 38% Epic, 60% Rare!
		var roll = Random.Shared.Float();
		var tier = roll < 0.02f ? ApexArmorTier.Legendary : (roll < 0.40f ? ApexArmorTier.Epic : ApexArmorTier.Rare);
		var lootRarity = tier == ApexArmorTier.Legendary ? ApexLootRarity.Legendary : (tier == ApexArmorTier.Epic ? ApexLootRarity.Epic : ApexLootRarity.Rare);

		var box = new GameObject( Scene, false, "r5_flyer_death_box" );
		box.WorldPosition = WorldPosition - Vector3.Up * 30f;
		var r = box.AddComponent<SkinnedModelRenderer>();
		var m = box.AddComponent<MountedModel>();
		m.MountName = "r5";
		m.ModelPath = "mdl/props/death_box/death_box_01.rmdl";
		m.Renderer = r;
		var c = box.AddComponent<BoxCollider>();
		c.Center = new Vector3( 0, 0, 12 );
		c.Scale = new Vector3( 30, 22, 24 );
		box.AddComponent<Rigidbody>();
		box.AddComponent<ApexDeathBox>().StoredArmor = tier;
		box.Enabled = true;

		// Spawn official P_loot_flyer rarity burst + tiered loot!
		var fxGo = new GameObject( Scene, true, "flyer_drop_fx" );
		fxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		fxGo.WorldPosition = WorldPosition - Vector3.Up * 20f;
		var fx = fxGo.AddComponent<ApexVfxPlayer>();
		fx.EffectName = "P_loot_flyer";
		fx.Loop = false;

		ApexLoot.SpawnTieredLoot( Scene, WorldPosition - Vector3.Up * 36f, Rotation.Identity, lootRarity );
		ApexMilesPlayer.PlayAt( "AI_Flyer_AttackScream_3P", WorldPosition, 0.9f );
		if ( Mode == ApexFlyerMode.Circling )
			_anim?.Play( _flapClip );
	}
}

/// <summary>
/// Map Prowler Den / Hatch (World's Edge Bloodhound Trials &amp; Storm Point wildlife dens, matching <c>_ai_prowler_den.gnut</c>):
/// activates when a player approaches within <see cref="TriggerRadius"/> and spawns a pack of aggressive Prowlers.
/// </summary>
[Title( "Apex Prowler Den" ), Category( "Respawn" )]
public sealed class ApexProwlerDen : Component
{
	[Property] public float TriggerRadius { get; set; } = 680f;
	[Property] public int PackSize { get; set; } = 2;
	[Property] public float RespawnCooldown { get; set; } = 60f;

	private TimeSince _sinceSpawn = 100f;
	private bool _hasSpawned;

	protected override void OnUpdate()
	{
		if ( _hasSpawned && _sinceSpawn < RespawnCooldown ) return;
		var local = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && !p.IsProxy );
		if ( !local.IsValid() ) return;
		if ( Vector3.DistanceBetween( local.WorldPosition, WorldPosition ) > TriggerRadius ) return;

		_hasSpawned = true;
		_sinceSpawn = 0;

		if ( GameObject.GetPrefab( "mount://r5/npc/prowler.prefab" ) is not { } prefab ) return;
		for ( var i = 0; i < PackSize; i++ )
		{
			var offset = WorldRotation.Forward * (55f + i * 38f) + WorldRotation.Right * ((i % 2 == 0 ? 1f : -1f) * 28f) + Vector3.Up * 12f;
			prefab.Clone( WorldPosition + offset, WorldRotation );
		}
		ApexMilesPlayer.PlayAt( "Prowler_Vocal_Taunt_Howl", WorldPosition, 0.95f );
	}
}

/// <summary>
/// Interactive Storm Point Spider Egg (<c>_ai_spider_egg.gnut</c>): shooting it cracks the egg open,
/// releases 2 aggressive Jungle Spiders, and drops tiered Apex loot!
/// </summary>
[Title( "Apex Spider Egg" ), Category( "Respawn" )]
public sealed class ApexSpiderEgg : Component, Component.IDamageable
{
	[Property] public float Health { get; set; } = 40f;
	private bool _hatched;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _hatched ) return;
		Health -= damage.Damage;
		if ( Health > 0f )
		{
			ApexEffects.SpawnImpact( Scene, damage.Position == Vector3.Zero ? WorldPosition + Vector3.Up * 16f : damage.Position, Vector3.Up, ApexAmmoTheme.Energy );
			return;
		}
		Hatch();
	}

	private void Hatch()
	{
		_hatched = true;
		ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * 16f, new Color( 0.45f, 0.95f, 0.25f ), 80f, 0.25f );
		ApexMilesPlayer.PlayAt( "Lootbin_Spider_Spawn", WorldPosition, 0.9f );

		if ( GameObject.GetPrefab( "mount://r5/npc/spider.prefab" ) is { } prefab )
		{
			for ( var i = 0; i < 2; i++ )
			{
				var angle = i * MathF.PI + Random.Shared.Float( -0.4f, 0.4f );
				var pos = WorldPosition + new Vector3( MathF.Cos( angle ) * 34f, MathF.Sin( angle ) * 34f, 8f );
				prefab.Clone( pos, Rotation.FromYaw( angle * (180f / MathF.PI) ) );
			}
		}
		ApexLoot.SpawnTieredLoot( Scene, WorldPosition + Vector3.Up * 14f, Rotation.Identity, ApexLootRarity.Rare );
		GameObject.Destroy();
	}
}

/// <summary>
/// Colossal Kings Canyon Leviathan (Moyai) ambient creature: plays real RPak idle/lookup sequences when mounted
/// and adds subtle organic breathing/head-sway motion so the iconic island giants never appear frozen.
/// </summary>
[Title( "Apex Leviathan" ), Category( "Respawn" )]
public sealed class ApexLeviathan : Component
{
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private Vector3 _basePos;
	private Rotation _baseRot;
	private float _phase;
	private bool _hasAnim;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		_basePos = WorldPosition;
		_baseRot = WorldRotation;
		_phase = Random.Shared.Float( 0f, MathF.Tau );
		if ( _renderer.IsValid() && _renderer.Model is { IsValid: true } model )
		{
			var seqs = ModelSequences.Of( model );
			if ( seqs.All.Count > 0 )
			{
				var idle = seqs.All.FirstOrDefault( s => s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )?.Name ?? seqs.All[0].Name;
				_anim = new AnimationPlayer();
				_anim.Ensure( _renderer, [(idle, true)], idle );
				_anim.Play( idle );
				_hasAnim = true;
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( _hasAnim ) return;
		// Gentle colossal ocean-giants breathing & sway when map-pak animation clips aren't globally mounted.
		var t = Time.Now * 0.22f + _phase;
		WorldPosition = _basePos + new Vector3( 0f, 0f, MathF.Sin( t ) * 32f );
		WorldRotation = _baseRot * Rotation.From( MathF.Sin( t * 0.6f ) * 0.7f, MathF.Cos( t * 0.4f ) * 1.1f, MathF.Sin( t * 0.5f ) * 0.45f );
	}
}

/// <summary>Spawns a mounted Apex Legends NPC prefab cleanly at runtime on scene start (never inside SceneLoader.BuildScene).</summary>
[Title( "Apex NPC Spawner" ), Category( "Respawn" )]
public sealed class ApexNpcSpawner : Component
{
	[Property] public string PrefabName { get; set; } = "dummie_combat";
	private bool _spawned;

	protected override void OnStart()
	{
		if ( _spawned || string.IsNullOrEmpty( PrefabName ) ) return;
		_spawned = true;
		if ( GameObject.GetPrefab( $"mount://r5/npc/{PrefabName}.prefab" ) is { } prefab )
			prefab.Clone( WorldPosition, WorldRotation );
	}
}
