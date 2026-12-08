namespace Source1.Csgo;

public sealed class PlayerAnimator : NpcAnimator
{
	// CS:GO authors forward travel at the ends of its move_yaw grid and backward travel at zero.
	protected override float MoveYawOffset => 180;

	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		var family = HumanWeaponPose.Family( WeaponSetup.Of( weapon )?.Data?.WeaponType );
		string Clip( string name ) => sequences.Get( name )?.Name;
		var aim = family + "_aim_";
		var idle = Clip( aim + "idle" );
		var move = family is "knife" or "grenade" or "c4" ? "move_" + family : "move";
		var walk = Clip( move + "_w" );
		var run = Clip( move + "_r" );
		var fire = Clip( family + "_fire" ) ?? Clip( family + "_fire_front" );
		var crouchFire = Clip( family + "_fire_crouch" ) ?? fire;
		var reload = Clip( family + "_reload" ) ?? Clip( family + "_reload_loop" );
		var reloadMoving = Clip( family + "_reload_moving" ) ?? reload;
		return new( new( idle, idle, null, null, walk, walk, run, run ) )
		{
			MaskedGait = true, Hop = Clip( "jump" ), CrouchIdle = Clip( aim + "crouch_idle" ), CrouchWalk = Clip( move + "_c" ),
			Upper = [idle, Clip( aim + "walk" ), Clip( aim + "run" ), Clip( aim + "crouch_idle" ), Clip( aim + "crouch_moving" )],
			Reloads = [reload, reloadMoving, reloadMoving, Clip( family + "_reload_crouch" ) ?? reload, Clip( family + "_reload_crouch_moving" ) ?? reloadMoving],
			Shots = [Shot( fire ), Shot( fire ), Shot( fire ), Shot( crouchFire ), Shot( crouchFire )]
		};
	}

	static string[] Shot( string name ) => name is null ? [] : [name];
}
