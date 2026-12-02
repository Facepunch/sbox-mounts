using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Hand Grenade" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "grenade", "grenades", 20, WeaponBucket.Explosive, 1, ClassName = "handgrenade", SelectionBucket = 4, Weight = 5, Mount = "bhl" )]
public sealed class HandGrenade : PinGrenadeWeapon
{
	internal override string DeploySequence => "HANDGRENADE_DEPLOY";
	internal override string PinSequence => Underhand ? "HANDGRENADE_PINPULL_NEAR" : "HANDGRENADE_PINPULL";
	internal override float MinimumPinTime => Underhand ? 0.5f : 0.6f;
	internal override float RedrawDelay => 0.4f;
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Float( 0, 1 ) <= 0.75f
		? ("HANDGRENADE_IDLE1", Game.Random.Float( 10, 15 )) : ("HANDGRENADE_IDLE2", 2.5f);

	internal override void Configure()
	{
		base.Configure();
		StartingAmmo = 5;
		DeployTime = 0.6f;
		PrimaryDelay = SecondaryDelay = 0.8f;
		SecondaryAutomatic = false;
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => CanPrime && base.CanSecondaryAttack();
	public override void SecondaryAttack() => Prime( true );

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", Owner?.GetComponent<Maps.HevSuit>().IsValid() == true ? 1 : 0 );
		renderer.SetBodyGroup( "leg", 2 );
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "grenade", 3 );

	internal override string LaunchGrenade( Vector3 origin, Vector3 direction, float pitch, float pinAge )
	{
		var speed = System.MathF.Min( (90 - pitch) * 4, 500 );
		var velocity = direction * (speed * 1.2f) + Owner.Velocity;
		if ( Underhand ) velocity *= 0.51f;
		HandGrenadeProjectile.Launch( Owner.GameObject, origin, velocity, ContentMount );
		return Underhand ? "HANDGRENADE_THROW_NEAR" : speed < 500 ? "HANDGRENADE_THROW1" : "HANDGRENADE_THROW2";
	}

	internal override void OnPrimePresentation( bool primed )
	{
		if ( primed ) return;
		SetNextSecondaryFire( SecondaryDelay );
		if ( Owner.IsValid() && !WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
			PlaySample( "weapons/grenadethrow.wav", Game.Random.Float( 0.3f, 0.6f ), Game.Random.Int( 110, 126 ) * 0.01f );
	}

	internal override void OnViewSequenceEvent( Mdl.Event animationEvent, SkinnedModelRenderer renderer )
	{
		if ( animationEvent.Index == 5004 ) PlaySample( animationEvent.Options );
	}
}
