using Sandbox.Animation;

namespace Source1.L4d;

[WeaponHoldPose( "pistol", "elites", "smg", "rifle", "sniper", "shotgun", "pumpshotgun", "gren", "firstaidkit", "pills", "gascan", "o2" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Valve.Left4Dead>
{
	internal static string HoldName( string name ) => name switch
	{
		"pistol" or "smg" or "rifle" or "pumpshotgun" or "gascan" => name,
		"pistol_dual" => "elites",
		"hunting_rifle" => "sniper",
		"autoshotgun" => "shotgun",
		"molotov" or "pipe_bomb" => "gren",
		"first_aid_kit" => "firstaidkit",
		"pain_pills" => "pills",
		"propanetank" => "gascan",
		"oxygentank" => "o2",
		_ => null
	};

	protected override Graph Build( string hold )
	{
		var donor = Model.Load( $"mount://{Host.Ident}/models/survivors/survivor_namvet.mdl.vmdl" );
		var sequences = ModelSequences.Of( donor );
		var family = hold == "pills" ? "GREN" : hold.ToUpperInvariant();
		var shot = hold switch
		{
			"shotgun" => "XM1014", "sniper" => "RIFLE", "elites" => "ELITES_R",
			"gren" => "GREN2_IDLE", "gascan" => "GASCAN2_IDLE", "o2" => "O22_IDLE", _ => family
		};
		var load = hold switch
		{
			"rifle" => "M4", "sniper" => "RIFLE",
			"shotgun" or "pumpshotgun" => family + "_LOOP", _ => family
		};
		string Activity( string prefix, string suffix ) => sequences.FindActivity( $"ACT_{prefix}_{suffix}" );
		var attackActivity = hold == "pills" ? "ACT_TERROR_USE_PILLS" : $"ACT_PRIMARYATTACK_{shot}";
		var attack = sequences.FindGesture( attackActivity ) ?? sequences.FindActivity( attackActivity );
		var shove = hold switch { "gascan" => "ACT_MELEE_SWEEP_GASCAN", "o2" => "ACT_MELEE_SWEEP_O2", _ => "ACT_MELEE_SHOVE_RIFLE_IDLE" };
		return HumanHoldGraph.Build( donor, Activity( "IDLE", family ), Activity( "CROUCHIDLE", family ),
			attack, Activity( "RELOAD", load ), hold is not ("gren" or "gascan" or "o2" or "firstaidkit" or "pills"),
			"ValveBiped.weapon_bone", source: Host.BuiltAnimations( donor.ResourcePath ), parentPitch: true,
			actions: hold == "firstaidkit" ? [
				new( FirstAidKit.HealSelf, FirstAidKit.Duration, Activity( "TERROR", "HEAL_SELF" ), Activity( "TERROR_CROUCH", "HEAL_SELF" ), (builder, clip, name) => BandageEvent.Bake( builder, clip, donor, sequences.Get( name ) ) ),
				new( FirstAidKit.HealFriend, FirstAidKit.Duration, Activity( "TERROR", "HEAL_FRIEND" ), Activity( "TERROR_CROUCH", "HEAL_FRIEND" ) )
			] : null, sighted: hold == "sniper" ? (Activity( "IDLE", "SNIPER_ZOOMED" ), Activity( "CROUCHIDLE", "SNIPER_ZOOMED" )) : null,
			alternateAttack: (sequences.FindActivity( shove ), hold is "gascan" or "o2" ? null : Activity( "MELEE", "SHOVE_RIFLE_RUN" )), leftHandWeapon: hold == "elites" );
	}
}
