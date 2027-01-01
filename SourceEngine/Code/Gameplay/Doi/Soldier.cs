namespace Source1.Doi;

[Title( "DOI Soldier" )]
public sealed class Soldier : CombatNpc
{
}

[Title( "DOI Soldier Animator" )]
public sealed class SoldierAnimator : NpcAnimator
{
	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		// The soldier models name every animation by its action and its weapon's table: ACT_STAND_RUN_RIFLE_CLIP.
		if ( WeaponSetup.Of( weapon )?.Data is not WeaponData { ActTable: { Length: > 0 } table } ) return legs;
		var suffix = table.ToUpperInvariant();
		string Clip( string action ) => sequences.FindActivity( $"ACT_{action}_{suffix}" );
		string Gesture( string action ) => sequences.FindGesture( $"ACT_GESTURE_{action}_{suffix}" ) ?? sequences.FindActivity( $"ACT_GESTURE_{action}_{suffix}" );

		var idle = Clip( "STAND_IDLE_NPC" ) ?? Clip( "STAND_IDLE" );
		if ( idle is null ) return legs;
		var aim = Clip( "STAND_IDLE_IRON" ) ?? Clip( "STAND_IDLE" ) ?? idle;
		var walk = Clip( "STAND_WALK" ) ?? idle;
		var run = Clip( "STAND_RUN" ) ?? walk;
		var shot = Gesture( "STAND_ATTACK" );
		var crouchShot = Gesture( "CROUCH_ATTACK" ) ?? shot;
		var reload = Gesture( "STAND_RELOAD" );
		var crouchReload = Gesture( "CROUCH_RELOAD" ) ?? reload;
		return new( new NpcActivities( idle, aim, null, null, walk, walk, run, run ) )
		{
			CrouchIdle = Clip( "CROUCH_IDLE_IRON" ) ?? Clip( "CROUCH_IDLE" ),
			CrouchWalk = Clip( "CROUCH_WALK" ),
			Upper = new string[5],
			Reloads = [reload, reload, reload, crouchReload, crouchReload],
			Shots = [Shot( shot ), Shot( shot ), Shot( shot ), Shot( crouchShot ), Shot( crouchShot )]
		};
	}

	static string[] Shot( string clip ) => clip is null ? [] : [clip];
}
