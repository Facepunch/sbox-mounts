using Sandbox.Animation;

namespace Source1.Hl2;

internal static class CharacterWeaponAim
{
	const string Wrist = "ValveBiped.Bip01_R_Hand";

	// Both stances use the standing grip frame, so crouching doesn't change the firing direction.
	internal static Dictionary<string, Rotation> Frames( Model model, ModelSequences sequences, IEnumerable<string> choices )
	{
		var frames = new Dictionary<string, Rotation>();
		var clips = model.AnimationClips();
		foreach ( var name in choices )
		{
			const string prefix = "ACT_HL2MP_IDLE_";
			var activity = sequences.Get( name )?.Activity;
			if ( activity?.StartsWith( prefix, System.StringComparison.Ordinal ) != true ) continue;
			var hold = activity[prefix.Length..];
			if ( hold.StartsWith( "CROUCH_", System.StringComparison.Ordinal ) ) hold = hold[7..];
			if ( hold is not ("SHOTGUN" or "PISTOL" or "SMG1" or "AR2" or "CROSSBOW" or "RPG" or "PHYSGUN") ) continue;
			if ( !clips.TryGetValue( sequences.FindActivity( prefix + hold ), out var idle ) ) continue;
			var hand = clips.Skeleton.Bones.FirstOrDefault( b => b.Name == Wrist );
			if ( hand is null ) continue;
			var rotation = Rotation.Identity;
			for ( int i = hand.Index; i >= 0; i = clips.Skeleton.Bones[i].ParentIndex )
				rotation = idle.GetLocalTransform( 0, i ).Rotation * rotation;
			frames[name] = hold == "CROSSBOW" ? CrossbowFrame( rotation.Inverse ) : rotation.Inverse;
		}
		return frames;
	}

	static Rotation CrossbowFrame( Rotation fallback )
	{
		// The HL2 world model fires along the muzzle attachment's Z axis.
		var weapon = Model.Load( "mount://hl2/models/weapons/w_crossbow.mdl.vmdl" );
		if ( weapon?.Attachments.Get( "muzzle" ) is not { } muzzle || weapon.Bones.GetBone( Wrist ) is not { } wrist ) return fallback;
		var axis = muzzle.WorldTransform.Rotation;
		return weapon.GetBoneTransform( wrist.Index ).Rotation.Inverse * Rotation.LookAt( axis.Up, axis.Left );
	}

	internal static GraphBuilder.Node Apply( GraphBuilder builder, GraphBuilder.Node pose, Rotation frame, GraphBuilder.Node pitch, GraphBuilder.Node yaw )
		=> builder.LookAt( pose, pitch, yaw, new()
		{
			ReferenceBone = Wrist, ReferenceRotation = frame, PitchLimit = 90, YawLimit = 180,
			Bones = [new( "ValveBiped.Bip01_Spine4", 1 ), new( "ValveBiped.Bip01_Spine2", 0.6f ), new( "ValveBiped.Bip01_Spine1", 0.3f )]
		} );
}
