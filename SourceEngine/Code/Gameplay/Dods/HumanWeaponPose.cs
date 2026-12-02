using Sandbox.Animation;

namespace Source1.Dods;

[WeaponHoldPose( "bar", "30cal", "mg", "pistol", "c96", "carbine", "rifle", "bolt", "tommy", "mp40", "mp44", "bazooka", "pschreck",
	"gren_frag", "gren_stick", "riflegren_us", "riflegren_ger", "knife", "spade", "tnt" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Mount>
{
	internal static string HoldName( string name ) => name switch
	{
		"basebomb" => "tnt",
		"m1carbine" => "carbine",
		"riflegren_us" or "riflegren_ger" => name,
		"frag_ger" or "frag_ger_live" or "smoke_ger" => "gren_stick",
		"frag_us" or "frag_us_live" or "smoke_us" or "riflegren_us_live" or "riflegren_ger_live" => "gren_frag",
		_ => SoldierAnimator.Extension( name ).ToLowerInvariant()
	};

	protected override Graph Build( string hold )
	{
		var model = Model.Load( $"mount://{Host.Ident}/models/player/american_rifleman.mdl.vmdl" );
		var sequences = ModelSequences.Of( model );
		var suffix = hold switch { "carbine" or "riflegren_us" => "RIFLE", "riflegren_ger" => "BOLT", _ => hold.ToUpperInvariant() };
		string Activity( string stance, string action ) => sequences.FindActivity( $"ACT_DOD_{stance}_{action}_{suffix}" );
		string Hold( string stance ) => Activity( stance, hold is "bazooka" or "pschreck" ? "ZOOM" : "AIM" ) ?? Activity( stance, "IDLE" );
		string Gesture( string action, string family ) => sequences.FindGesture( $"ACT_DOD_{action}_{family}" ) ?? sequences.FindActivity( $"ACT_DOD_{action}_{family}" );
		var reload = hold.StartsWith( "riflegren_" ) ? "RIFLEGRENADE" : suffix;
		var attack = hold == "tnt" ? "PLANT" : "PRIMARYATTACK";
		var left = hold is "rifle" or "bolt" or "riflegren_us" or "riflegren_ger" or "bazooka" or "pschreck";
		return HumanHoldGraph.Build( model, Hold( "STAND" ), Hold( "CROUCH" ), Gesture( attack, suffix ), Gesture( "RELOAD", reload ),
			false,
			left ? "ValveBiped.weapon_bone_left" : "ValveBiped.weapon_bone", Gesture( attack + "_CROUCH", suffix ), Gesture( "RELOAD_CROUCH", reload ),
			Host.BuiltAnimations( model.ResourcePath ), invertAim: true );
	}
}
