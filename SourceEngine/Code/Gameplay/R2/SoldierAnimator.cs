using System;

namespace Source1.R2;

/// <summary>
/// Animates a Titanfall 2 human NPC from its model's activities rather than HL2's acttable: Source's NPC set, which grunts
/// carry in pete_core (ACT_IDLE, ACT_IDLE_COMBAT, ACT_WALK/_AIM, ACT_RUN/_AIM over move_yaw, ACT_RANGE_ATTACK1, ACT_RELOAD,
/// ACT_GESTURE_RANGE_ATTACK1 and ACT_GESTURE_RELOAD), falling back to the shared MP set (ACT_MP_*). Each activity's
/// sequence is chosen by activity modifiers as the game chooses it: the weapon's class name (some clips are the CAR's or
/// the R-97's own), "pistol" or "rocket" for those weapons, and "ads" for the MP set's aimed variants.
/// </summary>
[Title( "Titanfall 2 Soldier Animator" )]
[Category( "Titanfall 2" )]
public sealed class SoldierAnimator : NpcAnimator
{
	static readonly string[] Pistols = ["mp_weapon_semipistol", "mp_weapon_autopistol", "mp_weapon_wingman", "mp_weapon_shotgun_pistol"];
	static readonly string[] Rockets = ["mp_weapon_rocket_launcher", "mp_weapon_smr", "mp_weapon_mgl", "mp_weapon_epg", "mp_weapon_arc_launcher"];

	/// <summary>The weapon's script class: the name of the prefab it came from, such as mp_weapon_rspn101.</summary>
	static string WeaponClass( BaseCombatWeapon weapon ) =>
		weapon?.GameObject.PrefabInstanceSource is { Length: > 0 } source ? System.IO.Path.GetFileNameWithoutExtension( source ) : "";

	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		var weaponClass = WeaponClass( weapon );
		var modifiers = new List<string>();
		if ( weaponClass.Length > 0 )
			modifiers.Add( weaponClass );
		if ( Pistols.Contains( weaponClass, StringComparer.OrdinalIgnoreCase ) )
			modifiers.Add( "pistol" );
		if ( Rockets.Contains( weaponClass, StringComparer.OrdinalIgnoreCase ) )
			modifiers.Add( "rocket" );
		var aimed = modifiers.Append( "ads" ).ToArray();
		string Clip( string activity, IReadOnlyCollection<string> active ) => sequences.FindActivity( activity, active );

		// The NPC set first (pete_core's CQB_* and gun_* sequences: the runs are grids over move_yaw, so they aim any way),
		// then the shared MP set for human models that only carry that.
		var idle = Clip( "ACT_IDLE", modifiers ) ?? Clip( "ACT_MP_STAND_IDLE", modifiers );
		var walk = Clip( "ACT_WALK", modifiers ) ?? Clip( "ACT_MP_WALK_FORWARD", modifiers );
		var run = Clip( "ACT_RUN", modifiers ) ?? Clip( "ACT_MP_RUN_FORWARD", modifiers );
		var clips = new NpcActivities(
			Idle: idle,
			AngryIdle: Clip( "ACT_IDLE_COMBAT", modifiers ) ?? Clip( "ACT_MP_STAND_IDLE", aimed ) ?? idle,
			Attack: Clip( "ACT_RANGE_ATTACK1", modifiers ),
			Reload: Clip( "ACT_RELOAD", modifiers ),
			Walk: walk,
			WalkAim: Clip( "ACT_WALK_AIM", modifiers ) ?? Clip( "ACT_MP_WALK_FORWARD", aimed ) ?? walk,
			Run: run,
			RunAim: Clip( "ACT_RUN_AIM", modifiers ) ?? Clip( "ACT_MP_RUN_FORWARD", aimed ) ?? run );
		var shot = sequences.FindActivity( "ACT_GESTURE_RANGE_ATTACK1", modifiers, delta: true )
			?? sequences.FindActivity( "ACT_MP_ATTACK_STAND_PRIMARYFIRE", modifiers, delta: true );
		var reload = Clip( "ACT_GESTURE_RELOAD", modifiers ) ?? sequences.FindActivity( "ACT_GESTURE_RELOAD", modifiers, delta: true )
			?? Clip( "ACT_MP_RELOAD_STAND", modifiers );
		string[] shots = shot is null ? [] : [shot];
		return new NpcWeaponLayers( clips )
		{
			// Standing it plays the full-body reload; walking and running it reloads over the legs.
			Reloads = [reload, reload, reload],
			Shots = [[], shots, shots],
		};
	}
}
