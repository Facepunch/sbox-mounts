using Sandbox.Animation;

namespace Source1.Css;

[WeaponHoldPose( "ak", "aug", "awp", "c4", "elites", "famas", "g3", "galil", "gren", "knife", "m249", "m3s90", "m4",
	"mac10", "mp5", "p90", "pistol", "scout", "sg550", "sg552", "tmp", "ump45", "xm1014" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Mount>
{
	protected override Graph Build( string hold )
	{
		var model = Model.Load( $"mount://{Host.Ident}/models/player/t_phoenix.mdl.vmdl" );
		var sequences = ModelSequences.Of( model );
		string Clip( string stance, string action ) => sequences.Get( $"{stance}_{action}_{hold}" )?.Name;
		string Shot( string stance ) => Clip( stance, "Shoot" ) ?? sequences.Get( $"{stance}_Shoot_{hold}{(hold == "gren" ? "2" : "_R")}" )?.Name;
		string Reload( string stance ) => Clip( stance, "Reload" ) ?? sequences.Get( $"{stance}_Reload_{hold}_loop" )?.Name;
		return HumanHoldGraph.Build( model, Clip( "Idle", "Upper" ), Clip( "Crouch_Idle", "Upper" ),
			Shot( "Idle" ), Reload( "Idle" ), hold is not ("gren" or "knife" or "c4"),
			hold is "gren" or "knife" ? null : "ValveBiped.weapon_bone", Shot( "Crouch_Idle" ), Reload( "Crouch_Idle" ), Host.BuiltAnimations( model.ResourcePath ),
			sequences.FindActivity( "ACT_IDLE" ), sequences.FindActivity( "ACT_CROUCHIDLE" ) );
	}
}
