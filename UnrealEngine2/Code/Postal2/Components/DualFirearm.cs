using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public class DualFirearm : Firearm
{
	internal virtual bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };
	[Property] public float DualFireTime { get; set; }
	protected override float CurrentFireTime => DualFireTime > 0 && Powered ? DualFireTime : base.CurrentFireTime;
	protected bool FiringLeft { get; private set; }
	TimeUntil nextHeldLeftShot;
	protected virtual int LeftShotCost => 1;
	protected virtual bool CanUseSingleWeaponAlternate => false;

	protected override string PrimaryTrigger => Powered ? "attack2" : base.PrimaryTrigger;
	protected override bool WantsSecondaryAttack() => Powered
		? Input.Down( "attack1" ) && (nextHeldLeftShot <= 0 || Input.Pressed( "attack1" ))
		: CanUseSingleWeaponAlternate && base.WantsSecondaryAttack();
	public override bool CanSecondaryAttack() => (Powered || CanUseSingleWeaponAlternate) && base.CanSecondaryAttack();
	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override Ray AimRay => FiringLeft && Holder is PlayerController player
		? new Ray( player.EyeTransform.PointToWorld( FireOffset.WithY( -FireOffset.y ) ), player.EyeTransform.Rotation.Forward )
		: base.AimRay;

	public override void SecondaryAttack()
	{
		if ( !Powered || !TakePrimaryAmmo( LeftShotCost ) ) return;
		float extra = Game.Random.Float( 0, ShootSpeedVariation );
		if ( HeldFireClipTime > 0 ) nextHeldLeftShot = FireTweenDuration + HeldFireClipTime / (1 + extra);
		var clipTime = CurrentFireTime;
		SetNextSecondaryFire( clipTime > 0 ? FireTweenDuration + clipTime / (1 + extra) : PrimaryDelay );
		FireLeftVolley();
		PlayLeftShot( extra );
	}

	protected void FireLeftVolley()
	{
		FiringLeft = true;
		try { FireVolley( Ballistics.Pellets, suppressEvents: true ); }
		finally { FiringLeft = false; }
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	protected void PlayLeftShot( float extra )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		PlayAttackSound();
		if ( !LeftView.IsValid() ) return;
		LeftView.Renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		LeftView.OnAttack();
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}
}
