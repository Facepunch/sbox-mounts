namespace Source1.Dods;

[Title( "DoD:S Soldier Animator" )]
public sealed class SoldierAnimator : NpcAnimator
{
	protected override Angles AimPose( Angles aim ) => new( Npc.Weapon?.IsReloading == true ? 0 : -aim.pitch, -aim.yaw, 0 );

	internal static string Extension( string weapon ) => weapon switch
	{
		"k98" or "k98_scoped" or "spring" => "BOLT",
		"thompson" => "TOMMY",
		"mg42" => "MG",
		"colt" or "p38" => "PISTOL",
		"amerknife" => "KNIFE",
		"spade" => "SPADE",
		"bar" or "mp40" or "mp44" or "30cal" or "pschreck" or "bazooka" or "c96" => weapon.ToUpperInvariant(),
		_ => "RIFLE"
	};

	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs )
	{
		var path = weapon?.GameObject.PrefabInstanceSource;
		var suffix = Extension( System.IO.Path.GetFileNameWithoutExtension( path ) );
		string Clip( string action ) => sequences.FindActivity( $"ACT_DOD_{action}_{suffix}" );
		string Idle( string stance ) => Clip( stance + "_IDLE" ) ?? Clip( stance + "_AIM" );
		string Gesture( string action ) => sequences.FindGesture( $"ACT_DOD_{action}_{suffix}" );
		var shot = Gesture( "PRIMARYATTACK" );
		var crouchShot = Gesture( "PRIMARYATTACK_CROUCH" ) ?? shot;
		var reload = Gesture( "RELOAD" );
		var crouchReload = Gesture( "RELOAD_CROUCH" ) ?? reload;
		string Aim( string stance ) => (weapon is RocketLauncher ? Clip( stance + "_ZOOM" ) : null) ?? Clip( stance + "_AIM" ) ?? Idle( stance );
		var clips = new NpcActivities( Idle( "STAND" ), Aim( "STAND" ), null, null,
			Idle( "WALK" ), Aim( "WALK" ), Idle( "RUN" ), Aim( "RUN" ) );
		return new( clips )
		{
			CrouchIdle = Idle( "CROUCH" ), CrouchWalk = Idle( "CROUCHWALK" ), Hop = sequences.FindActivity( "ACT_HOP" ),
			Upper = new string[5],
			Reloads = [reload, reload, reload, crouchReload, crouchReload],
			Shots = [Shot( shot ), Shot( shot ), Shot( shot ), Shot( crouchShot ), Shot( crouchShot )]
		};
	}

	static string[] Shot( string clip ) => clip is null ? [] : [clip];
}
