namespace Source1.Vtmb;

/// <summary>
/// Animates a Bloodlines human from its shared banks (<c>models/character/shared/male/move_and_ranged.mdl</c> and the rest)
/// rather than HL2's acttable. Each gun has its own activity set, named with the suffix the item's animations use:
/// ACT_IDLE_GLOCK, ACT_WALK_GLOCK, ACT_RUN_GLOCK, ACT_RANGE_ATTACK_GLOCK and ACT_RELOAD_GLOCK, with
/// ACT_RANGE_ATTACK_LAYER_ and ACT_RELOAD_LAYER_ to fire and reload over moving legs. Unarmed, or for a gun the
/// model has no set for, it falls back to the plain ACT_IDLE, ACT_WALK and ACT_RUN.
/// </summary>
[Title( "Bloodlines Human Animator" )]
[Category( "Source 1" )]
public sealed class HumanAnimator : NpcAnimator
{
	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		var suffix = Firearms.ActivitySuffix( weapon );
		string Armed( string stem ) => suffix is null ? null : sequences.FindActivity( $"{stem}_{suffix}" );
		string Layer( string stem ) => suffix is null ? null
			: sequences.FindActivity( $"{stem}_{suffix}", [], delta: true ) ?? sequences.FindActivity( $"{stem}_{suffix}" );

		var idle = Armed( "ACT_IDLE" ) ?? sequences.FindActivity( "ACT_IDLE" ) ?? legs.Clips.Idle;
		var walk = Armed( "ACT_WALK" ) ?? sequences.FindActivity( "ACT_WALK" ) ?? legs.Clips.Walk;
		var run = Armed( "ACT_RUN" ) ?? sequences.FindActivity( "ACT_RUN" ) ?? legs.Clips.Run;
		var clips = new NpcActivities(
			Idle: idle,
			AngryIdle: Armed( "ACT_AIM" ) ?? idle,
			Attack: Armed( "ACT_RANGE_ATTACK" ),
			Reload: Armed( "ACT_RELOAD" ),
			Walk: walk,
			// Bloodlines' hunting walk holds the gun up.
			WalkAim: Armed( "ACT_HUNT_WALK" ) ?? walk,
			Run: run,
			RunAim: run );
		var shot = Layer( "ACT_RANGE_ATTACK_LAYER" );
		var reload = Layer( "ACT_RELOAD_LAYER" );
		string[] shots = shot is null ? [] : [shot];
		return new NpcWeaponLayers( clips )
		{
			// Standing it plays the full-body attack and reload; moving, their layers over the legs.
			Reloads = [null, reload, reload],
			Shots = [[], shots, shots],
		};
	}
}
