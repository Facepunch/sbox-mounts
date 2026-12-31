using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>
/// Clean-room C# representation of retail JKDF2 actor_*.cog behaviors
/// (damage multipliers, weapon drops, limb dismemberment, Force disarm).
/// </summary>
public sealed record SithActorProfile(
	float SaberDamageMultiplier = 2.0f,
	float EnergyDamageMultiplier = 1.0f,
	float ImpactDamageMultiplier = 1.0f,
	float BlastDamageMultiplier = 1.0f,
	float FireDamageMultiplier = 1.0f,
	Type DropWeaponType = null,
	string DropModelOverride = null,
	int DropAmmoAmount = 0,
	bool AmputateWeaponOnDeath = true,
	float SaberDismemberChance = 0f,
	string DismemberLimbModel = null,
	bool DropLiveGrenadeOnDeath = false,
	float DropLiveGrenadeChance = 0f,
	string ExplodeTemplateOverride = null,
	bool EjectPilotOnDeath = false )
{
	public static SithActorProfile Resolve( string cogName, string templateName )
	{
		var cog = (cogName ?? string.Empty).ToLowerInvariant();
		var tpl = (templateName ?? string.Empty).ToLowerInvariant();

		if ( tpl == "bosskrld" )
		{
			// Retail Bossk with Rail Detonator: 2x saber, 5% Trandoshan arm dismemberment, drops +DRailGun (+3 rail charges).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithRailDetonator ),
				DropAmmoAmount: 3,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: "bslimb.3do" );
		}

		if ( cog.Contains( "actor_bs" ) || tpl == "bossk" )
		{
			// Retail actor_bs.cog: 2x saber, 5% Trandoshan arm dismemberment (+bslimb), drops +DConcRifle (+16 power cells).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithConcussionRifle ),
				DropAmmoAmount: 16,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: "bslimb.3do" );
		}

		if ( cog.Contains( "actor_s3" ) || tpl == "stormtroop4" )
		{
			// Retail actor_s3.cog: 2x saber damage, 5% saber-kill arm amputation (+stormlimb), drops +DRailGun (+3 rail charges).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithRailDetonator ),
				DropAmmoAmount: 3,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: "stlimb.3do" );
		}

		if ( cog.Contains( "actor_s2" ) || tpl == "stormtroop3" )
		{
			// Retail actor_s2.cog: 2x saber damage, 5% saber-kill arm amputation (+stormlimb), drops +DRepeaterGun (+12 power cells).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithRepeater ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: "stlimb.3do" );
		}

		if ( cog.Contains( "actor_st" ) || tpl.StartsWith( "stormtroop" ) || tpl == "20storm" || tpl == "rstorm" )
		{
			// Retail actor_st.cog: 2x saber damage, 5% saber-kill arm amputation (+stormlimb), drops +DSTrifle (+12 energy).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithStormtrooperRifle ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: "stlimb.3do" );
		}

		if ( cog.Contains( "actor_io" ) || tpl.StartsWith( "iofficer" ) )
		{
			// Retail actor_io.cog: 2x saber damage, drops +DGreedoPistol (pow_bryar.cog -> usable Bryar + 10 energy, ggun.3do).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithBryarPistol ),
				DropModelOverride: "ggun.3do",
				DropAmmoAmount: 10,
				AmputateWeaponOnDeath: true );
		}

		if ( cog.Contains( "actor_i2" ) || tpl == "icommandorpt" )
		{
			// Retail actor_i2.cog: 2x saber damage, drops +DRepeaterGun (+12 power cells).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithRepeater ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true );
		}

		if ( cog.Contains( "actor_ic" ) || tpl == "icommando" || tpl == "jake" )
		{
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithStormtrooperRifle ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true );
		}

		if ( cog.Contains( "actor_gr" ) || tpl == "greedo" )
		{
			// Retail actor_gr.cog: 2x saber damage, drops +DGreedoPistol (usable Bryar + 10 energy, ggun.3do).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithBryarPistol ),
				DropModelOverride: "ggun.3do",
				DropAmmoAmount: 10,
				AmputateWeaponOnDeath: true );
		}

		if ( cog.Contains( "actor_rb" ) || tpl is "reeyeesgun" or "reeyeesbhgun" )
		{
			// Retail actor_rb.cog: 2x saber, 5% arm dismemberment (+rylimb/+rhlimb), drops +DSTrifle (+12 energy).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithStormtrooperRifle ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: tpl == "reeyeesgun" ? "rylimb.3do" : "rhlimb.3do" );
		}

		if ( cog.Contains( "actor_rf" ) || tpl is "reeyeesfist" or "reeyeesbhfist" or "reeyeescw" )
		{
			// Retail actor_rf.cog: 2x saber, 5% arm dismemberment (+rylimb/+rhlimb), unarmed brawler.
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				AmputateWeaponOnDeath: false,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: tpl.Contains( "bh" ) ? "rhlimb.3do" : "rylimb.3do" );
		}

		if ( cog.Contains( "actor_ry" ) || tpl is "reeyees" or "reeyeesbh" or "reeyeess" or "reeyeesbhs" )
		{
			// Retail actor_ry.cog: 2x saber, 5% arm dismemberment, drops thermal detonators OR 30% live 3s ticking +spec_grenade!
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithThermalDetonator ),
				DropModelOverride: "detp.3do",
				DropAmmoAmount: 3,
				AmputateWeaponOnDeath: false,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: tpl.Contains( "bh" ) ? "rhlimb.3do" : "rylimb.3do",
				DropLiveGrenadeOnDeath: true,
				DropLiveGrenadeChance: 0.30f );
		}

		if ( cog.Contains( "actor_tb" ) || tpl is "tuskangun" or "tuskanbhgun" )
		{
			// Retail actor_tb.cog: 2x saber, 5% arm dismemberment (+tklimb/+thlimb), drops +DSTrifle (+12 energy).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithStormtrooperRifle ),
				DropAmmoAmount: 12,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: tpl == "tuskangun" ? "tklimb.3do" : "thlimb.3do" );
		}

		if ( cog.Contains( "actor_tk" ) || tpl is "tuskan" or "tuskanbh" )
		{
			// Retail actor_tk.cog: 2x saber, 5% arm dismemberment (+tklimb/+thlimb), drops +dcrossbow (+8 power cells).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				DropWeaponType: typeof( SithBowcaster ),
				DropAmmoAmount: 8,
				AmputateWeaponOnDeath: true,
				SaberDismemberChance: 0.05f,
				DismemberLimbModel: tpl == "tuskan" ? "tklimb.3do" : "thlimb.3do" );
		}

		if ( cog.Contains( "actor_gg" ) || tpl == "gammorean" )
		{
			// Retail actor_gg.cog: 2x saber damage, 50% impact/melee resistance (BitTest(0x01)).
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false );
		}

		if ( tpl is "yun" or "yun2" or "boc" or "maw" or "jerec" or "gorc" or "pic" or "sariss" )
		{
			// Retail darkjedi_*.cog: 50% energy/impact, 90% blast/fire resistance, full saber/force damage.
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				EnergyDamageMultiplier: 0.5f,
				ImpactDamageMultiplier: 0.5f,
				BlastDamageMultiplier: 0.1f,
				FireDamageMultiplier: 0.1f,
				AmputateWeaponOnDeath: false );
		}

		if ( cog.Contains( "actor_atst" ) || cog.Contains( "actor_iatst" ) || cog.Contains( "actor_jatst" ) || tpl == "atst" )
		{
			// Retail actor_atst.cog: immune to impact (0x), 25% energy, 50% saber, 100% blast; explodes & 60% ejects live commando pilot!
			return new SithActorProfile(
				SaberDamageMultiplier: 0.5f,
				EnergyDamageMultiplier: 0.25f,
				ImpactDamageMultiplier: 0.0f,
				BlastDamageMultiplier: 1.0f,
				FireDamageMultiplier: 1.0f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+atst_exp",
				EjectPilotOnDeath: true );
		}

		if ( cog.Contains( "actor_pd" ) || tpl == "probedroid" )
		{
			// Retail actor_pd.cog: 50% impact resistance, explodes (+probedroid_exp, 40 dmg).
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+probedroid_exp" );
		}

		if ( cog.Contains( "actor_re" ) || tpl == "remote" )
		{
			// Retail actor_re.cog: 50% impact & energy resistance, pops on death (+remote_exp).
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				EnergyDamageMultiplier: 0.5f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+remote_exp" );
		}

		if ( cog.Contains( "actor_sd" ) || tpl == "robotsentry" )
		{
			// Retail actor_sd.cog: 50% impact resistance, explodes (+sentry_exp).
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+sentry_exp" );
		}

		if ( cog.Contains( "actor_kd" ) || tpl == "kelldragon" )
		{
			// Retail actor_kd.cog: 100% IMMUNE to energy/blasters (0x), 80% resistant to blasts/fire (0.2x), full saber/melee!
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				EnergyDamageMultiplier: 0.0f,
				ImpactDamageMultiplier: 1.0f,
				BlastDamageMultiplier: 0.2f,
				FireDamageMultiplier: 0.2f,
				AmputateWeaponOnDeath: false );
		}

		if ( cog.Contains( "actor_mailoc" ) || tpl is "mynok" or "sucker" or "octopus" )
		{
			return new SithActorProfile(
				SaberDamageMultiplier: 1.5f,
				AmputateWeaponOnDeath: false );
		}

		if ( cog.Contains( "actor_mb" ) || tpl == "mousebot" )
		{
			// Retail actor_mb.cog: tiny mouse droid pops on death (+mouse_exp).
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+mouse_exp" );
		}

		if ( cog.Contains( "actor_go" ) || tpl is "powerdroid" or "powerdroid45" )
		{
			// Retail actor_go.cog: Gonk droid pops (+gonk_exp) and has 50% impact resistance.
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+gonk_exp" );
		}

		if ( cog.Contains( "actor_r2" ) || cog.Contains( "actor_r5" ) || tpl is "r2" or "r5" )
		{
			// Retail actor_r2.cog / actor_r5.cog: astromech explodes (+r2r5_exp), 50% impact resistance.
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+r2r5_exp" );
		}

		if ( cog.Contains( "actor_c3po" ) || tpl == "seethreepio" )
		{
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.5f,
				AmputateWeaponOnDeath: false );
		}

		if ( cog.Contains( "actor_pm" ) || cog.Contains( "actor_pf" ) || cog.Contains( "actor_ug" ) ||
			tpl is "man1" or "man2" or "woman1" or "woman2" or "ug" )
		{
			return new SithActorProfile(
				SaberDamageMultiplier: 2.0f,
				AmputateWeaponOnDeath: false );
		}

		if ( cog.Contains( "turret" ) || tpl.Contains( "turret" ) )
		{
			// Retail class_boxturret / class_roundturret: impact immune, explodes (+turret_exp).
			return new SithActorProfile(
				SaberDamageMultiplier: 1.0f,
				ImpactDamageMultiplier: 0.0f,
				AmputateWeaponOnDeath: false,
				ExplodeTemplateOverride: "+turret_exp" );
		}

		return new SithActorProfile();
	}
}
