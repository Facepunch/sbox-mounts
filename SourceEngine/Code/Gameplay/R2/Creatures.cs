using Sandbox.Npcs.Layers;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's prowler (npc_prowler, from scripts/aisettings/npc_prowler.txt with its single-player values): wildlife
/// that hunts everyone, with 280 health and a 160 degree combat field of view. Within its 80 unit MeleeRange it claws
/// (ACT_MELEE_ATTACK1, landing at the clip's two AE_MELEE_HIT events, its MeleeMaxCombo of 2) for 15 to 20 every 1.5
/// seconds, and from further off, up to its 240 unit MeleeChargeRange, leaps (ACT_MELEE_CHARGE) for 25 every 3 seconds.
/// It trots and runs at its clips' ground speeds and dies on the grunt's death clips, which it has its own of.
/// The Reaper (npc_super_spectre) is an IMC robot with 3000 health that ground-slams (ACT_MELEE_ATTACK1, striking at its
/// AE_RADIUS_DAMAGE_DEF event) for 20 to 30 when an enemy is within 150 units, hitting everyone within 120 all round
/// (MeleeCosAngleRange -1) and knocking them back.
/// </summary>
[Library]
public static class Creatures
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "r2", EntityKind.Npc, "prowler", "Prowler", "models/creatures/prowler/r2_prowler.mdl", "pr_idle_alert" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( radius: 30, height: 64 );
				p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 160;
				npc.Health = 280;
				// MeleeDamageMin/Max 15 to 20, rolled per hit in the game.
				npc.AttackDamage = 17.5f;
				npc.AttackRange = 80;
				// MeleeDamageRadius
				npc.MeleeRange = 60;
				npc.AttackInterval = 1.5f;
				npc.EyeHeight = 48;
				npc.Voice = "prowler_vocal";
				// MeleeChargeRange, meleeChargeInterval and MeleeChargeDamageMin/Max [$sp]; MeleeChargeDamageRadius.
				var leap = p.Root.AddComponent<Strike>();
				leap.Activity = "ACT_MELEE_CHARGE";
				leap.HitActivity = "ACT_MELEE_CHARGE_HIT";
				leap.MissActivity = "ACT_MELEE_CHARGE_MISS";
				leap.MinRange = 80;
				leap.MaxRange = 240;
				leap.Interval = 3;
				leap.Damage = 25;
				leap.Radius = 60;
				leap.Knockback = 0;
				p.Root.AddComponent<HideCrit>();
				p.Root.AddComponent<DeathAnimation>();
				p.Box( 60, 64 );
			}
		};

		yield return new( "r2", EntityKind.Npc, "reaper", "Reaper", "models/robots/super_spectre/super_spectre_v1.mdl", "sspec_idle" )
		{
			Build = p =>
			{
				var npc = p.Npc<CreatureNpc>();
				p.Navigation( radius: 45, height: 134 );
				p.Root.GetComponent<SensesLayer>( true ).FieldOfView = 160;
				// IMC: hostile to the player and the Militia, not to grunts.
				npc.HatesCombine = false;
				npc.Health = 3000;
				// The slam is the Strike below; the creature's own single-target melee never fires, but its range sets the chase.
				npc.AttackRange = 150;
				npc.AttackInterval = float.MaxValue;
				// MeleeDamageMin/Max [$sp] 20 to 30 within MeleeRange 150, MeleeDamageRadius 120 all round; landing at
				// sspec_attack_groundslam's AE_RADIUS_DAMAGE_DEF.
				var slam = p.Root.AddComponent<Strike>();
				slam.Activity = "ACT_MELEE_ATTACK1";
				slam.MaxRange = 150;
				slam.Interval = 1;
				slam.Damage = 25;
				slam.Radius = 120;
				slam.AllRound = true;
				slam.Travels = false;
				p.Root.AddComponent<HeavyArmor>();
				npc.EyeHeight = 110;
				p.Root.AddComponent<HideCrit>();
				p.Root.AddComponent<DeathAnimation>();
				p.Box( 90, 134 );
			}
		};
	}
}

/// <summary>
/// ArmorType heavy [$sp]: a hit from a Titanfall weapon does its damage_heavyarmor_nontitan_scale of its damage (the
/// R-201's 0.35), as the game scales small arms against reapers.
/// </summary>
[Title( "Titanfall 2 Heavy Armor" )]
[Category( "Titanfall 2" )]
public sealed class HeavyArmor : Component, Component.IDamageable.IEvents
{
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( e.Victim == GameObject && e.DamageInfo?.Weapon?.GetComponent<Weapon>()?.Setup.Data is WeaponScriptData script )
			e.AcceptedDamage *= script.HeavyArmorScale;
	}
}
