using Sandbox.Animation;

namespace Source1.Hl2;

[WeaponHoldPose( "shotgun", "pistol", "smg1", "ar2", "crossbow", "rpg", "melee", "grenade", "physgun" )]
public sealed class HumanWeaponPose : WeaponHoldPoseBuilder<Valve.HalfLife2Deathmatch>
{
	protected override Graph Build( string hold )
	{
		var donor = Model.Load( $"mount://{Host.Ident}/models/humans/group03/male_07.mdl.vmdl" );
		if ( donor is null || donor.IsError ) return null;
		var sequences = ModelSequences.Of( donor );
		var activities = ActTable.PlayerHoldActivities( hold.ToUpperInvariant() );
		string Gesture( string activity ) => sequences.FindGesture( activity ) ?? sequences.FindActivity( activity );
		return HumanHoldGraph.Build( donor, sequences.FindActivity( activities.Idle ),
			sequences.FindActivity( activities.Idle.Replace( "IDLE_", "IDLE_CROUCH_" ) ),
			Gesture( activities.Attack ), Gesture( hold == "crossbow" ? activities.Attack : activities.Reload ),
			hold is not ("melee" or "grenade") );
	}
}
