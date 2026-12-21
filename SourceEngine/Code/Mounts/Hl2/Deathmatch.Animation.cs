using System;
using Sandbox.Animation;

namespace Source1.Valve;

public sealed partial class HalfLife2Deathmatch
{
	const string Wrist = "ValveBiped.Bip01_R_Hand";

	// Both stances use the standing grip frame, so crouching doesn't change the firing direction.
	internal override PoseAdjustment CreatePoseAdjustment( Model model, IEnumerable<string> names, GraphBuilder builder, Func<SourceModelSequenceData.BlendAxis, GraphBuilder.Node> parameter )
	{
		var frames = new Dictionary<string, Rotation>();
		var sequences = ModelSequences.Of( model );
		var clips = model.AnimationClips();
		var hand = clips.Skeleton.Bones.FirstOrDefault( b => b.Name == Wrist );
		if ( hand is null ) return null;
		foreach ( var name in names )
		{
			const string prefix = "ACT_HL2MP_IDLE_";
			var activity = sequences.Get( name )?.Activity;
			if ( activity?.StartsWith( prefix, StringComparison.Ordinal ) != true ) continue;
			var hold = activity[prefix.Length..];
			if ( hold.StartsWith( "CROUCH_", StringComparison.Ordinal ) ) hold = hold[7..];
			if ( hold is not ("SHOTGUN" or "PISTOL" or "SMG1" or "AR2" or "CROSSBOW" or "RPG" or "PHYSGUN") ) continue;
			if ( !clips.TryGetValue( sequences.FindActivity( prefix + hold ), out var idle ) ) continue;
			var rotation = Rotation.Identity;
			for ( int i = hand.Index; i >= 0; i = clips.Skeleton.Bones[i].ParentIndex )
				rotation = idle.GetLocalTransform( 0, i ).Rotation * rotation;
			frames[name] = hold == "CROSSBOW" ? CrossbowFrame( rotation.Inverse ) : rotation.Inverse;
		}
		if ( frames.Count == 0 ) return null;
		var pitch = parameter( new() { Parameter = "aim_pitch", Min = -90, Max = 90 } );
		var yaw = parameter( new() { Parameter = "aim_yaw", Min = -180, Max = 180 } );
		return ( name, pose ) => frames.TryGetValue( name, out var frame ) ? Apply( builder, pose, frame, pitch, yaw ) : pose;
	}

	static Rotation CrossbowFrame( Rotation fallback )
	{
		// The HL2 world model fires along the muzzle attachment's Z axis.
		var weapon = Model.Load( "mount://hl2/models/weapons/w_crossbow.mdl.vmdl" );
		if ( weapon?.Attachments.Get( "muzzle" ) is not { } muzzle || weapon.Bones.GetBone( Wrist ) is not { } wrist ) return fallback;
		var axis = muzzle.WorldTransform.Rotation;
		return weapon.GetBoneTransform( wrist.Index ).Rotation.Inverse * Rotation.LookAt( axis.Up, axis.Left );
	}

	static GraphBuilder.Node Apply( GraphBuilder builder, GraphBuilder.Node pose, Rotation frame, GraphBuilder.Node pitch, GraphBuilder.Node yaw )
		=> builder.LookAt( pose, pitch, yaw, new()
		{
			ReferenceBone = Wrist, ReferenceRotation = frame, PitchLimit = 90, YawLimit = 180,
			Bones = [new( "ValveBiped.Bip01_Spine4", 1 ), new( "ValveBiped.Bip01_Spine2", 0.6f ), new( "ValveBiped.Bip01_Spine1", 0.3f )]
		} );
}
