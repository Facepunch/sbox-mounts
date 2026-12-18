namespace Source1.R2;

public sealed class WeaponViewModel : SourceViewModel
{
	internal float AdsFraction { get; set; }
	internal float MoveSpeed { get; set; }

	internal override AnimationPlayer CreatePlayer( ModelSequences sequences, string idle )
	{
		var ads = sequences.FindActivity( "ACT_VM_ADS_IN" );
		return new() { DeltaBase = ads, DeltaBaseCrouch = sequences.FindActivity( "ACT_VM_ADS_IN", ["crouch"] ), UseBlendGrids = ads is not null, UseDeltaGrids = ads is not null };
	}

	internal override void UpdatePoseParameters( AnimationPlayer player )
	{
		player.SetLayerWeight( AnimationPlayer.DeltaBaseLayer, AdsFraction );
		player.SetLayerWeight( AnimationPlayer.DeltaBaseCrouchLayer, CrouchFraction );
		player.SetPoseParameter( "ads_blend", AdsFraction );
		player.SetPoseParameter( "velocity", MoveSpeed );
	}
}
