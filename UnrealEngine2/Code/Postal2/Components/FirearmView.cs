using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

public class FirearmView : BaseWeaponModel, Component.IAnimationEvent
{
	[Property] public string ActionNotify { get; set; }
	[Property] public SoundEvent ActionSound { get; set; }

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( ActionSound is not null && data is Base.AnimationNotify notify && notify.Name == ActionNotify )
			GameObject.PlaySound( ActionSound );
	}
	[Property] public SkinnedModelRenderer Cat { get; set; }
	[Property] public string Bone { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public ParticleEffect PrimaryFlash { get; set; }
	[Property] public ParticleEffect AlternateFlash { get; set; }
	[Property] public ParticleEmitter[] MuzzleEmitters { get; set; }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( GetComponentInParent<DualFirearm>() is { } weapon )
			Renderer.Animation.Parameters.TrySet( "dual_wield", weapon.Powered );
		base.OnAttack( hitPoint, origin );
		if ( Cat.IsValid() ) Cat.Animation.Parameters.TryTrigger( "b_attack" );
		PlayMuzzleFlash();
	}

	internal void PlayMuzzleFlash()
	{
		if ( !Renderer.RenderOptions.Overlay ) return;
		if ( MuzzleEmitters is { Length: > 0 } )
		{
			foreach ( var emitter in MuzzleEmitters )
			{
				emitter.Enabled = true;
				emitter.ResetEmitter();
			}
		}
		else Flash( PrimaryFlash );
	}

	internal void Flash( ParticleEffect effect )
	{
		if ( !effect.IsValid() ) return;
		var bone = Renderer.Model.Bones.GetBone( Bone );
		if ( Renderer.TryGetBoneTransform( bone, out var transform ) )
			effect.Emit( transform.PointToWorld( Offset ), 0, Renderer, bone.Index );
	}
}
