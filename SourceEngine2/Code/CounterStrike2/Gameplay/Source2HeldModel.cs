using System.Linq;
using Sandbox;
using Sandbox.Animation;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2HeldModel : Component
{
	[Property] public Clip Idle { get; set; }

	protected override void OnPreRender()
	{
		var gun = GetComponentInChildren<SkinnedModelRenderer>();
		if ( !gun.IsValid() )
			return;

		if ( gun.Model.Bones.GetBone( "weapon_hand_l" ) is null )
		{
			foreach ( var bone in gun.Model.Bones.AllBones )
				gun.TrySetBoneTransform( bone.Name, Posed( bone ) );
			return;
		}

		gun.TrySetBoneTransform( "elite_holster", global::Transform.Zero.WithScale( 0 ) );

		var body = GameObject.Parent?.GetComponentInParent<SkinnedModelRenderer>();
		if ( !body.IsValid() )
			return;

		if ( body.TryGetBoneTransform( "hold_L", out var hold ) )
		{
			Place( gun, "weapon_hand_l", hold );
			return;
		}

		foreach ( var side in new[] { "l", "r" } )
		{
			var bone = Idle?.Skeleton.Bones.FirstOrDefault( x => x.Name == $"weapon_{side}" );
			if ( bone is not null && body.TryGetBoneTransform( $"hand_{side.ToUpperInvariant()}", out var hand ) )
				Place( gun, bone.Name, hand.ToWorld( Idle.GetLocalTransform( 0, bone.Index ) ) );
		}
	}

	private Transform Posed( BoneCollection.Bone bone )
	{
		if ( bone.Parent is not { } parent )
			return bone.LocalTransform;

		var local = parent.LocalTransform.ToLocal( bone.LocalTransform );
		if ( Idle?.Skeleton.Bones.FirstOrDefault( x => x.Name == bone.Name ) is { } animated )
		{
			var pose = Idle.GetLocalTransform( 0, animated.Index );
			pose.Position += local.Position - animated.LocalTransform.Position;
			local = pose;
		}

		return Posed( parent ).ToWorld( local );
	}

	private static void Place( SkinnedModelRenderer gun, string root, Transform world )
	{
		if ( gun.Model.Bones.GetBone( root ) is not { } anchor )
			return;

		var target = gun.WorldTransform.ToLocal( world.WithScale( gun.WorldScale ) );
		foreach ( var bone in gun.Model.Bones.AllBones )
		{
			for ( var parent = bone; parent is not null; parent = parent.Parent )
			{
				if ( parent != anchor )
					continue;

				gun.TrySetBoneTransform( bone.Name, target.ToWorld( anchor.LocalTransform.ToLocal( bone.LocalTransform ) ) );
				break;
			}
		}
	}
}
