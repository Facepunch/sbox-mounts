using Sandbox;
using System.Linq;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A burst Bloat's corpse, as KF's <c>ZombieBloat.PlayDyingAnimation</c> leaves it: everything from
/// <see cref="HideFromBone"/> up is gone (KF's <c>HideBone(SpineBone2)</c>), and its <c>BileExplosion</c> plays where the
/// body split. <see cref="KfZed"/> adds this to the networked ragdoll, so it runs on every client.
/// <para>
/// s&amp;box has no bone scale, and the ragdoll's physics writes every bone each frame, so the hidden bones are
/// collapsed onto their parent's position just before rendering.
/// </para>
/// </summary>
[Title( "Killing Floor Bloat Burst" )]
[Category( "Killing Floor" )]
[Icon( "bubble_chart" )]
public sealed class KfBloatBurst : Component
{
	/// <summary>The first bone to hide; its children go with it.</summary>
	[Property] public string HideFromBone { get; set; }
	/// <summary>Mount URL of the KF effect prefab to play (<c>BileExplosion</c>).</summary>
	[Property] public string Effect { get; set; }

	SkinnedModelRenderer _renderer;
	int[] _hidden;
	int _anchor = -1;

	protected override void OnStart()
	{
		_renderer = GetComponentInChildren<SkinnedModelRenderer>();
		if ( _renderer?.Model is not { } model || string.IsNullOrEmpty( HideFromBone ) ) return;
		var top = model.Bones.GetBone( HideFromBone );
		if ( top is null ) return;
		_hidden = model.Bones.AllBones.Where( bone => IsUnder( bone, top ) ).Select( bone => bone.Index ).ToArray();
		_anchor = top.Parent?.Index ?? top.Index;
		RemoveHiddenPhysics();
		if ( Application.IsDedicatedServer ) return;

		if ( !string.IsNullOrEmpty( Effect ) && GameObject.GetPrefab( Effect ) is { } prefab
			&& _renderer.TryGetBoneTransform( top.Parent?.Name ?? top.Name, out var at ) )
		{
			var burst = prefab.Clone( new Transform( at.Position ) );
			burst.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
	}

	// The gone part of the body has no physics either. Its bodies would otherwise still swing about, invisible, and
	// knock the corpse around.
	void RemoveHiddenPhysics()
	{
		if ( GetComponentInChildren<ModelPhysics>() is not { } physics ) return;
		var hidden = _hidden.ToHashSet();
		foreach ( var joint in physics.Joints )
			if ( joint.Component.IsValid() && (hidden.Contains( joint.Body1.Bone ) || hidden.Contains( joint.Body2.Bone )) )
				joint.Component.Enabled = false;
		foreach ( var body in physics.Bodies )
		{
			if ( !hidden.Contains( body.Bone ) || !body.Component.IsValid() ) continue;
			body.Component.Enabled = false;
			foreach ( var collider in body.Component.GameObject.GetComponents<Collider>() ) collider.Enabled = false;
		}
	}

	static bool IsUnder( BoneCollection.Bone bone, BoneCollection.Bone top )
	{
		for ( var b = bone; b is not null; b = b.Parent )
			if ( b == top ) return true;
		return false;
	}

	protected override void OnPreRender()
	{
		if ( _hidden is null || !_renderer.IsValid() || _renderer.SceneModel is not { } model ) return;
		var at = model.GetBoneWorldTransform( _anchor );
		var collapsed = new Transform( at.Position, at.Rotation, 0.01f );
		foreach ( var index in _hidden ) model.SetBoneWorldTransform( index, collapsed );
	}
}
