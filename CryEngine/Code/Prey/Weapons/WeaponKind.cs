using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey;

/// <summary>What pulling the trigger does.</summary>
internal enum WeaponUse { Gun, Stun, Foam, Beam, Dart, Wrench, Grenade, Neuromod }

/// <summary>What a grenade does as it goes off.</summary>
internal enum ChargeKind { Emp, Lure, Recycler, Nullwave }

/// <summary>Something that hands do with a weapon, and what the weapon itself does meanwhile.</summary>
/// <param name="Arms">The game's animation of the arms, which goes on top of how they hold it.</param>
/// <param name="Its">The weapon's own, if it has one.</param>
internal sealed record HandMove( string Name, string Arms, string Its = null )
{
	/// <summary>It goes on top of empty arms instead: a weapon being brought up isn't held yet.</summary>
	public bool Whole { get; init; }

	/// <summary>
	/// How it's brought up to the eye: when, how far up it is by then (from 0 to 1), how far before the eye in metres, and which
	/// second of its own clip that is. That clip is by its whole name then, and there's none for the arms.
	/// </summary>
	public Lift[] Lifts { get; init; }
	public readonly record struct Lift( float Time, float Up, float Near, float Its );

	/// <summary>What one looks into, on the thing itself, in the game's space.</summary>
	public System.Numerics.Vector3 End { get; init; }

	/// <summary>When it leaves the hand, if it does.</summary>
	public float? LetsGo { get; init; }

	/// <summary>What's heard, and when.</summary>
	public (float At, string Sound)[] Sounds { get; init; } = Array.Empty<(float, string)>();
}

/// <summary>
/// One of the game's weapons: what it looks like, how it's held and what it does. Distances are in metres. Damage is a tenth
/// of the game's, like everyone's health here.
/// </summary>
internal sealed record WeaponKind( string Id, string Title, string Character, WeaponUse Use )
{
	/// <summary>Another skin than that of its character, and what that's covered in.</summary>
	public (string Mesh, string Material)? Skin { get; init; }

	/// <summary>How the arms hold it, by the game's name for that.</summary>
	public string Pose { get; init; }

	/// <summary>What fingers do around this one, on top of that.</summary>
	public string Grip { get; init; }

	/// <summary>It's the player's own hands that it's in, and not Morgan's.</summary>
	public bool InOwnHands { get; init; }

	/// <summary>There's one in the other hand as well.</summary>
	public bool Both { get; init; }

	/// <summary>How arms move along: the names of what's laid over the pose.</summary>
	public string Walk { get; init; }
	public string Run { get; init; }
	public string Sprint { get; init; }

	/// <summary>What the weapon does while nothing happens.</summary>
	public string Idle { get; init; }

	public HandMove[] Moves { get; init; } = Array.Empty<HandMove>();
	public HandMove Find( string name ) => name is null ? null : Moves.FirstOrDefault( x => x.Name == name );

	/// <summary>How s&amp;box's people hold it.</summary>
	public string Hold { get; init; } = Sandbox.WeaponHolds.Pistol;
	public int Slot { get; init; } = 1;
	public float Mass { get; init; } = 3;

	public float Damage { get; init; }
	public int Pellets { get; init; } = 1;

	/// <summary>In degrees, all of the way across.</summary>
	public float Spread { get; init; }
	public float Growth { get; init; }

	/// <summary>How far it does all it can, how much less that gets for every metre from there, and how far it goes at all.</summary>
	public float Reach { get; init; } = 15;
	public float Fades { get; init; }
	public float Range { get; init; } = 120;
	public float Push { get; init; } = 300;

	public int Clip { get; init; }

	/// <summary>How long it is until the next shot.</summary>
	public float Delay { get; init; } = 0.3f;
	public bool Automatic { get; init; }

	/// <summary>It's loaded one at a time.</summary>
	public bool OneByOne { get; init; }

	/// <summary>Where it fires from, and where empty shells come out, from the grip and in the game's metres.</summary>
	public System.Numerics.Vector3 Muzzle { get; init; }
	public System.Numerics.Vector3 Port { get; init; }

	/// <summary>The game's effects as it fires, and what's heard.</summary>
	public string Flash { get; init; }
	public string Shell { get; init; }
	public string DryFire { get; init; }
	public string Equip { get; init; } = "Play_switch_weapon";

	/// <summary>People can fight with it, from so near to so far.</summary>
	public (float Least, float Most)? People { get; init; }

	public ChargeKind Charge { get; init; }

	const string Weapons = "objects/weapons/", Effects = "PlayerWeapons.", Installs = "Animations/Cutscenes/Prototype/Sq06/Prototype_Sq06_InstallsNeuromod_";

	static HandMove Move( string name, string arms, string its = null, params (float, string)[] sounds ) => new( name, arms, its ) { Sounds = sounds };
	static HandMove Draw( string arms, string its = null, params (float, string)[] sounds ) => new( "select", arms, its ) { Sounds = sounds, Whole = true };
	static HandMove Away( string arms ) => new( "unselect", arms ) { Whole = true };

	static readonly WeaponKind pistol = new( "pistol", "Silenced Pistol", Weapons + "pistol/1p/pistol1p.cdf", WeaponUse.Gun )
	{
		Pose = "pistol", Run = "run/1p_run_pistol", Sprint = "sprint/1p_sprint_pistol", Idle = "pistol/1p/wpn_1p_idle_pistol",
		Damage = 6, Spread = 0.9f, Growth = 1.6f, Reach = 15, Fades = 0.05f, Clip = 15, Delay = 0.2f, Mass = 2, Push = 250,
		Muzzle = new( 0, 0.286f, 0.117f ), Port = new( 0.012f, 0.093f, 0.117f ), Flash = Effects + "Pistol.Muzzle.MuzzleFlash_00", Shell = Effects + "Pistol.ShellEject.Shell_00",
		DryFire = "Play_WPN_Pistol_Dry_Fire", Equip = "Play_WPN_Pistol_Equip", People = (0, 25),
		Moves = new[]
		{
			Move( "fire", "fire/1p_fire_pistol", "pistol/1p/wpn_1p_fire_pistol", (0, "Play_WPN_Pistol_Fire_Silenced") ),
			Move( "reload", "reload/1p_reload_pistol", "pistol/1p/wpn_1p_reload_pistol", (0.2f, "Play_WPN_Pistol_Reload_A"), (0.9f, "Play_WPN_Pistol_Reload_B"), (1.6f, "Play_WPN_Pistol_Reload_C") ),
			Draw( "select/1p_select_pistol" ), Away( "unselect/1p_unselect_pistol" ),
		},
	};

	static readonly WeaponKind shotgun = new( "shotgun", "Shotgun", Weapons + "shotgun/1p/shotgun1p.cdf", WeaponUse.Gun )
	{
		Pose = "shotgun", Walk = "walk/1p_walk_shotgun", Run = "run/1p_run_shotgun", Sprint = "sprint/1p_sprint_shotgun", Idle = "shotgun/player/wpn_1p_idle_shotgun",
		Hold = Sandbox.WeaponHolds.Shotgun, Slot = 2, Mass = 4,
		Damage = 4.5f, Pellets = 9, Spread = 8, Growth = 1, Reach = 8, Fades = 0.1f, Range = 60, Clip = 4, Delay = 1, OneByOne = true, Push = 500,
		Muzzle = new( 0, 0.623f, 0.07f ), Port = new( 0.013f, 0.262f, 0.043f ), Flash = Effects + "Shotgun.muzzle_flash_01",
		DryFire = "Play_WPN_Shotgun_DryFire", People = (0, 10),
		Moves = new[]
		{
			Move( "fire", "fire/1p_fire_shotgun", "shotgun/player/wpn_1p_fire_shotgun", (0, "Play_WPN_Shotgun_Fire"), (0.42f, "Play_WPN_Shotgun_PumpIn"), (0.6f, "Play_WPN_Shotgun_PumpOut") ),
			Move( "reload_in", "reload/1p_reload_in_shotgun" ),
			Move( "reload", "reload/1p_reload_shotgun", "shotgun/player/wpn_1p_reload_shotgun", (0.19f, "Play_WPN_Shotgun_LoadBullet") ),
			Move( "reload_out", "reload/1p_reload_out_shotgun", "shotgun/player/wpn_1p_reload_out_shotgun", (0.04f, "Play_WPN_Shotgun_PumpIn"), (0.22f, "Play_WPN_Shotgun_PumpOut") ),
			Draw( "select/1p_select_shotgun" ), Away( "unselect/1p_unselect_shotgun" ),
		},
	};

	/// <summary>How long after they begin to throw or to put down a grenade it leaves the hand.</summary>
	public const float Thrown = 0.13f, Placed = 0.45f;

	static WeaponKind Grenade( string id, string title, string folder, string file, ChargeKind charge, string grip, string idle, string equip, string thrown, string placed, HandMove draw = null ) => new( id, title, $"{Weapons}{folder}/1p/{file}1p.cdf", WeaponUse.Grenade )
	{
		Pose = "grenade", Grip = grip, Run = "run/1p_run_grenade", Sprint = "sprint/1p_sprint_grenade", Idle = idle, Charge = charge,
		Hold = Sandbox.WeaponHolds.Throwable, Slot = 4, Mass = 3, Delay = 1.2f, Equip = equip,
		Moves = new[]
		{
			Move( "throw_in", "throw/1p_throw_in_grenade", null, (0, "Play_mvmt_foley_fast") ),
			Move( "throw_idle", "throw/1p_throw_idle_grenade" ),
			Move( "throw", "throw/1p_throw_grenade", null, (0, thrown) ) with { LetsGo = Thrown },
			Move( "cancel", "throw/1p_throw_cancel_grenade" ),
			Move( "deploy", "deploy/1p_deploy_grenade", null, (0.1f, placed) ) with { LetsGo = Placed },
			draw ?? Draw( "select/1p_select_grenade" ), Away( "unselect/1p_unselect_grenade" ),
		},
	};

	public static readonly WeaponKind[] All =
	{
		pistol,
		pistol with { Id = "pistol_golden", Title = "Golden Pistol", Skin = (Weapons + "pistol/1p/pistolgolden1p_01.skin", Weapons + "pistol/1p/pistolgolden1p_01.mtl"), Damage = 7, Reach = 20, People = null },
		shotgun,
		shotgun with { Id = "shotgun_margrave", Title = "Margrave Shotgun", Skin = (Weapons + "shotgun/1p/shotgunpreorder1p_01.skin", Weapons + "shotgun/1p/shotgunpreord1p_01.mtl"), Damage = 5, People = null },
		new( "gloo_cannon", "GLOO Cannon", Weapons + "googun/1p/googun1p.cdf", WeaponUse.Foam )
		{
			Pose = "googun", Walk = "walk/1p_walk_googun", Run = "run/1p_run_googun", Sprint = "sprint/1p_sprint_googun", Idle = "googun/1p/wpn_1p_idle_googun",
			Hold = Sandbox.WeaponHolds.Shotgun, Slot = 3, Mass = 6, Range = 40, Clip = 42, Delay = 1 / 9f, Automatic = true,
			Muzzle = new( -0.003f, 0.55f, 0.12f ), Flash = Effects + "GooGun.Gun.Muzzle_01", DryFire = "Play_WPN_AmberGun_OutOfAmmo", Equip = "Play_WPN_GooGun_Select_Combat",
			Moves = new[]
			{
				Move( "fire", "fire/1p_fire_googun", "googun/1p/wpn_1p_fire_googun" ),
				Move( "fire_out", "fire/1p_fire_out_googun", "googun/1p/wpn_1p_fire_out_googun" ),
				Move( "reload", "reload/1p_reload_googun", "googun/1p/wpn_1p_reload_googun", (0, "Play_WPN_GooGun_Reload_Pt1"), (0.4f, "Play_Player_WPN_AmberGun_Reload_LoadAmmo"), (0.9f, "Play_WPN_GooGun_Reload_Pt2"), (1.5f, "Play_WPN_GooGun_Reload_Pt3") ),
				Draw( "select/1p_select_googun" ), Away( "unselect/1p_unselect_googun" ),
			},
		},
		new( "qbeam", "Q-Beam", Weapons + "laser/1p/laser1p.cdf", WeaponUse.Beam )
		{
			Pose = "laser", Walk = "walk/1p_walk_laser", Run = "run/1p_run_laser", Sprint = "sprint/1p_sprint_laser", Idle = "laser/1p/wpn_1p_idle_laser",
			Hold = Sandbox.WeaponHolds.Rifle, Slot = 3, Mass = 9, Damage = 50, Range = 50, Clip = 100, Delay = 0.05f, Automatic = true, Push = 40,
			Muzzle = new( -0.168f, 1.14f, -0.107f ), DryFire = "Play_Instalaser_DryFire", Equip = "Play_Player_Arm_Instalaser",
			Moves = new[]
			{
				Move( "fire_in", "fire/1p_fire_in_laser", "laser/1p/wpn_1p_fire_in_laser" ),
				Move( "fire", "fire/1p_fire_laser", "laser/1p/wpn_1p_fire_laser" ),
				Move( "fire_out", "fire/1p_fire_out_laser", "laser/1p/wpn_1p_fire_out_laser" ),
				Move( "reload", "reload/1p_reload_laser", "laser/1p/wpn_1p_reload_laser", (0.05f, "Play_WPN_Laser_Reload_Pt1"), (1.2f, "Play_WPN_GooGun_Reload_Pt2"), (2, "Play_WPN_Laser_Reload_Pt3") ),
				Move( "reload_out", "reload/1p_reload_out_laser", "laser/1p/wpn_1p_reload_out_laser" ),
				Draw( "select/1p_select_laser" ), Away( "unselect/1p_unselect_laser" ),
			},
		},
		new( "stun_gun", "Disruptor Stun Gun", Weapons + "stungun/1p/stungun1p.cdf", WeaponUse.Stun )
		{
			Pose = "pistol", Run = "run/1p_run_pistol", Sprint = "sprint/1p_sprint_pistol", Idle = "stungun/1p/wpn_1p_idle_stungun",
			Damage = 18, Range = 7.5f, Clip = 4, Delay = 0.65f, Mass = 2, Muzzle = new( 0, 0.2205f, 0.1175f ), Flash = Effects + "StunGun.Firing_00", DryFire = "Play_Taser_DryFire",
			Moves = new[]
			{
				Move( "fire_in", "fire/1p_fire_in_stungun", null, (0.1f, "Play_WPN_Taser_Prime") ),
				Move( "charged", "fire/1p_fire_stungun" ),
				Move( "fire", "fire/1p_fire_out_stungun", null, (0, "Play_Taser_Fire") ),
				Move( "cancel", "fire/1p_fire_cancel_stungun", null, (0, "Play_WPN_Taser_Cancel_Charge") ),
				Move( "reload", "reload/1p_reload_stungun", "stungun/1p/wpn_1p_reload_stungun", (0.4f, "Play_Player_WPN_StunGun_Reload_LeverIn"), (0.6f, "Play_Player_WPN_StunGun_Reload_Snap"), (0.7f, "Play_Player_WPN_StunGun_Reload_SlideRattle"), (1.7f, "Play_Player_WPN_StunGun_Reload_Slide"), (2.4f, "Play_Player_WPN_StunGun_Reload_FinalClench"), (2.6f, "Play_Player_WPN_StunGun_Reload_ElectricSnap") ),
				Draw( "select/1p_select_pistol" ), Away( "unselect/1p_unselect_pistol" ),
			},
		},
		new( "boltcaster", "Huntress Boltcaster", Weapons + "toygun/1p/toygun1p.cdf", WeaponUse.Dart )
		{
			Pose = "shotgun", Grip = "toygun", Run = "run/1p_run_shotgun", Sprint = "sprint/1p_sprint_shotgun", Idle = "toygun/1p/wpn_1p_idle_toygun",
			Hold = Sandbox.WeaponHolds.Shotgun, Slot = 5, Mass = 2, Damage = 1, Range = 60, Clip = 10, Delay = 1, Muzzle = new( 0, 0.512f, 0.11f ), DryFire = "Play_WPN_NarfGun_DryFire", Equip = "Play_WPN_NarfGun_Equip",
			Moves = new[]
			{
				Move( "fire", "fire/1p_fire_toygun", "toygun/1p/wpn_1p_fire_toygun", (0.01f, "Play_NarfGun_Fire"), (0.31f, "Play_WPN_NarfGun_Pump") ),
				Move( "reload", "reload/1p_reload_toygun", "toygun/1p/wpn_1p_reload_toygun", (0.29f, "Play_WPN_NarfGun_Reload_Pt01"), (1.1f, "Play_WPN_NarfGun_Reload_Pt02") ),
				Draw( "select/1p_select_shotgun" ), Away( "unselect/1p_unselect_shotgun" ),
			},
		},
		new( "wrench", "Wrench", Weapons + "wrench/1p/wrench1p.cdf", WeaponUse.Wrench )
		{
			Pose = "wrench", Walk = "walk/1p_walk_wrench", Run = "run/1p_run_wrench", Sprint = "sprint/1p_sprint_wrench",
			Hold = Sandbox.WeaponHolds.Melee, Slot = 0, Mass = 3, Damage = 10, Range = 2.1f, Delay = 0.5f, Push = 250, Equip = "Play_Player_Arm_Wrench",
			Moves = new[]
			{
				Move( "swing_0", "melee/1p_melee_leftright_a_wrench" ), Move( "swing_1", "melee/1p_melee_rightleft_a_wrench" ),
				Move( "in_0", "melee/1p_melee_in_leftright_a_wrench" ), Move( "in_1", "melee/1p_melee_in_rightleft_a_wrench" ),
				Move( "hold_0", "melee/1p_melee_loop_leftright_a_wrench" ), Move( "hold_1", "melee/1p_melee_loop_rightleft_a_wrench" ),
				Move( "out_0", "melee/1p_melee_out_leftright_a_wrench" ), Move( "out_1", "melee/1p_melee_out_rightleft_a_wrench" ),
				// On something hard
				Move( "hit_0_a", "melee/1p_melee_bighit_leftright_a_wrench" ), Move( "hit_0_b", "melee/1p_melee_bighit_leftright_b_wrench" ),
				Move( "hit_1_a", "melee/1p_melee_bighit_rightleft_a_wrench" ), Move( "hit_1_b", "melee/1p_melee_bighit_rightleft_b_wrench" ), Move( "hit_1_c", "melee/1p_melee_bighit_rightleft_c_wrench" ),
				// And on somebody
				Move( "struck_0_a", "melee/1p_melee_bighit_enemy_leftright_a_wrench" ), Move( "struck_0_b", "melee/1p_melee_bighit_enemy_leftright_b_wrench" ),
				Move( "struck_1_a", "melee/1p_melee_bighit_enemy_rightleft_a_wrench" ), Move( "struck_1_b", "melee/1p_melee_bighit_enemy_rightleft_b_wrench" ), Move( "struck_1_c", "melee/1p_melee_bighit_enemy_rightleft_c_wrench" ),
				Draw( "fastselect/1p_fastselect_wrench" ), Away( "unselect/1p_unselect_wrench" ),
			},
		},
		new( "dual_wrenches", "Dual Wrenches", Weapons + "wrench/1p/wrench1p.cdf", WeaponUse.Wrench )
		{
			Pose = "dualwrench", Run = "run/1p_run_dualwrench", Sprint = "sprint/1p_sprint_dualwrench", Both = true,
			Hold = Sandbox.WeaponHolds.Melee, Slot = 0, Mass = 6, Damage = 8, Range = 2.1f, Delay = 0.38f, Push = 220, Equip = "Play_Player_Arm_Wrench",
			Moves = Enumerable.Range( 0, 7 ).SelectMany( x => new[]
				{
					Move( $"swing_{x}", $"melee/1p_melee_{(char)('a' + x)}_dualwrench" ), Move( $"hit_{x}_a", $"melee/1p_melee_bighit_{(char)('a' + x)}_dualwrench" ),
					Move( $"struck_{x}_a", $"melee/1p_melee_bighit_enemy_{(char)('a' + x)}_dualwrench" ),
				} ).Append( Draw( "select/1p_select_dualwrench" ) ).Append( Away( "unselect/1p_unselect_dualwrench" ) ).ToArray(),
		},
		// It isn't for hands in the game, other than in one scene. It's held by its handle, with what one looks into towards oneself
		new( "neuromod", "Typhon Neuromod", "objects/accessories/neuromod/neuromod.cdf", WeaponUse.Neuromod )
		{
			InOwnHands = true, Run = "", Sprint = "", Hold = Sandbox.WeaponHolds.Pistol, Slot = 5, Mass = 1, Delay = 0.5f, Equip = "Play_Pickup_Neuromod",
			Moves = new[]
			{
				new HandMove( "install", null, Installs + "Start_Neuromod.caf" )
				{
					End = new( 0, 0.169f, 0.16f ), Lifts = new HandMove.Lift[] { new( 0, 0, 0.2f, 3.9f ), new( 0.65f, 1, 0.2f, 4.4f ), new( 1.35f, 1, 0.19f, 5.3f ), new( 1.6f, 1, 0.22f, 5.6f ), new( 1.8f, 1, 0.01f, 6 ), new( 2.5f, 1, 0, 7 ) },
					Sounds = new (float, string)[] { (0, "Play_mvmt_foley_fast"), (0.5f, "Play_Transcribe_Install_Neuromod"), (1.75f, "Play_Player_Vox_Pain_Neuromod_In") },
				},
				Draw( null ), Away( null ),
			},
		},
		Grenade( "emp_charge", "EMP Charge", "empgrenade", "empgrenade", ChargeKind.Emp, "emp", "empgrenade/1p/wpn_1p_idle_emp", "Play_Grenade_EMP_Select", "Play_Grenade_Throw", "Play_Grenade_EMP_Deploy" ),
		Grenade( "typhon_lure", "Typhon Lure", "alienlure", "alienlure", ChargeKind.Lure, "lure", "alienlure/1p/wpn_1p_idle_lure", "Play_WPN_Grenade_Lure_Unholster", "Play_Grenade_Throw", "Play_Grenade_Lure_Deploy", Draw( "select/1p_select_grenade", "alienlure/1p/wpn_1p_select_lure" ) ),
		Grenade( "recycler_charge", "Recycler Charge", "recyclergrenade", "recyclergrenade", ChargeKind.Recycler, null, "recyclergrenade/1p/wpn_1p_idle_recycler", "Play_Recycler_Grenade_Equip", "Play_Recycler_Grenade_Throw", "Play_Recycler_Grenade_Deploy" ),
		Grenade( "nullwave_transmitter", "Nullwave Transmitter", "nullwave_transmitter", "nullwave", ChargeKind.Nullwave, "null", "nullwave_transmitter/1p/wpn_1p_idle_nullwave", "Play_Nullwave_Select", "Play_Nullwave_Throw", "Play_Grenade_Lure_Deploy" ),
	};

	public static WeaponKind Get( string id ) => All.FirstOrDefault( x => x.Id == id );
}
