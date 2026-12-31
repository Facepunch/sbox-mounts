using System;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>How far from a bone particles start, in inches.</summary>
	const float LimbRadius = 3;
	/// <summary>Bones that are further apart are not of the same limb, in inches.</summary>
	const float LongestLimb = 40;

	SkinnedModelRenderer _body;
	/// <summary>The bones at both ends of each limb, with how long all limbs until this one are together.</summary>
	(BoneCollection.Bone From, BoneCollection.Bone To, float End)[] _limbs;

	/// <summary>Long limbs get more particles than short ones, so that fingers and faces hardly count.</summary>
	void FindLimbs( IReadOnlyList<SkinnedModelRenderer> body )
	{
		_body = body?.Where( x => x.IsValid() && x.Model is not null && !x.BoneMergeTarget.IsValid() ).MaxBy( x => x.Model.BoneCount );
		if ( _body is null ) return;
		var limbs = new List<(BoneCollection.Bone, BoneCollection.Bone, float)>();
		float total = 0;
		foreach ( var bone in _body.Model.Bones.AllBones )
		{
			// Some bones are only targets for the hands and feet.
			if ( bone.Parent is not { Parent: not null } parent || bone.Name.Contains( "IK", StringComparison.OrdinalIgnoreCase ) || parent.Name.Contains( "IK", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !_body.TryGetBoneTransform( parent, out var from ) || !_body.TryGetBoneTransform( bone, out var to ) ) continue;
			float length = from.Position.Distance( to.Position );
			if ( length is < 1 or > LongestLimb ) continue;
			limbs.Add( (parent, bone, total += length) );
		}
		if ( limbs.Count > 0 ) _limbs = [.. limbs];
	}

	/// <summary>A point on the body from the source, in metres, or null when the body is gone.</summary>
	Vector3? OnLimb()
	{
		if ( !_body.IsValid() ) return null;
		float choice = Game.Random.Float( _limbs[^1].End );
		var (parent, bone, _) = _limbs.First( x => x.End >= choice );
		if ( !_body.TryGetBoneTransform( parent, out var from ) || !_body.TryGetBoneTransform( bone, out var to ) ) return null;
		var point = Vector3.Lerp( from.Position, to.Position, Game.Random.Float() ) + Vector3.Random * LimbRadius;
		return _rotation.Inverse * (point - WorldPosition) / (InchesPerMeter * _scale);
	}
}
