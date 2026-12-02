using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's infantry, set up from scripts/aisettings with the single-player values. Grunts (npc_soldier): 90 health,
/// HULL_HUMAN, a 180 degree combat field of view and 5000 units of combat sight (LookDistDefault_Combat). Their weapons
/// are the defaults sp/_sp_loadouts.nut gives the first level: an R-201 for riflemen, a CAR for SMG grunts and an EVA-8
/// for shotgunners. IMC grunts are the player's enemies and Militia ones their allies, as in the campaign.
/// Spectres (npc_spectre) and stalkers (npc_stalker) are IMC robots on the same human activity set: a spectre has 130
/// health and an R-201 (sp_crashsite's default), a stalker 250 health and an L-STAR (sp_sewers1's), both their aisettings
/// DefaultWeapon too. Neither sets a look distance: the spectre sees to its NoticeDistFar_Combat (2500), the stalker,
/// which has none, to the shared default.
/// </summary>
[Library]
public static class Soldiers
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return Grunt( "imc_grunt", "IMC Grunt", "models/humans/grunts/imc_grunt_rifle.mdl", "mp_weapon_rspn101", Factions.Enemy, "diag_imc_grunt{0}_bc" );
		yield return Grunt( "imc_grunt_smg", "IMC Grunt (SMG)", "models/humans/grunts/imc_grunt_smg.mdl", "mp_weapon_car", Factions.Enemy, "diag_imc_grunt{0}_bc" );
		yield return Grunt( "imc_grunt_shotgun", "IMC Grunt (Shotgun)", "models/humans/grunts/imc_grunt_shotgun.mdl", "mp_weapon_shotgun", Factions.Enemy, "diag_imc_grunt{0}_bc" );
		yield return Grunt( "militia_grunt", "Militia Grunt", "models/humans/grunts/mlt_grunt_rifle.mdl", "mp_weapon_rspn101", Factions.Ally, null );
		// PainOnRepeatDamageThreshold [$sp] 70 and 75; FOV_Combat_Near_Horz [$sp] 180 and 130.
		yield return Infantry( "spectre", "Spectre", "models/robots/spectre/imc_spectre.mdl", "CQB_Idle", "mp_weapon_rspn101", Factions.Enemy,
			health: 130, pain: 70, fov: 180, sight: 2500, voice: "diag_imc_spectre_gs" );
		yield return Infantry( "stalker", "Stalker", "models/robots/stalker/robot_stalker.mdl", "st_idle", "mp_weapon_lstar", Factions.Enemy,
			health: 250, pain: 75, fov: 130, sight: null );
	}

	static EntityDefinition Grunt( string name, string title, string model, string weapon, string faction, string voice ) =>
		Infantry( name, title, model, "CQB_Idle_MP", weapon, faction, health: 90, pain: 39, fov: 180, sight: 5000, voice, "npc_grunt_pain" );

	static EntityDefinition Infantry( string name, string title, string model, string preview, string weapon, string faction,
		float health, float pain, float fov, float? sight, string voice = null, string painSound = null ) => new( "r2", EntityKind.Npc, name, title, model, preview )
	{
		Build = p =>
		{
			var npc = p.Npc<CombatNpc>();
			// HULL_HUMAN is 32 x 32 x 72.
			p.Navigation( radius: 16, height: 72, opensDoors: true );
			var senses = p.Root.GetComponent<SensesLayer>( true );
			senses.FieldOfView = fov;
			if ( sight.HasValue )
				senses.SightRange = sight.Value;
			npc.Faction = faction;
			// Both sides fight the planet's wildlife (prowlers), which attacks everyone.
			npc.HostileTo = [Factions.Monster];
			npc.Health = health;
			// MeleeDamageMin/Max [$sp], 53 for all three: an elbow strike, kick or punch (ACT_MELEE_ATTACK1) when an enemy is right in front of it.
			npc.Kicks = true;
			npc.KickDamage = 53;
			// PainOnRepeatDamageThreshold [$sp] over RepeatDamageTimeInterval (the grunt's 8; the robots don't set one); PainOnSurpriseHit.
			npc.PainThreshold = pain;
			npc.PainWindow = 8;
			p.Root.AddComponent<HideCrit>();
			var vocals = p.Root.AddComponent<Vocals>();
			vocals.Voice = voice;
			vocals.Voices = 6;
			vocals.PainSound = painSound;
			p.Root.AddComponent<SoldierAnimator>();
			p.Root.AddComponent<DeathAnimation>();
			p.Box( 32, 72 );
			// The weapons come from Titanfall's weapon scripts; one without its weapon still stands and moves.
			if ( p.WeaponChoices( weapon ).Count > 0 )
				npc.Weapon = p.Equip( weapon );
		}
	};
}

/// <summary>
/// Hides the NPC model's "hitpoints" bodygroup (the stalker's glowing weak points) once it has loaded, as the game's HideCrit
/// does (_utility.gnut); its scripts only show them with ShowCrit.
/// </summary>
[Title( "Titanfall 2 Hide Crit" )]
[Category( "Titanfall 2" )]
public sealed class HideCrit : Component
{
	protected override void OnUpdate()
	{
		if ( GetComponent<BaseNpc>()?.Renderer is not { Model: { IsError: false } model } renderer )
			return;
		if ( model.Parts.Get( "hitpoints" ) is not null )
			renderer.SetBodyGroup( "hitpoints", 1 );
		Enabled = false;
	}
}
