using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Obamium" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "obamium", "obamium", 8, WeaponBucket.Equipment, 1, SelectionBucket = 0, Weight = 0, Mount = "clanniversary" )]
public sealed class Obamium : StudioWeapon
{
	TimeUntil _nextThrow;

	internal override string WorldModelPath => "models/p_crowbar.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Item;
		UsesClips = false;
		StartingAmmo = 1;
		PrimaryDelay = 2;
	}

	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Throw();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( !IsProxy ) PlaySample( "weapons/obamium3.wav" );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !IsActive || !Owner.IsValid() || _nextThrow > 0 ||
			ContentMount is not { } mount || mount.FindMountPath( "models/w_obamium.mdl" ) is not { } model ||
			!TakePrimaryAmmo() ) return;

		_nextThrow = PrimaryDelay;
		var eye = Owner.EyeTransform;
		var origin = Owner.WorldPosition + Vector3.Up * (Owner.CurrentHeight * 0.5f) + eye.Rotation.Up * 20;
		var submerged = WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
		NpcProjectile.Fire<ObamiumPrism>( Owner.GameObject, $"mount://{mount.Ident}/{model}.vmdl",
			0.1f, null, origin, eye.Forward, submerged ? 100 : 250 );
		ShowThrow( Game.Random.Int( 93, 108 ) / 100f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowThrow( float pitch )
	{
		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "throw", idleAfter: 2 );
		PlaySample( "boid/boid_alert1.wav", pitch: pitch );
	}
}
