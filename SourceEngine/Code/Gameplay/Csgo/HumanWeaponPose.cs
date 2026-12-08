using Sandbox.Animation;

namespace Source1.Csgo;

[WeaponHoldPose( "pistol", "elites", "rifle", "smg", "heavy", "sniper", "shotgun", "knife", "grenade", "c4",
	"aug", "bizon", "g3sg1", "mag7", "molotov", "mp5sd", "tec9", "shield" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Valve.GlobalOffensive>
{
	internal static string Family( string type ) => type?.ToLowerInvariant() switch
	{
		"sniperrifle" => "sniper", "machinegun" => "heavy", "submachinegun" => "smg",
		"pistol" or "shotgun" or "knife" or "grenade" or "c4" or "shield" => type.ToLowerInvariant(),
		_ => "rifle"
	};

	protected override Graph Build( string hold )
	{
		var dual = hold == "elites";
		var path = dual ? "weapons/w_pist_elite" : "player/custom_player/legacy/ctm_sas";
		var model = Model.Load( $"mount://{Host.Ident}/models/{path}.mdl.vmdl" );
		var data = Host.FindWeaponScript( null, null, null, $"weapon_{hold}" );
		var holdModel = data is not null && hold is not ("c4" or "knife" or "shield") ? Model.Load( $"mount://{Host.Ident}/{data.WorldModel}.vmdl" ) : null;
		var family = dual ? "pistol" : holdModel is not null ? hold == "mag7" ? "rifle" : Family( data.WeaponType ) : hold;
		var sequences = ModelSequences.Of( model );
		string Clip( string suffix ) => sequences.Get( $"{family}_{suffix}" )?.Name;
		return HumanHoldGraph.Build( model, Clip( "aim_idle" ), Clip( "aim_crouch_idle" ),
			Clip( "fire" ) ?? Clip( "fire_front" ), Clip( "reload" ) ?? Clip( "reload_loop" ), true,
			"weapon_hand_R", Clip( "fire_crouch" ), Clip( "reload_crouch" ),
			Host.BuiltAnimations( model.ResourcePath ), leftHandWeapon: dual, holdModel: holdModel );
	}
}
