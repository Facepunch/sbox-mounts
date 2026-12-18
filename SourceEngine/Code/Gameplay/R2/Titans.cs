using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's titans. BT-7274 is npc_titan_buddy (scripts/aisettings, over npc_titan) with titan_buddy.set's numbers,
/// which the game gives an NPC titan in place of its aisettings Health (_ai_spawn_content's SetMaxHealth): 9000 health,
/// a 1000 shield it starts with and 2500 more health once doomed, HULL_TITAN (titan_base.set's 120 x 120 x 235 stand
/// hull, eyes at 185), a 180 degree combat field of view, and the walk and run of its clips (274 and 474). The campaign
/// arms him with the XO-16 shorty (sp/_sp_loadouts.nut), its stats the mp_titanweapon_xo16 it #bases: 12 rounds a second,
/// 100 damage near, 50 far, 120 to titans, 30 to a clip, a 2.6 second reload, NPC bursts of 20 to 25 with 0.5 to 1.5
/// seconds between, engaging from 100 to 3000; at SetTitanProficiency's VERYGOOD for the buddy (3.1 of the average 5.0
/// spread). Militia, and so the player's ally; he follows the player as SetupAutoTitan has an auto-titan do, at the
/// campaign's 500 follow tolerance, and pressing him toggles it as the pet titan modes do. See <see cref="Titan"/>.
/// The IMC's titans are the campaign's loadouts on their chassis (Ion, Tone, Monarch; Scorch, Legion; Northstar, Ronin)
/// with their main guns, as henchman titans or as the Apex Predators' boss titans (see <see cref="EnemyTitan"/>).
/// </summary>
[Library]
public static class Titans
{
	const string Xo16 = "mp_titanweapon_xo16_shorty";
	const string Xo16View = "models/weapons/titan_xo16_shorty/atpov_xo16shorty.mdl";
	const string Xo16World = "models/weapons/titan_xo16_shorty/w_xo16shorty.mdl";
	/// <summary>
	/// The viewmodel mp_titanweapon_xo16 names, which the game doesn't ship: the shorty #bases that script for its stats, and
	/// the mount files it under this model. The shorty's own models are also Monarch's (mp_titanweapon_xo16_vanguard).
	/// </summary>
	const string Xo16BaseView = "models/weapons/xotbr16/atpov_xotbr16.mdl";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		// No title: a titan's gun, not one for the weapons list.
		foreach ( var part in EntityPrefab.WeaponSet<Firearm>( "r2", WeaponBucket.Primary, Xo16, null, Xo16World, Xo16View, w =>
		{
			w.DisplayName = "XO-16";
			w.CanCancelReload = false;
			if ( (Sandbox.Mounting.Directory.Get( "r2" ) as SourceGameMount)?.FindWeaponScript( Xo16View, Xo16World, Xo16BaseView, "mp_titanweapon_xo16" ) is WeaponScriptData script )
				Weapons.Configure( w, script );
		}, v =>
		{
			v.WeaponClass = "mp_titanweapon_xo16";
			// A titan's gun has no Source gloves to swap: its hands are the arms below.
			v.ReplaceHands = false;
			// Inside BT, the gun is on BT's own first-person arms (titan_buddy.set's armsmodel).
			Weapons.AddArms( v, "models/weapons/arms/buddypov.mdl" );
		}, fallback: Xo16BaseView, worldEffects: true ) )
			yield return part;

		yield return new( "r2", EntityKind.Npc, "bt", "BT-7274", "models/titans/buddy/titan_buddy.mdl", "bt_casual_idle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CombatNpc>();
				p.Navigation( radius: 60, height: 235, run: 474, walk: 274 );
				// Nothing shoves a titan (physicsPushMassLimit); a pushable hull this size also trips on every kerb into a knockdown.
				p.Root.GetComponent<DoorNavigation>( true ).MovementMode = NavigationLayer.MovementModes.Kinematic;
				p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 180;
				npc.Faction = Factions.Ally;
				npc.HostileTo = [Factions.Monster];
				npc.Health = 9000;
				npc.EyeHeight = 185;
				npc.AimSpreadScale = 3.1f / 5.0f;
				npc.FollowDistance = 500;
				// PainOnRepeatDamageThreshold 3000 over RepeatDamageTimeInterval 3.
				npc.PainThreshold = 3000;
				npc.PainWindow = 3;
				p.Root.Tags.Add( "titan" );
				p.Root.AddComponent<Titan>();
				p.Root.AddComponent<TitanAnimator>();
				p.Box( 120, 235 );
				if ( p.WeaponChoices( Xo16 ).Count > 0 )
					npc.Weapon = p.Equip( Xo16 );
			}
		};

		foreach ( var gun in Guns )
			foreach ( var part in EntityPrefab.WeaponSet<Firearm>( "r2", WeaponBucket.Primary, gun.Name, null, gun.World, gun.View, w =>
			{
				w.DisplayName = gun.Title;
				w.CanCancelReload = false;
				if ( (Sandbox.Mounting.Directory.Get( "r2" ) as SourceGameMount)?.FindWeaponScript( gun.View, gun.World, null, gun.Name ) is WeaponScriptData script )
					Weapons.Configure( w, script );
			}, v =>
			{
				v.WeaponClass = gun.Name;
				v.ReplaceHands = false;
			}, worldEffects: true ) )
				yield return part;

		foreach ( var kit in Kits )
			yield return EnemyTitan( kit, null );
		foreach ( var boss in Bosses )
			yield return EnemyTitan( Kits.First( x => x.Name == boss.Kit ), boss.Name );
	}

	/// <summary>The enemy titans' main guns (titan_properties' primary for each loadout), stats from their weapon scripts.</summary>
	static readonly (string Name, string Title, string World, string View)[] Guns =
	[
		("mp_titanweapon_particle_accelerator", "Splitter Rifle", "models/weapons/titan_particle_accelerator/w_titan_particle_accelerator.mdl", "models/weapons/titan_particle_accelerator/atpov_titan_particle_accelerator.mdl"),
		("mp_titanweapon_sticky_40mm", "40mm Tracker Cannon", "models/weapons/thr_40mm/w_thr_40mm.mdl", "models/weapons/thr_40mm/atpov_thr_40mm.mdl"),
		("mp_titanweapon_xo16_vanguard", "XO-16", Xo16World, Xo16View),
		("mp_titanweapon_meteor", "T-203 Thermite Launcher", "models/weapons/titan_thermite_launcher/w_titan_thermite_launcher.mdl", "models/weapons/titan_thermite_launcher/atpov_titan_thermite_launcher.mdl"),
		("mp_titanweapon_predator_cannon", "Predator Cannon", "models/weapons/titan_predator/w_titan_predator.mdl", "models/weapons/titan_predator/atpov_titan_predator.mdl"),
		("mp_titanweapon_sniper", "Plasma Railgun", "models/weapons/titan_sniper_rifle/w_titan_sniper_rifle.mdl", "models/weapons/atpov_titan_sniper_rifle/atpov_titan_sniper_rifle.mdl"),
		("mp_titanweapon_leadwall", "Leadwall", "models/weapons/titan_triple_threat/w_titan_triple_threat.mdl", "models/weapons/titan_triple_threat/atpov_titan_triple_threat.mdl"),
	];

	/// <summary>
	/// A chassis' single-player numbers (titan_atlas/ogre/stryder.set [$sp]): health, shield, doomed health and the health of
	/// one bar segment.
	/// </summary>
	readonly record struct Chassis( float Health, float Shield, float Doomed, float Segment );

	static readonly Chassis Atlas = new( 9000, 2500, 4000, 1500 ), Ogre = new( 10500, 2500, 4000, 1500 ), Stryder = new( 7500, 2500, 4000, 1500 );

	/// <summary>An IMC titan loadout: its aisettings, model, gun, chassis and footstep_type, as the campaign's levels place them.</summary>
	readonly record struct Kit( string Name, string Title, string Model, string Gun, Chassis Chassis, string Footsteps, float Pain,
		TitanOrdnance Ordnance, TitanDefense Defense, Vector2 OrdnanceRange, Vector2 OrdnanceRest );

	static readonly Kit[] Kits =
	[
		// Ordnance ranges and rests are the offhand scripts' npc_min/max_range and npc_rest_time_between_bursts. The power shot
		// and the arc wave have none: Legion's is given the predator cannon's reach, Ronin's the Leadwall's.
		new( "titan_ion", "Ion", "models/titans/medium/sp_titan_medium_ajax.mdl", "mp_titanweapon_particle_accelerator", Atlas, "ion", 3400,
			TitanOrdnance.LaserShot, TitanDefense.Vortex, new( 0, 3000 ), new( 8, 14 ) ),
		new( "titan_tone", "Tone", "models/titans/medium/sp_titan_medium_wraith.mdl", "mp_titanweapon_sticky_40mm", Atlas, "tone", 3400,
			TitanOrdnance.TrackerRockets, TitanDefense.ParticleWall, new( 0, 7000 ), new( 9, 12 ) ),
		new( "titan_monarch", "Monarch", "models/titans/medium/titan_medium_vanguard.mdl", "mp_titanweapon_xo16_vanguard", Atlas, "atlas", 3400,
			TitanOrdnance.Salvo, TitanDefense.None, new( 300, 3000 ), new( 8, 10 ) ),
		new( "titan_scorch", "Scorch", "models/titans/heavy/sp_titan_heavy_ogre.mdl", "mp_titanweapon_meteor", Ogre, "scorch", 3000,
			TitanOrdnance.FlameWall, TitanDefense.HeatShield, new( 300, 1500 ), new( 12, 16 ) ),
		new( "titan_legion", "Legion", "models/titans/heavy/sp_titan_heavy_deadbolt.mdl", "mp_titanweapon_predator_cannon", Ogre, "legion", 3000,
			TitanOrdnance.PowerShot, TitanDefense.GunShield, new( 0, 8000 ), new( 10, 15 ) ),
		new( "titan_northstar", "Northstar", "models/titans/light/sp_titan_light_raptor.mdl", "mp_titanweapon_sniper", Stryder, "northstar", 3000,
			TitanOrdnance.ClusterMissile, TitanDefense.None, new( 600, 3000 ), new( 9, 14 ) ),
		new( "titan_ronin", "Ronin", "models/titans/light/sp_titan_light_locust.mdl", "mp_titanweapon_leadwall", Stryder, "ronin", 3000,
			TitanOrdnance.ArcWave, TitanDefense.SwordBlock, new( 0, 1500 ), new( 8, 12 ) ),
	];

	/// <summary>The Apex Predators' titans (datatable/titan_bosses), each on the loadout their level gives them.</summary>
	static readonly (string Name, string Kit)[] Bosses =
	[
		("Kane", "titan_scorch"), ("Ash", "titan_ronin"), ("Richter", "titan_tone"), ("Viper", "titan_northstar"), ("Slone", "titan_ion"),
	];

	/// <summary>
	/// An IMC titan as _ai_boss_titan sets one up. A henchman titan (TitanType 1, the campaign's rank and file) loses its shield
	/// and doomed state and keeps all but two segments of its chassis' health (MakeMidHealthTitan). A boss (TitanType 2,
	/// TITAN_MERC) keeps its full health, shield and doomed state, in its model's boss skin (SetSkin( 1 )).
	/// </summary>
	static EntityDefinition EnemyTitan( Kit kit, string boss ) => new( "r2", EntityKind.Npc,
		boss is null ? kit.Name : $"titan_boss_{boss.ToLowerInvariant()}", boss is null ? $"IMC {kit.Title}" : $"{boss} ({kit.Title})", kit.Model, "idle_alert" )
	{
		Build = p =>
		{
			var npc = p.Npc<CombatNpc>();
			if ( boss is not null )
				p.Renderer.MaterialGroup = "Skin 1";
			p.Navigation( radius: 60, height: 235 );
			p.Root.GetComponent<DoorNavigation>( true ).MovementMode = NavigationLayer.MovementModes.Kinematic;
			p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 180;
			npc.Faction = Factions.Enemy;
			npc.HostileTo = [Factions.Monster];
			var chassis = kit.Chassis;
			npc.Health = boss is null ? (MathF.Floor( chassis.Health / chassis.Segment ) - 2) * chassis.Segment : chassis.Health;
			npc.EyeHeight = 185;
			npc.PainThreshold = kit.Pain;
			npc.PainWindow = 3;
			p.Root.Tags.Add( "titan" );
			var titan = p.Root.AddComponent<Titan>();
			titan.MaxShield = boss is null ? 0 : chassis.Shield;
			titan.DoomedHealth = boss is null ? 0 : chassis.Doomed;
			titan.Voice = null;
			titan.FootstepType = kit.Footsteps;
			titan.Ordnance = kit.Ordnance;
			titan.Defense = kit.Defense;
			titan.SalvoRange = kit.OrdnanceRange;
			titan.SalvoRest = kit.OrdnanceRest;
			p.Root.AddComponent<TitanAnimator>();
			// Its glowing weak points (the "hitpoints" body group) stay hidden, as HideCrit leaves them.
			p.Root.AddComponent<HideCrit>();
			var chatter = p.Root.AddComponent<TitanChatter>();
			chatter.Character = boss ?? "Generic";
			chatter.Segment = chassis.Segment;
			p.Box( 120, 235 );
			if ( p.WeaponChoices( kit.Gun ).Count > 0 )
				npc.Weapon = p.Equip( kit.Gun );
		}
	};

	/// <summary>The sequences of an activity that need no modifier (the sword variants need the sword), as SelectWeightedSequence picks among.</summary>
	internal static string[] Variants( Model model, ModelSequences sequences, string activity ) => sequences.All
		.Where( x => !x.Delta && x.Activity == activity && x.ActivityModifiers is not { Length: > 0 } && model.AnimationClips().ContainsKey( x.Name ) )
		.Select( x => x.Name ).ToArray();

	/// <summary>One of the variants, at random by their weights.</summary>
	internal static string Pick( Model model, string activity )
	{
		var sequences = ModelSequences.Of( model );
		var choices = Variants( model, sequences, activity ).Select( sequences.Get ).ToArray();
		var roll = Game.Random.Float( 0, choices.Sum( x => Math.Max( x.ActivityWeight, 1 ) ) );
		foreach ( var choice in choices )
			if ( (roll -= Math.Max( choice.ActivityWeight, 1 )) <= 0 )
				return choice.Name;
		return choices.LastOrDefault()?.Name;
	}

	internal static readonly string[] Actions = ["ACT_DODGE_LEFT", "ACT_DODGE_RIGHT", "ACT_DODGE_FORWARD", "ACT_MELEE_ATTACK1", "ACT_MELEE_HIGH",
		"ACT_MELEE_LEFT", "ACT_MELEE_RIGHT", "ACT_MELEE_BACK", "ACT_RANGE_ATTACK2", "ACT_BIG_FLINCH",
		.. new[] { 45, 90, 135, 180 }.SelectMany( a => new[] { $"ACT_{a}_LEFT", $"ACT_{a}_RIGHT", $"ACT_{a}_LEFT_NONCOMBAT", $"ACT_{a}_RIGHT_NONCOMBAT" } )];
}

/// <summary>
/// What makes a <see cref="CombatNpc"/> a titan, from npc_titan's aisettings, titan_buddy.set and the campaign's scripts.
/// <para>
/// Health: the soul's shield takes hits first and the rest carries on to health (ShieldModifyDamage), with
/// titan_energyshield_down_3P as it breaks. It regenerates as the campaign does (titan_shield_regen 1 in the solo playlist):
/// a hit of 70 or more (TITAN_REGEN_MIN_DAMAGE [SP]) or from a titan weapon (DF_STOPS_TITAN_REGEN) holds it off for 1 to
/// titan_regen_delay (6) seconds by its size (CalculateNextRegenTime's GraphCapped from 100 to 1000), a smaller one for half
/// a second, then it refills in TITAN_SHIELD_REGEN_TIME [SP], 2 seconds. A pilot gun that needs a critical hit against
/// titan armour (titanarmor_critical_hit_required) only wears the shield down. The killing blow dooms it instead
/// (HandleKillshot): infinite_doomed_state leaves it 2500 health that doesn't drain, a quarter second without damage
/// (TITAN_DOOMED_INVUL_TIME), no more shield, and its hit_data body groups break one by one over 4 seconds (DoomTitan).
/// Dying it blows up (PlayTitanDeathFx: xo_exp_death at exp_torso_main, titan_death_explode), its plates blown off
/// (GibTitan blanks every hit_data group) as it plays ACT_DIE_INSTANT_STANDING (the "instant" death package).
/// </para>
/// <para>
/// Fighting: a pilot's auto-titan runs behavior_mp_auto_titan, BT on his own behavior_titan_buddy (their selectors are in
/// <see cref="Plan"/>). SelectSchedule_StrafeDodge, a sidestep (ACT_DODGE_LEFT or RIGHT, along the clip's own motion, to the
/// side that's clear) once its shield has fallen by more than StrafeDodgeDamage (800) since it last looked;
/// SelectSchedule_ForwardDodge, a dash at an enemy farther than the buddy's dodgeForwardThreshold (2500); both count against
/// maxDodgePerPeriod (2), which starts again dodgePeriod (8 seconds) after the period's first dodge. SelectSchedule_MeleeAttack within MeleeRange
/// (200) every meleeInterval (2 seconds): ACT_MELEE_ATTACK1, _HIGH for an enemy above, _LEFT, _RIGHT or _BACK by where it
/// stands, striking at the clip's AE_NPC_RADIUS_HIT or AE_NPC_CHARGE_HIT everyone hostile within MeleeDamageRadius (120) on
/// that side for MeleeDamageMin to Max (150 to 300; 500 to 600 against heavy armour), throwing them (MeleeDamageForce with its
/// 0.5 upward bias). SelectSchedule_RangeAttack2, the rocket salvo (mp_titanweapon_salvo_rockets) between its npc_min_range
/// and npc_max_range (300 to 3000) and npc_rest_time_between_bursts (8 to 10 seconds) apart: ACT_RANGE_ATTACK2, and at its
/// AE_GRENADE_THROW 12 rockets [SP] at 12 a second from the shoulder pods (<see cref="SalvoRocket"/>). SelectSchedule_CircleStrafe,
/// steps round a near enemy (<see cref="TitanStrafe"/>). The rest is the shared combat NPC's: shooting in bursts, closing in,
/// backing off inside the XO-16's 100. A titan crushes what it treads on (<see cref="UpdateFootsteps"/>).
/// </para>
/// <para>
/// Voice: on a new enemy it sees, the auto-titan's engage lines (AutoTitanChangedEnemy): diag_gs_titanBt_autoEngageGrunt for
/// a grunt, _autoEngageTitan or _autoEngageTitans; the same line again only after 28 seconds and any after 7 (AutoTitanShouldSpeak).
/// </para>
/// </summary>
[Title( "Titanfall 2 Titan" )]
[Category( "Titanfall 2" )]
public sealed partial class Titan : Component, INpcPart, Component.IDamageable.IEvents, Component.IPressable
{
	const float ShieldRegenTime = 2;
	const float RegenMinDamage = 70;
	const float RegenMinDelay = 0.5f;
	const float DoomedInvulnerable = 0.25f;
	const float DoomBreakTime = 4;
	static readonly string[] HitData = ["hip", "front", "torso", "left_arm", "right_arm", "left_leg", "right_leg", "hatch", "back"];

	[Property, Group( "Health" )] public float MaxShield { get; set; } = 1000;
	[Property, Group( "Health" )] public float DoomedHealth { get; set; } = 2500;
	[Property, Group( "Health" )] public float ShieldRegenDelay { get; set; } = 6;

	[Property, Group( "Dodge" )] public float StrafeDodgeDamage { get; set; } = 800;
	[Property, Group( "Dodge" )] public float ForwardDodgeDistance { get; set; } = 2500;
	[Property, Group( "Dodge" )] public int MaxDodges { get; set; } = 2;
	[Property, Group( "Dodge" )] public float DodgePeriod { get; set; } = 8;

	[Property, Group( "Melee" )] public float MeleeRange { get; set; } = 200;
	[Property, Group( "Melee" )] public float MeleeRadius { get; set; } = 120;
	[Property, Group( "Melee" )] public float MeleeInterval { get; set; } = 2;
	[Property, Group( "Melee" )] public Vector2 MeleeDamage { get; set; } = new( 150, 300 );
	[Property, Group( "Melee" )] public Vector2 MeleeHeavyDamage { get; set; } = new( 500, 600 );

	[Property, Group( "Salvo" )] public Vector2 SalvoRange { get; set; } = new( 300, 3000 );
	[Property, Group( "Salvo" )] public Vector2 SalvoRest { get; set; } = new( 8, 10 );
	[Property, Group( "Salvo" )] public int SalvoRockets { get; set; } = 12;
	[Property, Group( "Salvo" )] public float SalvoRate { get; set; } = 12;

	/// <summary>SetFollowGoalCombatTolerance [SP]: how far from its pilot an auto-titan fights before it follows again.</summary>
	[Property, Group( "Behaviour" )] public float FollowCombatTolerance { get; set; } = 1200;
	[Property, Group( "Behaviour" )] public float CircleStrafeDistance { get; set; } = 1000;
	[Property, Group( "Behaviour" )] public float CircleStrafeAngle { get; set; } = 20;

	// npc_titan's evasive and aggressive combat ([$sp] where it differs).
	const float EvasiveShieldFraction = 0.8f, EvasiveTotalDiff = 0.2f, EvasiveRateDiff = -200, AggressiveTotalDiff = 0.3f, AggressiveRateDiff = 100;
	// npc_titan's titan_footstep_damage_*, and sh_consts' TITAN_FOOTSTEP_DAMAGE and _WAIT.
	const float FootstepDamage = 350, FootstepWait = 1, FootstepDistance = 150, FootstepMinSpeed = 50, FootstepHeight = 0.15f;

	/// <summary>The engage lines' prefix: diag_gs_titan + the titan's TITAN_OS_VOICE_PACK name; none for an enemy titan.</summary>
	[Property] public string Voice { get; set; } = "diag_gs_titanBt";

	/// <summary>The aisettings footstep_type its footfalls are named by (buddy_jog_concrete_3p, tone_sprint_default_3p...).</summary>
	[Property] public string FootstepType { get; set; } = "buddy";

	[Sync( SyncFlags.FromHost )] public float Shield { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] public bool Doomed { get; private set; }

	CombatNpc _npc;
	internal CombatNpc Npc => _npc.IsValid() ? _npc : _npc = GetComponent<CombatNpc>();

	TimeUntil _regen;
	bool _dooming;
	TimeSince _doomed;
	readonly List<(string Part, TimeUntil At)> _breaks = [];

	float _shieldLost;
	/// <summary>Health and shield gained a second, the way it's going: negative as it takes damage, back to 0 within a second or two.</summary>
	float _healthRate;
	int _dodges;
	TimeSince _firstDodge;
	int _strafeSteps;
	bool _strafeRight;
	Vector3 _stepFrom;
	TimeSince _sinceStep;
	readonly Dictionary<GameObject, TimeSince> _stepped = [];
	readonly TitanStrafe _strafe = new();
	readonly TitanRegroup _regroup = new();
	readonly TitanFollow _follow = new();
	TimeSince _sinceMelee = 100;
	TimeUntil _salvoAllowed;
	int _salvoLeft;
	int _salvoShot;
	TimeUntil _nextRocket;
	GameObject _salvoTarget;
	Vector3 _salvoAim;
	TimeSince _sinceCheck;
	bool _followed;
	GameObject _enemy;

	static TimeSince _sinceLine = 100;
	static string _lastLine;

	/// <summary>The move under way: its clip, what it faces, where it travels and how fast, and what it does at its events.</summary>
	sealed record Act( string Clip, GameObject Face, Vector3? Destination, float Speed, Func<SourceModelSequenceData.Event, bool> Release, Action Done = null )
	{
		/// <summary>Degrees turned on the spot over the clip.</summary>
		public float Turn { get; init; }
		/// <summary>Run as the move starts.</summary>
		public Action Started { get; init; }
	}
	Act _act;
	readonly TitanBusy _busy = new();
	float _actYaw;
	TimeSince _actTime;
	Vector3 _strideFrom;
	TimeSince _sinceStrideCheck;
	TimeUntil _striding;

	internal bool Acting => _act is not null || PilotObject.IsValid();
	internal CombatNpc Body => Npc;

	protected override void OnStart()
	{
		if ( Shield < 0 ) Shield = MaxShield;
		// His lines are said once in a while, so their audio is decoded ahead rather than on their first use.
		if ( !string.IsNullOrEmpty( Voice ) )
			MilesPlayer.Preload( new[] { "embark", "disembark", "autoEngageGrunt", "autoEngageTitan", "autoEngageTitans", "briefCriticalDamage",
			"doomState", "elimEnemyTitan", "elimFriendlyTitan" }.Select( x => $"{Voice}_{x}" ).Concat( ["Menu_TitanAIMode_Follow", "Menu_TitanAIMode_Guard"] ) );
	}

	TimeSince _sinceLocalPilot = 10;

	/// <summary>
	/// Each machine gives its own player the pilot part, networked from there, so a player can embark on any client:
	/// the owner adds it and refreshes their object for everyone else.
	/// </summary>
	void EnsureLocalPilot()
	{
		if ( _sinceLocalPilot < 2 )
			return;
		_sinceLocalPilot = 0;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || player.GetComponent<TitanPilot>().IsValid() )
				continue;
			player.AddComponent<TitanPilot>();
			if ( player.GameObject.Network.Active )
				player.GameObject.Network.Refresh();
		}
	}

	/// <summary>
	/// Piloted, the titan is the pilot's body: the host keeps it where the pilot is and moving as they move, its hull and
	/// hitboxes are out of the way (hits on the pilot's hull reach it through TitanPilot), and the pilot's own view shows
	/// the cockpit instead of it. True while piloted, when its own behaviour waits.
	/// </summary>
	bool UpdatePiloted()
	{
		var pilot = Pilot;
		var inside = pilot is { State: TitanPilot.States.Titan };
		// The pilot's titan-sized hull stands in for it until they're out.
		var occupied = pilot is { State: TitanPilot.States.Titan or TitanPilot.States.Disembarking };
		if ( GameObject.Children.FirstOrDefault( x => x.Name == "collider" ) is { } collider )
			collider.Enabled = !occupied;
		if ( Npc?.Renderer?.GetComponent<ModelHitboxes>() is { } hitboxes )
			hitboxes.Enabled = !occupied;
		// Still drawn for everyone else and still animating. From its own cockpit the pilot sees only its shadow, walking and
		// turning as they do, as a titan's is from inside; their third person view shows it whole.
		var hidden = inside && !pilot.IsProxy && pilot.Player is { ThirdPerson: false };
		var renderType = hidden ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
		if ( Npc?.Renderer is { } renderer && renderer.RenderType != renderType )
			renderer.RenderType = renderType;
		// The pilot's gun is drawn in its hand instead of its own (TitanPilot), on every machine.
		if ( Npc?.Weapon?.WorldModel?.GetComponentInChildren<ModelRenderer>( true ) is { } own && own.RenderOptions.Game == inside )
			own.RenderOptions.Game = !inside;
		if ( !inside || !Networking.IsHost )
			return inside;
		// Its embark clip is over once it's driven.
		if ( _act is not null )
		{
			Npc.EndAction();
			_act = null;
		}
		var player = pilot.Player;
		WorldPosition = player.WorldPosition;
		WorldRotation = Rotation.FromYaw( player.EyeAngles.yaw );
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
		Npc.Animation.SetMove( player.Velocity.WithZ( 0 ) );
		// It aims where the pilot looks: its aim matrix follows the look point, synced to every machine.
		Npc.Animation.SetLookTarget( player.WorldPosition + Vector3.Up * 185 + player.EyeAngles.Forward * 2000 );
		return true;
	}

	// -- Embarking (see TitanPilot) -------------------------------------------------------------------------------------

	const float EmbarkHold = 0.5f;
	TimeSince _pressed;
	bool _holding;

	bool IPressable.CanPress( IPressable.Event e ) => Npc is { Friendly: true, Health: > 0 } && _act is null;

	/// <summary>Tap to follow or stay, hold to embark (#HOLD_TO_EMBARK_SP), as the NPC use prompt: the use key is shown with it.</summary>
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Npc is { Friendly: true, Health: > 0 } npc
		? new( "BT-7274", "login", $"Tap to {(npc.Leader.IsValid() && npc.Leader == e.Source?.GameObject ? "stop following" : "follow")}{(Embarkable ? ", hold to embark" : "")}" )
		: null;

	/// <summary>The player embarking, inside or getting out, as the host has it.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject PilotObject { get; set; }
	internal TitanPilot Pilot => PilotObject?.GetComponent<TitanPilot>();

	internal bool Embarkable => Active && !PilotObject.IsValid() && _act is null && Npc is { Friendly: true, Health: > 0 };

	bool IPressable.Press( IPressable.Event e )
	{
		_pressed = 0;
		_holding = true;
		return true;
	}

	/// <summary>#HOLD_TO_EMBARK_SP: held long enough, the presser embarks.</summary>
	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( !_holding || _pressed < EmbarkHold )
			return true;
		_holding = false;
		e.Source?.GetComponent<TitanPilot>()?.Embark( this );
		return false;
	}

	/// <summary>A tap toggles following, as the pet titan's follow and guard modes.</summary>
	void IPressable.Release( IPressable.Event e )
	{
		if ( !_holding )
			return;
		_holding = false;
		ToggleFollow( e.Source?.GameObject );
	}

	[Rpc.Host]
	void ToggleFollow( GameObject player )
	{
		if ( Npc is not { Friendly: true } npc || !player.IsValid() )
			return;
		npc.Leader = npc.Leader == player ? null : player;
		ModeChanged( player, npc.Leader == player );
	}

	MilesPlayer.Voices[] _modeVoices;

	/// <summary>
	/// The pet titan's mode change, to the player who made it (cl_sp_player's NPCTitanNextMode): the titan OS line for the mode
	/// (GenerateTitanOSAlias in the campaign: diag_gs_titanBt_follow or _guard, which BT doesn't have, so he says nothing, as
	/// in the game) and the mode's confirm, Menu_TitanAIMode_Follow or _Guard, each stopping the last so rapid presses don't stack.
	/// </summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ModeChanged( GameObject player, bool following )
	{
		if ( player is not { IsProxy: false } )
			return;
		foreach ( var voices in _modeVoices ?? [] )
			voices.Stop();
		_modeVoices = [MilesPlayer.Play( $"{Voice}_{(following ? "follow" : "guard")}", player, world: false ),
			MilesPlayer.Play( following ? "Menu_TitanAIMode_Follow" : "Menu_TitanAIMode_Guard", player, world: false )];
	}

	/// <summary>Plays one of the embark clips (at_mount_*, at_dismount_*) on the spot, held to it as any move.</summary>
	internal float PlayMount( string clip )
	{
		if ( Npc is not { Renderer.Model: { } model } || !model.AnimationClips().TryGetValue( clip, out var animation ) )
			return 0;
		_act = null;
		Begin( new( clip, null, null, 0, null ) );
		return animation.Duration;
	}

	protected override void OnUpdate()
	{
		EnsureLocalPilot();
		UpdateCockpitVoice();
		if ( UpdatePiloted() )
			return;
		if ( !Networking.IsHost || Npc is not { Health: > 0 } npc )
			return;

		// SetupAutoTitan: an auto-titan starts out following its pilot.
		if ( !_followed && npc.Friendly )
		{
			_followed = true;
			if ( !npc.Leader.IsValid() && Scene.GetAllComponents<PlayerController>().OrderBy( x => x.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault() is { } player )
				npc.Leader = player.GameObject;
		}

		if ( !Doomed && Shield < MaxShield && _regen )
			Shield = MathF.Min( MaxShield, Shield + MaxShield / ShieldRegenTime * Time.Delta );

		for ( var i = _breaks.Count - 1; i >= 0; i-- )
		{
			if ( !_breaks[i].At ) continue;
			Break( _breaks[i].Part );
			_breaks.RemoveAt( i );
		}

		// The dodge count starts again dodgePeriod after the period's first dodge (the NPC's GatherConditions).
		if ( _dodges > 0 && _firstDodge > DodgePeriod )
			_dodges = 0;
		_healthRate *= MathF.Max( 0, 1 - Time.Delta );

		UpdateAct( npc );
		UpdateStride( npc );
		UpdateFootsteps( npc );
		UpdateSalvo( npc );
		UpdateDefense();
		UpdateVoice( npc );
	}

	// -- Damage --------------------------------------------------------------------------------------------------------

	void INpcPart.OnNpcDamaging( Component.IDamageable.DamageEvent e )
	{
		var npc = Npc;
		var attacker = e.Instigator;
		// No friendly fire, its own rockets included (DF_NO_SELF_DAMAGE): the campaign's titans aren't hurt by their side.
		if ( attacker.IsValid() && (attacker.Root == GameObject.Root || npc.GetDisposition( attacker.Root ) != Disposition.Hostile) )
		{
			e.Cancelled = true;
			return;
		}

		if ( Doomed && _doomed < DoomedInvulnerable )
		{
			e.AcceptedDamage = 0;
			return;
		}

		var weapon = e.DamageInfo?.Weapon?.GetComponent<Weapon>();
		var script = (weapon as Firearm)?.ScriptData ?? weapon?.Setup.Data as WeaponScriptData;
		// Firearm already applied the armor curve captured at launch.
		var damage = weapon is Firearm ? e.AcceptedDamage : e.AcceptedDamage * (script?.TitanArmorScale ?? 1);
		if ( script is { TitanArmorCritRequired: true } && attacker?.GetComponent<Titan>() is null )
			damage = MathF.Min( damage, Doomed ? 0 : MathF.Max( Shield, 0 ) );
		damage = DefendAgainst( e, damage );

		_healthRate -= damage;

		if ( !Doomed )
		{
			var stops = damage >= RegenMinDamage || script?.ClassName?.StartsWith( "mp_titanweapon_", StringComparison.OrdinalIgnoreCase ) == true;
			_regen = NextRegen( damage, stops );
			if ( Shield > 0 )
			{
				var absorbed = MathF.Min( Shield, damage );
				Shield -= absorbed;
				_shieldLost += absorbed;
				damage -= absorbed;
				if ( Shield <= 0 ) PlaySound( "titan_energyshield_down_3P" );
			}
			// HandleKillshot: the blow that would kill it dooms it, leaving 1 health until the doomed health is set.
			if ( damage >= npc.Health && DoomedHealth > 0 )
			{
				damage = MathF.Max( 0, npc.Health - 1 );
				_dooming = true;
			}
		}
		e.AcceptedDamage = damage;
	}

	/// <summary>CalculateNextRegenTime with PROTO_VariableRegenDelay.</summary>
	float NextRegen( float damage, bool stops )
	{
		var now = MathF.Max( 0, _regen.Relative );
		if ( !stops )
			return now <= RegenMinDelay ? RegenMinDelay : now;
		var delay = 1 + (ShieldRegenDelay - 1) * (Math.Clamp( damage, 100, 1000 ) - 100) / 900;
		return MathF.Min( MathF.Max( delay, now + delay ), ShieldRegenDelay );
	}

	void INpcPart.OnNpcHurt( Component.IDamageable.DamageEvent e )
	{
		if ( !_dooming )
			return;
		_dooming = false;
		Doomed = true;
		_doomed = 0;
		Shield = 0;
		var npc = Npc;
		npc.MaxHealth = DoomedHealth;
		npc.Health = DoomedHealth;
		foreach ( var part in HitData )
			_breaks.Add( (part, Game.Random.Float( 0, DoomBreakTime )) );
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death )
	{
		// A titan's gun goes with it.
		if ( Npc.Weapon.IsValid() )
			Npc.Weapon.GameObject.DestroyImmediate();
	}

	/// <summary>Removed with its pilot inside, embarking or getting out: they're themselves again where they are.</summary>
	protected override void OnDestroy()
	{
		if ( Networking.IsHost )
			Pilot?.ForceOut();
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent e )
	{
		if ( e.Victim != GameObject )
			return;
		Pilot?.ForceOut();
		// TitanVO_DelayedTitanDown: the other titans' pilots near it hear it go down.
		foreach ( var other in Scene.GetAllComponents<Titan>() )
			if ( other != this && other.Npc is { } them && other.WorldPosition.Distance( WorldPosition ) <= TitanVoiceDistance )
				other.TitanDown( them.GetDisposition( GameObject ) == Disposition.Hostile );
		var at = Npc.Renderer?.GetAttachment( "exp_torso_main" ) ?? new Transform( WorldPosition + Vector3.Up * 150, WorldRotation );
		DeathEffects( at );
		if ( !e.Ragdoll.IsValid() || e.Ragdoll.GetComponent<SkinnedModelRenderer>() is not { Model: { } model } corpse )
			return;
		foreach ( var part in HitData )
			if ( model.Parts.Get( part ) is not null ) corpse.SetBodyGroup( part, 2 );
		if ( Titans.Pick( model, "ACT_DIE_INSTANT_STANDING" ) is { } clip )
		{
			if ( e.Ragdoll.GetComponent<ModelPhysics>() is { } physics )
				physics.MotionEnabled = false;
			e.Ragdoll.WorldTransform = WorldTransform;
			var pose = e.Ragdoll.AddComponent<DeathPose>();
			pose.Clip = clip;
			pose.Anchor = WorldTransform;
		}
		// The corpse went out to everyone as it spawned: its blown plates and death pose follow it with a refresh.
		if ( e.Ragdoll.Network.Active )
			e.Ragdoll.Network.Refresh();
	}

	/// <summary>A doomed titan's plate breaking, for everyone.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Break( string part )
	{
		SetBodyGroup( part, 1 );
		// LostChunk_DamageFeedback: a piece off while doomed, the titan says so.
		if ( Doomed )
			CockpitLine( "doomState" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void DeathEffects( Transform at )
	{
		MountedEffects.Spawn( "xo_exp_death", at, "r2" );
		var sound = new GameObject( true, "titan_death_explode" ) { WorldPosition = at.Position, NetworkMode = NetworkMode.Never };
		MilesPlayer.Play( "titan_death_explode", sound, world: true );
		sound.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 10;
	}

	void SetBodyGroup( string part, int choice )
	{
		if ( Npc.Renderer is { Model: { } model } renderer && model.Parts.Get( part ) is not null )
			renderer.SetBodyGroup( part, choice );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name ) => MilesPlayer.Play( name, GameObject, world: true );

	// -- Behaviour -----------------------------------------------------------------------------------------------------

	BaseSchedule INpcPart.OnNpcSelectSchedule( GameObject enemy )
	{
		if ( Acting )
			return _busy;
		switch ( Plan( enemy.IsValid() ? enemy : null ) )
		{
			case Act act:
				Begin( act );
				return _busy;
			case BaseSchedule schedule:
				return schedule;
			default:
				return null;
		}
	}

	bool INpcPart.OnNpcInterrupt()
	{
		// A move started outside a selection (an embark), or a pilot getting in, takes over at once.
		if ( Acting )
			return Npc.ActiveSchedule is not TitanBusy;
		if ( Npc.ActiveSchedule is TitanBusy or ActionSchedule or TitanRegroup || _sinceCheck < 0.2f )
			return false;
		_sinceCheck = 0;
		var enemy = Npc.Senses?.FindBestTarget();
		var plan = Plan( enemy.IsValid() ? enemy : null );
		// A strafe step or the follow gives way only to a move: a dodge, a swing, the salvo or a turn on the spot.
		return Npc.ActiveSchedule is TitanStrafe or TitanFollow ? plan is Act : plan is not null;
	}

	/// <summary>
	/// Whose titan it is picks its behaviour file: a pilot's auto-titan (SetupAutoTitan, as the campaign makes BT once he's the
	/// player's, and DEV_SpawnBTAtCrosshair a BT spawned by hand) runs behavior_mp_auto_titan in its follow mode; BT on his own,
	/// with no pilot to follow, npc_titan_buddy's behavior_titan_buddy.
	/// </summary>
	bool Pet => Npc.Leader.IsValid();

	enum Stance { Combat, Aggressive, Evasive }

	/// <summary>
	/// The combat selector, as the NPC's SelectSchedule picks it: CombatEvasive when the behaviour has one and the titan should
	/// be evasive, else CombatAggressive when it has that and should be aggressive, else Combat. behavior_mp_auto_titan has no
	/// CombatAggressive.
	/// </summary>
	Stance Mode( GameObject enemy ) => Evasive( enemy ) ? Stance.Evasive : !Pet && Aggressive( enemy ) ? Stance.Aggressive : Stance.Combat;

	/// <summary>
	/// ShouldBeEvasive: against another titan, with its shield at evasiveCombatShieldPct (80%) or less, when its health is
	/// falling faster than the enemy's by evasiveCombatHealthChangeRateDiff (200 a second) or the enemy's health and shield
	/// outweigh its own by evasiveCombatTotalHealthDiffPct of its full total (20% [$sp]).
	/// </summary>
	bool Evasive( GameObject enemy )
	{
		if ( enemy.GetComponent<Titan>() is not { } other || other.Npc is not { } them || Npc is not { } npc )
			return false;
		if ( MaxShield > 0 && Shield > MaxShield * EvasiveShieldFraction )
			return false;
		if ( _healthRate - other._healthRate < EvasiveRateDiff )
			return true;
		return them.Health + MathF.Max( other.Shield, 0 ) - npc.Health - MathF.Max( Shield, 0 ) > (npc.MaxHealth + MaxShield) * EvasiveTotalDiff;
	}

	/// <summary>
	/// ShouldBeAggressive: when its health is going better than an enemy titan's by aggresiveCombatHealthChangeRateDiff (100 a
	/// second), or its own health and shield outweigh the enemy's by aggressiveCombatTotalHealthDiffPct (30%) of its full total,
	/// which a titan near its strength always has over infantry.
	/// </summary>
	bool Aggressive( GameObject enemy )
	{
		var npc = Npc;
		var other = enemy.GetComponent<Titan>();
		if ( other is not null && _healthRate - other._healthRate > AggressiveRateDiff )
			return true;
		var theirs = (Npcs.HealthOf( enemy )?.Health ?? 0) + MathF.Max( other?.Shield ?? 0, 0 );
		return npc.Health + MathF.Max( Shield, 0 ) - theirs > (npc.MaxHealth + MaxShield) * AggressiveTotalDiff;
	}

	/// <summary>
	/// What the behaviour's selectors start before the shared shooting (their RangeAttack is the combat NPC's engage), an
	/// <see cref="Act"/> or a schedule:
	/// <list type="bullet">
	/// <item>Common, both: the follow behaviour (LayeredBehavior) takes a pilot's titan back within the combat tolerance of its
	/// pilot before it fights on.</item>
	/// <item>behavior_mp_auto_titan: Combat, MeleeAttack; CombatEvasive, StrafeDodge then MeleeAttack.</item>
	/// <item>behavior_titan_buddy: Combat, StrafeDodge, ForwardDodge, MeleeAttack, CircleStrafe, RangeAttack2 (the salvo);
	/// CombatAggressive, MeleeAttack, StrafeDodge, ForwardDodge, RangeAttack2; CombatEvasive, MeleeAttack, StrafeDodge,
	/// CircleStrafe, RangeAttack2.</item>
	/// </list>
	/// Without an enemy, a turn on the spot.
	/// </summary>
	object Plan( GameObject enemy )
	{
		var npc = Npc;
		if ( npc.Renderer?.Model is not { } model || npc.Senses is not { } senses )
			return null;
		if ( enemy is null )
			return (object)Turn( model ) ?? (Pet ? Follow( npc ) : null);
		if ( Pet && WorldPosition.Distance( npc.Leader.WorldPosition ) > FollowCombatTolerance )
		{
			_regroup.Leader = npc.Leader;
			_regroup.Enemy = enemy;
			_regroup.Distance = npc.FollowDistance;
			_regroup.Speed = npc.Movement?.RunSpeed ?? 0;
			return _regroup;
		}
		var visible = senses.VisibleHostiles.Contains( enemy );
		var distance = CombatNpc.CloseRangeDistance( GameObject, enemy );
		Act sidestep() => StrafeDodge( model, enemy );
		Act dash() => _dodges < MaxDodges && visible && distance > ForwardDodgeDistance ? Dodge( model, "ACT_DODGE_FORWARD", enemy ) : null;
		Act melee() => visible && distance <= MeleeRange && _sinceMelee > MeleeInterval ? MeleeAttack( model, enemy ) : null;
		Act salvo() => visible && (Ordnance != TitanOrdnance.Salvo || SalvoRockets > 0) && _salvoAllowed && _salvoLeft == 0 && distance >= SalvoRange.x && distance <= SalvoRange.y ? Salvo( model, enemy ) : null;
		TitanStrafe circle() => visible ? CircleStrafe( enemy ) : null;
		object chosen = (Pet, Mode( enemy )) switch
		{
			(true, Stance.Evasive) => sidestep() ?? melee(),
			(true, _) => melee(),
			(false, Stance.Aggressive) => melee() ?? sidestep() ?? dash() ?? salvo(),
			(false, Stance.Evasive) => (object)melee() ?? sidestep() ?? (object)circle() ?? salvo(),
			_ => (object)sidestep() ?? dash() ?? melee() ?? (object)circle() ?? salvo(),
		};
		return chosen ?? Turn( model );
	}

	/// <summary>
	/// The auto-titan's follow out of a fight (NPCTitanFollowPilotInit [SP]: SetFollowGoalTolerance 500, SetFollowTargetMoveTolerance
	/// 150). A pilot's titan doesn't investigate or search (SetupAutoTitan clears NPC_ALLOW_INVESTIGATE), so this is all it does.
	/// </summary>
	TitanFollow Follow( CombatNpc npc )
	{
		_follow.Leader = npc.Leader;
		_follow.Tolerance = npc.FollowDistance;
		_follow.Walk = npc.Movement?.WalkSpeed ?? 0;
		_follow.Run = npc.Movement?.RunSpeed ?? 0;
		return _follow;
	}

	/// <summary>
	/// SelectSchedule_StrafeDodge: its shield fallen by more than StrafeDodgeDamage (800) since it last looked (the game counts
	/// the shield's fall, so a titan without one doesn't sidestep this way), it sidesteps; while it can't dodge, the count starts again.
	/// </summary>
	Act StrafeDodge( Model model, GameObject enemy )
	{
		if ( _dodges >= MaxDodges )
		{
			_shieldLost = 0;
			return null;
		}
		if ( StrafeDodgeDamage <= 0 || _shieldLost <= StrafeDodgeDamage )
			return null;
		var right = Game.Random.Int( 0, 1 ) == 0;
		return Dodge( model, right ? "ACT_DODGE_RIGHT" : "ACT_DODGE_LEFT", enemy ) ?? Dodge( model, right ? "ACT_DODGE_LEFT" : "ACT_DODGE_RIGHT", enemy );
	}

	/// <summary>
	/// SelectSchedule_CircleStrafe: an enemy closer than 1.25 times circleStrafeDist (1000) and its size, it steps round it
	/// (<see cref="StrafeSpot"/>).
	/// </summary>
	TitanStrafe CircleStrafe( GameObject enemy )
	{
		var size = enemy.GetComponent<Titan>() is not null ? 60 : 16;
		if ( CircleStrafeDistance <= 0 || WorldPosition.WithZ( 0 ).Distance( enemy.WorldPosition.WithZ( 0 ) ) >= (size + CircleStrafeDistance) * 1.25f )
			return null;
		_strafe.Titan = this;
		_strafe.Target = enemy;
		return _strafe;
	}

	/// <summary>
	/// The next step round the enemy: circleStrafeAngleIncrement (20 degrees) at the range it's at, the same way for 0 to 2
	/// more steps (RandomInt( 3 )) before it picks a way again.
	/// </summary>
	internal Vector3? StrafeSpot( GameObject enemy )
	{
		if ( !enemy.IsValid() )
			return null;
		if ( --_strafeSteps < 0 )
		{
			_strafeSteps = Game.Random.Int( 0, 2 );
			_strafeRight = Game.Random.Int( 0, 1 ) == 1;
		}
		var offset = (WorldPosition - enemy.WorldPosition).WithZ( 0 );
		var spot = enemy.WorldPosition + Rotation.FromYaw( _strafeRight ? -CircleStrafeAngle : CircleStrafeAngle ) * offset;
		return Scene.NavMesh.GetClosestPoint( spot, 64 );
	}

	/// <summary>SelectSchedule_RangeAttack2, the salvo: ACT_RANGE_ATTACK2, its rockets going at the clip's AE_GRENADE_THROW.</summary>
	Act Salvo( Model model, GameObject enemy )
	{
		if ( (Titans.Pick( model, OrdnanceActivity ) ?? Titans.Pick( model, "ACT_RANGE_ATTACK2" )) is not { } salvo )
			return null;
		return new( salvo, enemy, null, 0, e =>
		{
			// The loadout's own ordnance (TitanKits) goes off where the salvo would.
			if ( Ordnance != TitanOrdnance.Salvo )
			{
				if ( !IsOrdnanceEvent( e ) )
					return false;
				_salvoAllowed = Game.Random.Float( SalvoRest.x, SalvoRest.y );
				FireOrdnance( enemy );
				return true;
			}
			if ( e is not null && e.Name != "AE_GRENADE_THROW" )
				return false;
			_salvoLeft = SalvoRockets;
			_salvoTarget = enemy;
			_salvoAim = Npcs.CapturePoint( enemy );
			_salvoAllowed = Game.Random.Float( SalvoRest.x, SalvoRest.y );
			return true;
		} );
	}

	/// <summary>
	/// Standing, a look more than 45 degrees off turns the titan on the spot with the turn clip nearest the angle
	/// (ACT_45, _90, _135 or _180_LEFT or _RIGHT, the _NONCOMBAT set at ease) rather than sliding round to it.
	/// </summary>
	Act Turn( Model model )
	{
		var npc = Npc;
		if ( npc.Movement?.IsMoving == true || !npc.Animation.IsLooking )
			return null;
		var to = (npc.Animation.CalculateLookPosition() - WorldPosition).WithZ( 0 );
		if ( to.Length < 1 )
			return null;
		var angle = Angles.NormalizeAngle( Rotation.LookAt( to ).Yaw() - WorldRotation.Yaw() );
		if ( MathF.Abs( angle ) < 45 )
			return null;
		var step = Math.Clamp( (int)MathF.Round( MathF.Abs( angle ) / 45 ) * 45, 45, 180 );
		var activity = $"ACT_{step}_{(angle > 0 ? "LEFT" : "RIGHT")}";
		var relaxed = npc.Animation.WeaponStance == AnimationLayer.WeaponStances.Lowered;
		var clip = (relaxed ? Titans.Pick( model, activity + "_NONCOMBAT" ) : null) ?? Titans.Pick( model, activity );
		return clip is null ? null : new( clip, null, null, 0, null ) { Turn = angle };
	}

	/// <summary>
	/// stepheight 80: the navmesh is built for people, so the titan routes round kerbs and pads it would step over and
	/// can wedge short of its goal. Held up for half a second, it walks straight at the goal for up to two seconds over
	/// anything below 80 high, feet set on the ground beneath.
	/// </summary>
	void UpdateStride( CombatNpc npc )
	{
		var goal = npc.Movement?.MoveTarget;
		// Only a move under way can be held up: one that has arrived (a follow stops well short of its leader) is done.
		if ( _act is not null || goal is null || npc.Movement.Status != MovementLayer.MovementStatus.Moving
			|| WorldPosition.WithZ( 0 ).Distance( goal.Value.WithZ( 0 ) ) < MathF.Max( 120, npc.Movement.StopDistance + 32 ) )
		{
			_striding = 0;
			_strideFrom = WorldPosition;
			_sinceStrideCheck = 0;
			return;
		}
		// Not striding (its time is up, as a TimeUntil reads true once passed): look whether the move is held up.
		if ( _striding )
		{
			if ( _sinceStrideCheck < 0.5f )
				return;
			_sinceStrideCheck = 0;
			var stuck = WorldPosition.Distance( _strideFrom ) < 24;
			_strideFrom = WorldPosition;
			if ( !stuck )
				return;
			_striding = 2;
		}
		var direction = (goal.Value - WorldPosition).WithZ( 0 ).Normal;
		var speed = npc.Movement.WalkSpeed;
		var next = WorldPosition + direction * speed * Time.Delta;
		var clear = Scene.Trace.Box( new BBox( new Vector3( -50, -50, 80 ), new Vector3( 50, 50, 235 ) ), WorldPosition, next )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
		var ground = Scene.Trace.Ray( next + Vector3.Up * 80, next + Vector3.Down * 160 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
		if ( clear.Hit || !ground.Hit || ground.StartedSolid || ground.Normal.z < 0.7f )
		{
			_striding = 0;
			return;
		}
		GetComponent<NavMeshAgent>()?.SetAgentPosition( ground.HitPosition );
		WorldPosition = ground.HitPosition;
		WorldRotation = Rotation.Lerp( WorldRotation, Rotation.LookAt( direction ), Time.Delta * 4 );
		npc.Animation.SetMove( direction * speed );
	}

	/// <summary>A dodge along the clip's motion, if the hull has room for it and the navmesh is there at its end.</summary>
	Act Dodge( Model model, string activity, GameObject enemy )
	{
		if ( Titans.Pick( model, activity ) is not { } clip || ModelSequences.Of( model ).Get( clip ) is not { } sequence )
			return null;
		var duration = model.AnimationClips().TryGetValue( clip, out var animation ) ? animation.Duration : 1;
		var offset = WorldRotation * sequence.Movement.WithZ( 0 );
		if ( offset.Length < 16 )
			return null;
		var hull = new BBox( new Vector3( -60, -60, 40 ), new Vector3( 60, 60, 235 ) );
		var tr = Scene.Trace.Box( hull, WorldPosition, WorldPosition + offset ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "debris", "ragdoll" ).Run();
		if ( tr.Hit || Scene.NavMesh.GetClosestPoint( WorldPosition + offset, 64 ) is not { } end )
			return null;
		return new( clip, enemy, end, offset.Length / duration, null )
		{
			Started = () =>
			{
				_shieldLost = 0;
				if ( _dodges++ == 0 )
					_firstDodge = 0;
			}
		};
	}

	/// <summary>The melee for where the enemy stands: ahead (high when above the titan's shoulders), to a side or behind.</summary>
	Act MeleeAttack( Model model, GameObject enemy )
	{
		var to = (enemy.WorldPosition - WorldPosition).WithZ( 0 );
		var forward = WorldRotation.Forward.WithZ( 0 ).Normal;
		var cos = forward.Dot( to.Normal );
		var left = Vector3.Cross( forward, to ).z > 0;
		var high = enemy.WorldPosition.z - WorldPosition.z > 150;
		var (activity, direction, face) = cos >= 0.707f ? (high ? "ACT_MELEE_HIGH" : "ACT_MELEE_ATTACK1", forward, enemy)
			: cos <= -0.707f ? ("ACT_MELEE_BACK", -forward, (GameObject)null)
			: left ? ("ACT_MELEE_LEFT", WorldRotation.Left, null) : ("ACT_MELEE_RIGHT", WorldRotation.Right, null);
		if ( (Titans.Pick( model, activity ) ?? Titans.Pick( model, "ACT_MELEE_ATTACK1" )) is not { } clip )
			return null;
		var struck = new HashSet<GameObject>();
		return new( clip, face, null, 0, e =>
		{
			if ( e is null )
				return true;
			if ( e.Name is "AE_NPC_RADIUS_HIT" or "AE_NPC_CHARGE_HIT" )
				Strike( face is null ? direction : WorldRotation.Forward.WithZ( 0 ).Normal, struck );
			return false;
		}, () => _sinceMelee = 0 );
	}

	/// <summary>Everyone hostile within the melee radius on the struck side, each once a move.</summary>
	void Strike( Vector3 direction, HashSet<GameObject> struck )
	{
		var npc = Npc;
		var center = WorldPosition + direction * (MeleeRange * 0.5f) + Vector3.Up * 117;
		var characters = Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ) ).ToArray();
		foreach ( var victim in characters )
		{
			if ( victim == GameObject || struck.Contains( victim ) || npc.GetDisposition( victim ) != Disposition.Hostile
				|| Npcs.HealthOf( victim ) is not { } health || victim.WorldPosition.Distance( center ) > MeleeRadius + 400
				|| !Npcs.Touches( GameObject, victim, center, MeleeRadius, out var point ) )
				continue;
			struck.Add( victim );
			var heavy = victim.GetComponent<Titan>() is not null || victim.GetComponent<HeavyArmor>() is not null;
			var range = heavy ? MeleeHeavyDamage : MeleeDamage;
			var damage = new DamageInfo { Damage = Game.Random.Float( range.x, range.y ), Attacker = GameObject, Origin = center, Position = point };
			damage.Tags.Add( DamageTags.Melee );
			health.OnDamage( damage );
			Npcs.Knockback( victim, (direction + Vector3.Up * 0.5f).Normal * 900 );
			PlaySoundAt( "titan_melee_hit_3p", point );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySoundAt( string name, Vector3 position )
	{
		var sound = new GameObject( true, name ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		MilesPlayer.Play( name, sound, world: true );
		sound.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
	}

	void Begin( Act act )
	{
		var npc = Npc;
		npc.StartAction( act.Clip, act.Release );
		if ( act.Destination is { } destination && act.Speed > 0 )
			npc.Movement?.MoveTo( destination, 16, act.Speed, act.Face );
		_act = act;
		_actYaw = WorldRotation.Yaw();
		_actTime = 0;
		act.Started?.Invoke();
	}

	/// <summary>
	/// The move plays to its end whatever interrupts the schedule (every hit makes a combat NPC select again): the schedule
	/// that holds the titan still is only a placeholder. A flinch that takes over the clip ends it.
	/// </summary>
	void UpdateAct( CombatNpc npc )
	{
		if ( _act is not { } act )
			return;
		if ( npc.Action != act.Clip )
		{
			_act = null;
			return;
		}
		if ( act.Destination is { } destination && act.Speed > 0 && npc.Movement is { IsMoving: false } movement
			&& WorldPosition.WithZ( 0 ).Distance( destination.WithZ( 0 ) ) > 24 )
			movement.MoveTo( destination, 16, act.Speed, act.Face );
		if ( act.Turn != 0 && npc.Renderer?.Model?.AnimationClips().TryGetValue( act.Clip, out var turnClip ) == true && turnClip.Duration > 0 )
		{
			var t = Math.Clamp( _actTime / turnClip.Duration, 0, 1 );
			WorldRotation = Rotation.FromYaw( _actYaw + act.Turn * t * t * (3 - 2 * t) );
		}
		if ( npc.UpdateAction( act.Face ) )
			return;
		npc.EndAction();
		npc.Movement?.Stop();
		_act = null;
		act.Done?.Invoke();
	}

	/// <summary>
	/// Footstep damage (titan_footstep_damage_*): moving at titan_footstep_damage_min_speed (50) or more, every
	/// titan_footstep_damage_dist_interval (150) it checks the bottom titan_footstep_damage_height_check_ratio (15%) of its hull
	/// where it stands, and whatever in it isn't a titan or friendly takes TITAN_FOOTSTEP_DAMAGE (350) as a crush, the same one
	/// again only after TITAN_FOOTSTEP_DAMAGE_WAIT (a second).
	/// </summary>
	void UpdateFootsteps( CombatNpc npc )
	{
		var moved = WorldPosition.WithZ( 0 ).Distance( _stepFrom.WithZ( 0 ) );
		if ( moved < FootstepDistance )
			return;
		var speed = moved / MathF.Max( _sinceStep, Time.Delta );
		_stepFrom = WorldPosition;
		_sinceStep = 0;
		// A teleport isn't a step.
		if ( speed < FootstepMinSpeed || speed > 5000 )
			return;
		var feet = new BBox( WorldPosition + new Vector3( -60, -60, -1 ), WorldPosition + new Vector3( 60, 60, 235 * FootstepHeight ) );
		var characters = Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ) ).ToArray();
		foreach ( var victim in characters )
		{
			if ( victim == GameObject || victim.GetComponent<Titan>() is not null || npc.GetDisposition( victim ) == Disposition.Friendly
				|| _stepped.TryGetValue( victim, out var since ) && since < FootstepWait
				|| Npcs.HealthOf( victim ) is not { } health || !feet.Overlaps( victim.GetBounds() ) )
				continue;
			_stepped[victim] = 0;
			var damage = new DamageInfo { Damage = FootstepDamage, Attacker = GameObject, Origin = WorldPosition, Position = victim.WorldPosition };
			damage.Tags.Add( DamageTags.Crush );
			health.OnDamage( damage );
		}
		if ( _stepped.Count > 32 )
			foreach ( var gone in _stepped.Keys.Where( x => !x.IsValid() ).ToArray() )
				_stepped.Remove( gone );
	}

	/// <summary>The salvo's rockets, one every 1/fire_rate, alternating pods, at the enemy where it is now.</summary>
	void UpdateSalvo( CombatNpc npc )
	{
		if ( _salvoLeft <= 0 || !_nextRocket )
			return;
		if ( _salvoTarget.IsValid() )
			_salvoAim = Npcs.CapturePoint( _salvoTarget );
		var pod = npc.Renderer?.GetAttachment( _salvoShot % 2 == 0 ? "POD_R" : "POD_L" ) ?? new Transform( EyePosition, WorldRotation );
		LaunchRocket( pod.Position, _salvoAim, _salvoShot % SalvoRockets, SalvoRockets );
		_salvoShot++;
		_salvoLeft--;
		_nextRocket = 1 / SalvoRate;
	}

	Vector3 EyePosition => Npc.EyePosition;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void LaunchRocket( Vector3 from, Vector3 target, int index, int count )
	{
		var go = new GameObject( true, "salvo_rocket" ) { WorldPosition = from, NetworkMode = NetworkMode.Never };
		var rocket = go.AddComponent<SalvoRocket>();
		rocket.Owner = GameObject;
		rocket.Target = target;
		rocket.Index = index;
		rocket.Count = count;
		MilesPlayer.Play( "ShoulderRocket_Salvo_Fire_3P", go, world: true );
	}

	/// <summary>AutoTitanChangedEnemy: an engage line for a new enemy in sight.</summary>
	void UpdateVoice( CombatNpc npc )
	{
		var enemy = npc.Senses?.FindBestTarget();
		if ( enemy == _enemy )
			return;
		_enemy = enemy;
		// PlayAutoTitanConversation: only to its pilot, so only a titan following someone speaks.
		if ( !enemy.IsValid() || !npc.Leader.IsValid() || npc.Senses?.VisibleHostiles.Contains( enemy ) != true )
			return;
		var titans = npc.Senses.VisibleHostiles.Count( x => x.IsValid() && x.GetComponent<Titan>() is not null );
		var line = enemy.GetComponent<Titan>() is not null ? titans > 1 ? "autoEngageTitans" : "autoEngageTitan"
			: enemy.PrefabInstanceSource?.Contains( "grunt", StringComparison.OrdinalIgnoreCase ) == true ? "autoEngageGrunt" : null;
		if ( line is null || (line == _lastLine ? _sinceLine < 28 : _sinceLine < 7) )
			return;
		_lastLine = line;
		_sinceLine = 0;
		Say( $"{Voice}_{line}" );
	}

	/// <summary>The auto-titan's lines come over its pilot's radio (PlayAutoTitanConversation, to the owner): only they hear them.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Say( string alias )
	{
		if ( Npc?.Leader is { IsProxy: false } && !Talking )
			_talking = MilesPlayer.Play( alias, GameObject, world: false );
	}

	// TITAN_VO_DIST_SQR, DEFAULT_CONVERSATION_DEBOUNCE_TIME.
	const float TitanVoiceDistance = 2000, ConversationDebounce = 10;
	List<MilesPlayer.Voice> _talking;
	readonly Dictionary<string, TimeSince> _spoken = [];
	TimeUntil _nextWarning;
	float _lastHealthFraction = 1;

	/// <summary>A line still going: the titan doesn't talk over himself.</summary>
	bool Talking => _talking?.Any( x => x.Handle.IsValid() && x.Handle.IsPlaying ) == true;

	/// <summary>
	/// TitanCockpit_PlayDialog: the titan OS's line to its pilot alone (diag_gs_titanBt_ and the conversation), on the pilot's own
	/// machine, unless it was said within its debounce or another is still going.
	/// </summary>
	void CockpitLine( string conversation )
	{
		if ( Pilot is not { IsProxy: false, State: TitanPilot.States.Titan } pilot || Talking
			|| _spoken.TryGetValue( conversation, out var since ) && since <= ConversationDebounce )
			return;
		_spoken[conversation] = 0;
		_talking = MilesPlayer.Play( $"{Voice}_{conversation}", pilot.GameObject, world: false );
	}

	/// <summary>
	/// HudHealthFeedback: piloted, as its shield or health (the higher of the two, as fractions) falls under 60%, briefCriticalDamage,
	/// or doomState once doomed (the campaign has no eject, so never halfDoomState); then not again for 20 seconds, or until it's
	/// back to full.
	/// </summary>
	void UpdateCockpitVoice()
	{
		if ( Pilot is not { IsProxy: false, State: TitanPilot.States.Titan } || Npc is not { MaxHealth: > 0 } npc )
		{
			_lastHealthFraction = 1;
			return;
		}
		var fraction = MathF.Max( MaxShield > 0 ? MathF.Max( Shield, 0 ) / MaxShield : 0, npc.Health / npc.MaxHealth );
		if ( fraction >= 1 )
			_nextWarning = 0;
		if ( fraction < 0.6f && fraction < _lastHealthFraction && _nextWarning )
		{
			CockpitLine( Doomed ? "doomState" : "briefCriticalDamage" );
			_nextWarning = 20;
		}
		_lastHealthFraction = fraction;
	}

	/// <summary>TitanVO_DelayedTitanDown: 0.9 seconds after a titan near it dies, elimEnemyTitan or elimFriendlyTitan to its pilot.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	async void TitanDown( bool enemy )
	{
		await GameTask.DelaySeconds( 0.9f );
		if ( IsValid )
			CockpitLine( enemy ? "elimEnemyTitan" : "elimFriendlyTitan" );
	}
}

/// <summary>Holds a titan to the move its <see cref="Titan"/> part is playing, so nothing else takes over meanwhile.</summary>
public sealed class TitanBusy : BaseSchedule
{
	public override int Priority => SchedulePriorities.Survival;
	public override bool Interruptible => false;
	protected override void OnStart() => AddTask( new Hold() );

	sealed class Hold : BaseTask
	{
		protected override TaskResult OnUpdate() => Npc.GetComponent<Titan>() is { Acting: true } ? TaskResult.Running : TaskResult.Success;
	}
}

/// <summary>
/// One step of SelectSchedule_CircleStrafe: round the enemy to <see cref="Titan.StrafeSpot"/> at a walk, facing it, then a
/// burst at it.
/// </summary>
public sealed class TitanStrafe : BaseSchedule
{
	internal Titan Titan { get; set; }
	internal GameObject Target { get; set; }
	public override int Priority => SchedulePriorities.Combat;

	protected override void OnStart()
	{
		if ( Titan?.StrafeSpot( Target ) is not { } spot )
			return;
		AddTask( new MoveToTask( spot, 24 ) { Speed = Titan.Body.Movement?.WalkSpeed, FaceTarget = Target } );
		if ( Titan.Body.Weapon is { } weapon )
			AddTask( new FireWeaponTask( weapon, Target ) );
	}
}

/// <summary>
/// A pilot's titan following them: it stands, facing them, while they're within the goal tolerance and less than the target move
/// tolerance (150) beyond it, so it doesn't start and stop at the edge; past that it goes to them and stops at the tolerance, at a
/// run while it's farther than npc_titan's MinForceWalkDist (300) from stopping, then at a walk.
/// </summary>
public sealed class TitanFollow : BaseSchedule
{
	const float MoveTolerance = 150, ForceWalk = 300;

	internal GameObject Leader { get; set; }
	internal float Tolerance { get; set; }
	internal float Walk { get; set; }
	internal float Run { get; set; }
	public override int Priority => SchedulePriorities.Ambient;

	protected override void OnStart()
	{
		if ( !Leader.IsValid() )
		{
			AddTask( new WaitTask( 0.5f ) );
			return;
		}
		Npc.Animation.SetLookTarget( Leader );
		var distance = Npc.WorldPosition.WithZ( 0 ).Distance( Leader.WorldPosition.WithZ( 0 ) );
		if ( distance <= Tolerance + MoveTolerance )
		{
			AddTask( new WaitTask( 0.5f ) );
			return;
		}
		AddTask( new Chase( this ) );
	}

	/// <summary>
	/// Toward the leader as the follow goal: their position, taken again each time they've gone the move tolerance from it, so
	/// the titan keeps going after a leader on the move rather than stopping where they were. A goal ending farther than
	/// MinForceWalkDist off is a run, a nearer one a walk; once running it keeps running after a leader still on the move
	/// (to half that), so it doesn't break stride every goal, and slows to a walk for the last of it once they've stopped.
	/// </summary>
	sealed class Chase( TitanFollow follow ) : BaseTask
	{
		Vector3? _goal;
		bool _running;
		TimeSince _sinceGoal;

		protected override TaskResult OnUpdate()
		{
			if ( !follow.Leader.IsValid() || Npc.Movement is not { } mover )
				return TaskResult.Failed;
			var leader = follow.Leader.WorldPosition;
			var flat = Npc.WorldPosition.WithZ( 0 );
			var remaining = flat.Distance( leader.WithZ( 0 ) ) - follow.Tolerance;
			if ( _goal is null || _goal.Value.Distance( leader ) > MoveTolerance )
			{
				_goal = leader;
				_sinceGoal = 0;
				_running = remaining > (_running ? ForceWalk * 0.5f : ForceWalk);
				mover.MoveTo( leader, follow.Tolerance, _running ? follow.Run : follow.Walk );
				// The agent plans the path by the next frame: until then the move isn't under way yet.
				return TaskResult.Running;
			}
			else if ( _running && _sinceGoal > 0.75f && remaining < ForceWalk )
			{
				_running = false;
				mover.MoveTo( _goal.Value, follow.Tolerance, follow.Walk );
			}
			return mover.Status switch
			{
				MovementLayer.MovementStatus.Arrived => TaskResult.Success,
				MovementLayer.MovementStatus.Moving => TaskResult.Running,
				_ => TaskResult.Failed,
			};
		}

		protected override void OnEnd() => Npc.Movement?.Stop();
	}

	protected override void OnEnd() => Npc.Animation.ClearLookTarget();

	protected override bool ShouldCancel() => !Leader.IsValid();
}

/// <summary>A pilot's titan in a fight, too far from its pilot: back to them as the follow behaviour has it, facing the enemy.</summary>
public sealed class TitanRegroup : BaseSchedule
{
	internal GameObject Leader { get; set; }
	internal GameObject Enemy { get; set; }
	internal float Distance { get; set; }
	internal float Speed { get; set; }
	public override int Priority => SchedulePriorities.Combat;

	protected override void OnStart()
	{
		if ( Leader.IsValid() )
			AddTask( new MoveToTask( Leader, Distance ) { Speed = Speed, FaceTarget = Enemy.IsValid() ? Enemy : null } );
	}
}

/// <summary>
/// Animates a titan from its model's NPC activities, the gun always in hand: the alert idle and combat walk at ease
/// (ACT_IDLE, ACT_WALK), the combat idle, walk and run grids with the gun up (ACT_IDLE_COMBAT, ACT_WALK_AIM, ACT_RUN_AIM
/// over move_yaw), the additive shot (ACT_GESTURE_RANGE_ATTACK1) on every round as the XO-16 streams them, the full-body
/// reload standing (ACT_RELOAD) and the additive one on the move (ACT_GESTURE_RELOAD), and the moves of <see cref="Titan"/>.
/// Its footsteps and servos are the clips' own AE_CL_PLAYSOUND events (Buddy.Jog.Generic_3P, exo_hip...).
/// </summary>
[Title( "Titanfall 2 Titan Animator" )]
[Category( "Titanfall 2" )]
public sealed class TitanAnimator : NpcAnimator
{
	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		// The chassis' clips for the gun it carries; BT's shorty uses the XO-16's.
		// Its gun may not be attached yet while the titan spawns.
		var gun = (weapon.IsValid() ? weapon.GetComponent<Weapon>()?.Setup?.Data as WeaponScriptData : null)?.ClassName ?? "mp_titanweapon_xo16";
		string[] modifiers = [gun == "mp_titanweapon_xo16_shorty" ? "mp_titanweapon_xo16" : gun];
		string Clip( string activity ) => sequences.FindActivity( activity, modifiers );
		var combat = Clip( "ACT_IDLE_COMBAT" ) ?? Clip( "ACT_IDLE" );
		var clips = new NpcActivities(
			Idle: Clip( "ACT_IDLE" ) ?? combat,
			AngryIdle: combat,
			Attack: null,
			Reload: Clip( "ACT_RELOAD" ),
			Walk: Clip( "ACT_WALK" ),
			WalkAim: Clip( "ACT_WALK_AIM" ) ?? Clip( "ACT_WALK" ),
			Run: Clip( "ACT_RUN" ),
			RunAim: Clip( "ACT_RUN_AIM" ) ?? Clip( "ACT_RUN" ) );
		var shot = sequences.FindActivity( "ACT_GESTURE_RANGE_ATTACK1", modifiers, delta: true );
		var reload = sequences.FindActivity( "ACT_GESTURE_RELOAD", modifiers, delta: true );
		string[] shots = shot is null ? [] : [shot];
		return new NpcWeaponLayers( clips ) { Reloads = [reload, reload, reload], Shots = [shots, shots, shots] };
	}

	/// <summary>The embark clips' play_startup_sound: the set file's startup_sound, to the pilot getting in; and the footfalls.</summary>
	/// <summary>
	/// Piloted, it walks as its pilot does. Its own movement can't say: with its hull off and its body carried along it reads
	/// as airborne, whose velocity is the carried body's, all but still.
	/// </summary>
	protected override void OnUpdate()
	{
		if ( GetComponent<Titan>()?.Pilot is { State: TitanPilot.States.Titan, Player: { } player } && GetComponent<CombatNpc>() is { } npc )
			npc.Animation.SetMove( player.Velocity.WithZ( 0 ) );
		base.OnUpdate();
	}

	/// <summary>Its pilot hears the cockpit's footsteps (TitanPilot), not its clips' stomps (Buddy.Jog.*, Buddy.Sprint.*).</summary>
	protected override bool PlaysEventSound( SourceModelSequenceData.Event e ) =>
		e.Options is not { } name || !(name.StartsWith( "Buddy.Jog", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "Buddy.Sprint", StringComparison.OrdinalIgnoreCase ))
		|| GetComponent<Titan>()?.Pilot is not { IsProxy: false, State: TitanPilot.States.Titan };

	protected override void OnClipEvent( SourceModelSequenceData.Event e )
	{
		if ( e.Options == "play_startup_sound" && GetComponent<Titan>()?.Pilot is { IsProxy: false } pilot )
			MilesPlayer.Play( "bt_power_up", pilot.GameObject, world: false );
		if ( e.Name is "AE_FOOTSTEP_L" or "AE_FOOTSTEP_R" )
			Footstep( e.Name == "AE_FOOTSTEP_L" );
	}

	/// <summary>
	/// A footfall, as the client plays an NPC's AE_FOOTSTEP: footstep_type, gait and the surface underfoot as "%s.%s.%s_3P"
	/// (Buddy.Jog.Concrete_3P, Miles' buddy_jog_concrete_3p; Sprint at a run, the default surface's where there's none), at the
	/// sole, with the footstepImpactTable's (titan_footstep) dust for the surface. The clip's own Buddy.Jog.Generic_3P is the
	/// stomp over it. Its pilot has the cockpit's footsteps instead.
	/// </summary>
	void Footstep( bool left )
	{
		if ( GetComponent<CombatNpc>() is not { Renderer: { } renderer } npc || GetComponent<Titan>()?.Pilot is { IsProxy: false, State: TitanPilot.States.Titan } )
			return;
		var sole = renderer.GetAttachment( left ? "foot_L_sole" : "foot_R_sole" )?.Position ?? WorldPosition;
		var tr = Scene.Trace.Ray( sole + Vector3.Up * 24, sole + Vector3.Down * 48 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "npc", "trigger", "debris", "ragdoll" ).Run();
		var speed = npc.Animation.MoveVelocity.WithZ( 0 ).Length;
		var gait = speed > ((npc.Movement?.WalkSpeed ?? 0) + (npc.Movement?.RunSpeed ?? 0)) * 0.5f ? "sprint" : "jog";
		var file = System.IO.Path.GetFileNameWithoutExtension( tr.Surface?.ResourceName ?? "" ).ToLowerInvariant();
		var type = GetComponent<Titan>()?.FootstepType ?? "buddy";
		var sound = $"{type}_{gait}_{(file.StartsWith( "r2_" ) ? Uri.UnescapeDataString( file[3..] ) : "default")}_3p";
		if ( MilesPlayer.Bank?.HasEvent( sound ) != true )
			sound = $"{type}_{gait}_default_3p";
		var source = new GameObject( true, sound ) { WorldPosition = tr.Hit ? tr.HitPosition : sole, NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		source.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
		MilesPlayer.Play( sound, source, world: true );
		if ( tr.Hit && Sandbox.Mounting.Directory.Get( "r2" ) is SourceGameMount mount )
			ImpactTables.Play( mount, new BaseCombatWeapon.ShotEffect( tr.HitPosition, true, tr.Normal, tr.GameObject, tr.Surface ), "titan_footstep", false, decal: false );
	}

	protected override IEnumerable<string> ActionClips( ModelSequences sequences ) =>
		GetComponent<BaseNpc>()?.Renderer?.Model is { } model ? Titans.Actions.SelectMany( x => Titans.Variants( model, sequences, x ) ).Concat( ["at_death_explosion", "at_dismount_stand", .. new[] { "stand", "kneel" }.SelectMany( x => new[] { "front", "left", "right", "behind" }.Select( d => $"at_mount_{x}_{d}" ) )] ) : [];
}

/// <summary>
/// One rocket of the salvo (mp_titanweapon_salvo_rockets, FireExpandContractMissiles): at VANGUARD_SHOULDER_MISSILE_SPEED
/// (2200), it flies out from the aim by 5 degrees for 0.2 seconds on its place round the ring of the volley, turns in over
/// 0.2 to cross it at 10 degrees for 0.1, then straightens on the target over 0.1 and flies on. On impact it does the
/// script's [SP] damage: 250 to what it hits, then 100 within its 120 radius (full inside 60, falling off beyond), 200 to
/// heavy armour; projectile_lifetime 10. It trails Rocket_Smoke_SMALL_Titan_2 with Weapon_Sidwinder_Projectile's loop and
/// bursts as exp_rocket_shoulder.
/// </summary>
[Title( "Titanfall 2 Salvo Rocket" )]
[Category( "Titanfall 2" )]
public sealed class SalvoRocket : Component
{
	const float Speed = 2200;
	const float Lifetime = 10;
	const float OutAngle = 5, OutTime = 0.2f, InLerp = 0.2f, InAngle = -10, InTime = 0.1f, StraightLerp = 0.1f;
	const float ImpactDamage = 250, BlastDamage = 100, BlastHeavyDamage = 200, InnerRadius = 60, Radius = 120;

	[Property] public GameObject Owner { get; set; }
	[Property] public Vector3 Target { get; set; }
	[Property] public int Index { get; set; }
	[Property] public int Count { get; set; } = 1;

	Vector3 _aim, _outward, _inward;
	float _age;
	GameObject _trail;
	MilesPlayer.Voices _loop;

	protected override void OnStart()
	{
		_aim = (Target - WorldPosition).Normal;
		var side = Vector3.Cross( _aim, Vector3.Up ).Normal;
		if ( side.LengthSquared < 0.5f ) side = Vector3.Right;
		var ring = Rotation.FromAxis( _aim, 360f * Index / Math.Max( Count, 1 ) ) * side;
		_outward = Rotation.FromAxis( Vector3.Cross( _aim, ring ), -OutAngle ) * _aim;
		_inward = Rotation.FromAxis( Vector3.Cross( _aim, ring ), -InAngle ) * _aim;
		WorldRotation = Rotation.LookAt( _outward );
		if ( MountedEffects.Prefab( "Rocket_Smoke_SMALL_Titan_2", "r2" ) is { } trail )
		{
			_trail = trail.Clone( new CloneConfig { Parent = GameObject, Transform = global::Transform.Zero, StartEnabled = false } );
			_trail.NetworkMode = NetworkMode.Never;
			_trail.Enabled = true;
		}
		_loop = MilesPlayer.Play( "Weapon_Sidwinder_Projectile", GameObject, world: true );
	}

	Vector3 Direction()
	{
		if ( _age < OutTime ) return _outward;
		if ( _age < OutTime + InLerp ) return Vector3.Lerp( _outward, _inward, (_age - OutTime) / InLerp ).Normal;
		if ( _age < OutTime + InLerp + InTime ) return _inward;
		var straight = (Target - WorldPosition).Normal;
		// Past the target it carries on along the line it came in on.
		if ( straight.Dot( _aim ) < 0 ) straight = WorldRotation.Forward;
		return Vector3.Lerp( _inward, straight, Math.Clamp( (_age - OutTime - InLerp - InTime) / StraightLerp, 0, 1 ) ).Normal;
	}

	protected override void OnFixedUpdate()
	{
		if ( _age > Lifetime )
		{
			Explode( WorldPosition, -WorldRotation.Forward, null, default );
			return;
		}
		var direction = _age < OutTime + InLerp + InTime + StraightLerp || (Target - WorldPosition).Dot( _aim ) > 0 ? Direction() : WorldRotation.Forward;
		var start = WorldPosition;
		var end = start + direction * Speed * Time.Delta;
		var tr = Scene.Trace.Ray( start, end ).UseHitboxes().IgnoreGameObjectHierarchy( Owner ?? GameObject ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "ragdoll", "debris" ).Run();
		_age += Time.Delta;
		if ( tr.Hit )
		{
			Explode( tr.HitPosition, tr.Normal, tr.GameObject, tr.Surface );
			return;
		}
		WorldPosition = end;
		WorldRotation = Rotation.LookAt( direction );
	}

	void Explode( Vector3 position, Vector3 normal, GameObject hit, Surface surface )
	{
		if ( Sandbox.Mounting.Directory.Get( "r2" ) is SourceGameMount mount )
			ImpactTables.Play( mount, new BaseCombatWeapon.ShotEffect( position, true, normal, hit, surface ), "exp_rocket_shoulder", false );
		if ( Networking.IsHost )
			Damage( position, hit );
		GameObject.Destroy();
	}

	/// <summary>The impact on what it hit, then the blast round it: hostiles and props, never the salvo's own side.</summary>
	void Damage( Vector3 position, GameObject hit )
	{
		var owner = Owner?.GetComponent<BaseNpc>();
		bool Spared( GameObject target )
		{
			if ( target == Owner?.Root ) return true;
			var character = target.GetComponent<BaseNpc>() is not null || target.GetComponent<PlayerController>() is not null;
			return character && owner.IsValid() && owner.GetDisposition( target ) != Disposition.Hostile;
		}
		DamageInfo Info( float amount )
		{
			var info = new DamageInfo { Damage = amount, Attacker = Owner, Origin = position, Position = position };
			info.Tags.Add( DamageTags.Explosion );
			return info;
		}
		var direct = hit?.GetComponentInParent<Component.IDamageable>();
		var directRoot = (direct as Component)?.GameObject.Root;
		if ( direct is not null && !Spared( directRoot ) )
			direct.OnDamage( Info( ImpactDamage ) );
		foreach ( var victim in Scene.FindInPhysics( new Sphere( position, Radius ) ).Select( x => x.GetComponentInParent<Component.IDamageable>() ).Where( x => x is not null ).Distinct() )
		{
			var root = (victim as Component)?.GameObject.Root;
			if ( root is null || Spared( root ) )
				continue;
			var distance = root.GetBounds().ClosestPoint( position ).Distance( position );
			var falloff = distance <= InnerRadius ? 1 : Math.Clamp( 1 - (distance - InnerRadius) / (Radius - InnerRadius), 0, 1 );
			var heavy = root.GetComponent<Titan>() is not null || root.GetComponent<HeavyArmor>() is not null;
			if ( falloff > 0 )
				victim.OnDamage( Info( (heavy ? BlastHeavyDamage : BlastDamage) * falloff ) );
		}
	}

	protected override void OnDestroy()
	{
		_loop?.Stop();
		if ( !_trail.IsValid() )
			return;
		// As the bolts' trails: the particles that never age out (Respawn's cores, an hour's life) end with the rocket.
		foreach ( var effect in _trail.GetComponentsInChildren<ParticleEffect>( true ) )
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600 )
				effect.Lifetime = 0.001f;
	}
}
