using System;

namespace EvolutionEngine;

/// <summary>Moves the left arm of a view model, for guns that are shorter than the one that their hands were made for.</summary>
public sealed class GunSupport : Component
{
	[Property] public SkinnedModelRenderer Skeleton { get; set; }
	/// <summary>How far the hand moves, in the space of the gun.</summary>
	[Property] public Vector3 Shift { get; set; }

	Model _model;
	BoneCollection.Bone[] _bones = [];

	protected override void OnUpdate()
	{
		if ( !Skeleton.IsValid() || !Skeleton.SceneModel.IsValid() ) return;
		if ( _model != Skeleton.Model )
		{
			_model = Skeleton.Model;
			_bones = _model.Bones.AllBones.Where( IsLeftArm ).ToArray();
		}
		if ( _model.Bones.GetBone( "weapon_root" ) is not { } root || !Skeleton.TryGetBoneTransformAnimation( root, out var gun ) ) return;
		var shift = gun.Rotation * Shift;
		foreach ( var bone in _bones )
			if ( Skeleton.TryGetBoneTransformAnimation( bone, out var place ) ) Skeleton.SetBoneTransform( bone, Skeleton.WorldTransform.ToLocal( place.WithPosition( place.Position + shift ) ).WithScale( 1 ) );
	}

	protected override void OnDisabled()
	{
		if ( Skeleton.IsValid() ) Skeleton.ClearPhysicsBones();
	}

	static bool IsLeftArm( BoneCollection.Bone bone )
		=> bone.Name.Contains( "_L", StringComparison.Ordinal ) && (bone.Name.StartsWith( "clavicle_", StringComparison.Ordinal ) || bone.Name.StartsWith( "arm_", StringComparison.Ordinal ) || bone.Name.StartsWith( "finger_", StringComparison.Ordinal ) || bone.Name == "hand_L");
}
