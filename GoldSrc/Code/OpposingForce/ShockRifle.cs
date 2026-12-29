using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Shock Roach" ), Category( "Opposing Force" )]
[WeaponPickup( "shock", "stuff", 10, WeaponBucket.Primary, 5, ClassName = "shockrifle", PickupModel = "w_shock_rifle", Mount = "opfor", SelectionBucket = 6, Weight = 15 )]
public sealed class ShockRifle : ProjectileWeapon
{
	internal const string PickupPath = "mount://opfor/entities/items/weapon_shockrifle.prefab";
	private TimeUntil _recharge, _nextShot;
	private static float RechargeInterval => WeaponDamage.Deathmatch ? 0.25f : 0.5f;
	private static float ShotInterval => WeaponDamage.Deathmatch ? 0.1f : 0.2f;

	internal override string ShotSequence => "fire";
	internal override string ShotSound => "weapons/shock_fire.wav";
	internal override float? IdleAfterShot => 0.33f;
	internal override (string Name, float? Delay) IdleAnimation => ("idle1", 100f / 30);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		UsesClips = false;
		StartingAmmo = 10;
		PrimaryDelay = ShotInterval;
	}

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( ShotInterval );
		FireShock( AimRay );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void FireShock( Ray ray )
	{
		if ( _nextShot > 0 || !IsActive || !Owner.IsValid() || Ammo1 <= 0 ) return;
		PrimaryDelay = ShotInterval;
		if ( !WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			TryLaunch( ray, Release );
			return;
		}

		var charge = Ammo1;
		Inventory.SetAmmo( PrimaryAmmoType, 0 );
		_nextShot = ShotInterval;
		_recharge = 1;
		ContentMount?.NpcAudio.Emit( "weapons/shock_discharge.wav", WorldPosition );
		Blast.DamageInRadius( GameObject, Owner.GameObject, Owner.WorldPosition + Vector3.Up * 32, charge * 100, charge * 150, "blast", "alwaysgib" );
	}

	internal override bool Release( Ray ray )
	{
		if ( ray.Forward.IsNearlyZero() ) return false;
		var aim = Rotation.LookAt( ray.Forward );
		var eye = Owner.EyePosition;
		var muzzle = eye + aim.Forward * 16 + aim.Right * 9 - aim.Up * 7;
		var trace = Scene.Trace.Ray( eye, muzzle ).IgnoreGameObjectHierarchy( Owner.GameObject ).Run();
		ShockBolt.Launch( Owner.GameObject, trace.EndPosition, aim.Forward );
		_nextShot = ShotInterval;
		_recharge = 1;
		return true;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( Networking.IsHost ) _recharge = RechargeInterval;
		PlaySample( "weapons/shock_draw.wav" );
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost && Inventory.IsValid() && Ammo1 == 0 ) Inventory.GiveAmmo( PrimaryAmmoType, 1 );
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive || !Inventory.IsValid() || Ammo1 >= MaxReserveAmmo || _recharge > 0 ) return;
		var interval = RechargeInterval;
		var count = 1 + (int)(-(float)_recharge / interval);
		_recharge = (float)_recharge + count * interval;
		if ( Inventory.GiveAmmo( PrimaryAmmoType, count ) > 0 )
			ContentMount?.NpcAudio.Emit( "weapons/shock_recharge.wav", WorldPosition );
	}
}
