using Sandbox.Animation;

namespace Source1.L4d2;

[WeaponHoldPose( "smg", "rifle", "pistol", "pumpshotgun", "shotgun", "gren", "firstaidkit", "pills", "adrenaline", "sniper", "sniper_military", "rifle_sg552", "gascan", "o2", "gnome", "cola", "upgradepack", "defibrillator", "grenade_launcher", "chainsaw", "baseball_bat", "cricket_bat", "crowbar", "electric_guitar", "fireaxe", "frying_pan", "golfclub", "katana", "knife", "machete", "pitchfork", "shovel", "tonfa" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Valve.Left4Dead2>
{
	protected override Graph Build( string hold ) => hold switch
	{
		"chainsaw" => BuildChainsaw(),
		var melee when Host.FindWeaponScript( null, null, null, melee ) is WeaponData { MeleeSwings.Length: > 0 } data => BuildMelee( data ),
		"grenade_launcher" => L4d.HumanWeaponPose.Build( Host, "pumpshotgun", "survivor_coach", ReloadSoundEvent.Bake, reloadFamily: "GRENADE_LAUNCHER" ),
		"upgradepack" or "defibrillator" => BuildEquipment( hold == "upgradepack" ),
		"gnome" => L4d.HumanWeaponPose.Build( Host, hold, "survivor_coach", carryFamily: "GNOME" ),
		"cola" => L4d.HumanWeaponPose.Build( Host, hold, "survivor_coach", idleFamily: "FIRSTAIDKIT", carryFamily: "COLA" ),
		"rifle_sg552" => L4d.HumanWeaponPose.Build( Host, "rifle", "survivor_coach", ReloadSoundEvent.Bake, alternateFamily: "SNIPER_MILITARYZOOMED" ),
		"sniper_military" => L4d.HumanWeaponPose.Build( Host, "sniper", "survivor_coach", ReloadSoundEvent.Bake, idleFamily: "SNIPER_MILITARY", alternateFamily: "SNIPER_MILITARYZOOMED" ),
		_ => L4d.HumanWeaponPose.Build( Host, hold, "survivor_coach", ReloadSoundEvent.Bake, hold == "adrenaline" ? "ACT_TERROR_USE_ADRENALINE" : null )
	};

	Graph BuildMelee( WeaponData data )
	{
		var donor = Model.Load( $"mount://{Host.Ident}/models/survivors/survivor_coach.mdl.vmdl" );
		var sequences = ModelSequences.Of( donor );
		return HumanHoldGraph.Build( donor, sequences.FindActivity( data.MeleeIdle ), sequences.FindActivity( data.MeleeCrouch ),
			null, null, false, "ValveBiped.weapon_bone",
			source: Host.BuiltAnimations( donor.ResourcePath ), parentPitch: true, alternateAttack: (sequences.FindActivity( data.MeleeShove ), null ),
			swings: data.MeleeSwings.Select( s => (sequences.FindActivity( s.BodyIdleAttack ), sequences.FindActivity( s.BodyMovingAttack )) ).ToArray() );
	}

	Graph BuildChainsaw()
	{
		var donor = Model.Load( $"mount://{Host.Ident}/models/survivors/survivor_coach.mdl.vmdl" );
		var seq = ModelSequences.Of( donor );
		return HumanHoldGraph.Build( donor, seq.FindActivity( "ACT_IDLE_CHAINSAW" ), seq.FindActivity( "ACT_CROUCHIDLE_CHAINSAW" ),
			seq.FindGesture( "ACT_SHOOT_CHAINSAW" ), null, false, "ValveBiped.weapon_bone", source: Host.BuiltAnimations( donor.ResourcePath ),
			parentPitch: true, alternateAttack: (seq.FindActivity( "ACT_MELEE_SWEEP_CHAINSAW" ), null ), heldGesture: seq.FindGesture( "ACT_IDLE_ATTACK_CHAINSAW" ), deploy: seq.FindActivity( "ACT_CHAINSAW_STARTUP" ) );
	}

	Graph BuildEquipment( bool ammoPack )
	{
		var donor = Model.Load( $"mount://{Host.Ident}/models/survivors/survivor_coach.mdl.vmdl" );
		var sequences = ModelSequences.Of( donor );
		var family = ammoPack ? "FIRSTAIDKIT" : "ELITES";
		var shove = sequences.FindActivity( ammoPack ? "ACT_MELEE_SWEEP_UPGRADE_PACK" : "ACT_MELEE_SWEEP_DEFIBRILLATOR" );
		return HumanHoldGraph.Build( donor, sequences.FindActivity( $"ACT_IDLE_{family}" ), sequences.FindActivity( $"ACT_CROUCHIDLE_{family}" ),
			null, null, false, "ValveBiped.weapon_bone", source: Host.BuiltAnimations( donor.ResourcePath ), parentPitch: true,
			alternateAttack: (shove, null), leftHandWeapon: !ammoPack, actions: ammoPack ? [
				new( 1, AmmoUpgradePack.PlaceDuration, sequences.FindActivity( "ACT_TERROR_USE_UPGRADEPACK" ), sequences.FindActivity( "ACT_TERROR_CROUCH_USE_UPGRADEPACK" ) )
			] : null );
	}
}
