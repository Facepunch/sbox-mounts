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

	protected override Graph Build( string hold ) => Build( Host, hold, "survivor_namvet" );

	internal static Graph Build( SourceGameMount mount, string hold, string survivor, System.Action<ClipBuilder, SourceModelSequenceData> soundEvents = null,
		string useActivity = null, string idleFamily = null, string alternateFamily = null, string carryFamily = null, string reloadFamily = null )
	{
		var donor = Model.Load( $"mount://{mount.Ident}/models/survivors/{survivor}.mdl.vmdl" );
		var sequences = ModelSequences.Of( donor );
		if ( hold == "pills" ) useActivity = "ACT_TERROR_USE_PILLS";
		var family = useActivity is not null ? "GREN" : hold.ToUpperInvariant();
		carryFamily ??= hold is "gascan" or "o2" ? family : null;
		var shot = hold switch
		{
			"shotgun" => "XM1014", "sniper" => "RIFLE", "elites" => "ELITES_R",
			"gren" => "GREN2_IDLE", "gascan" => "GASCAN2_IDLE", "o2" => "O22_IDLE", _ => family
		};
		var load = reloadFamily ?? hold switch
		{
			"rifle" => "M4", "sniper" => "RIFLE",
			"shotgun" or "pumpshotgun" => family + "_LOOP", _ => family
		};
		string Activity( string prefix, string suffix ) => sequences.FindActivity( $"ACT_{prefix}_{suffix}" );
		var attackActivity = useActivity ?? $"ACT_PRIMARYATTACK_{shot}";
		var attack = sequences.FindGesture( attackActivity ) ?? sequences.FindActivity( attackActivity );
		var reload = Activity( "RELOAD", load ) ?? sequences.FindGesture( $"ACT_RELOAD_{load}" );
		var shove = carryFamily is null ? "ACT_MELEE_SHOVE_RIFLE_IDLE" : $"ACT_MELEE_SWEEP_{carryFamily}";
		idleFamily ??= family;
		alternateFamily ??= hold switch { "sniper" => "SNIPER_ZOOMED", "gren" => "GREN_PULL_BACK", _ => null };
		void BakeGestureSounds( ClipBuilder builder, string name )
		{
			if ( name == reload || (useActivity is not null && name == attack) )
				soundEvents?.Invoke( builder, sequences.Get( name ) );
		}

		return HumanHoldGraph.Build( donor, Activity( "IDLE", idleFamily ), Activity( "CROUCHIDLE", idleFamily ),
			attack, reload, useActivity is null && carryFamily is null && hold is not ("gren" or "firstaidkit"),
			"ValveBiped.weapon_bone", source: mount.BuiltAnimations( donor.ResourcePath ), parentPitch: true,
			actions: hold == "firstaidkit" ? [
				new( FirstAidKit.HealSelf, FirstAidKit.Duration, Activity( "TERROR", "HEAL_SELF" ), Activity( "TERROR_CROUCH", "HEAL_SELF" ), (builder, clip, name) => BandageEvent.Bake( builder, clip, donor, sequences.Get( name ) ) ),
				new( FirstAidKit.HealFriend, FirstAidKit.Duration, Activity( "TERROR", "HEAL_FRIEND" ), Activity( "TERROR_CROUCH", "HEAL_FRIEND" ) )
			] : null, alternateHold: alternateFamily is null ? null : (Activity( "IDLE", alternateFamily ), Activity( "CROUCHIDLE", alternateFamily )),
			alternateAttack: (sequences.FindActivity( shove ), carryFamily is null ? Activity( "MELEE", "SHOVE_RIFLE_RUN" ) : null ), leftHandWeapon: hold == "elites", gestureEvents: BakeGestureSounds,
			alternateMovement: hold == "gren" ? new( Activity( "WALK", alternateFamily ), 85, Activity( "RUN", alternateFamily ), 220, Activity( "RUN_CROUCH", alternateFamily ), 75 ) : null,
			movingShot: hold == "gren" ? Activity( "PRIMARYATTACK", "GREN2_RUN" ) : null,
			readyGesture: hold == "gren" ? (Activity( "PRIMARYATTACK", "GREN1_IDLE" ), Activity( "PRIMARYATTACK", "GREN1_RUN" )) : null );
	}
}
