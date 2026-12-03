namespace Source1.L4d2;

public sealed class MagazineFirearm : L4d.Firearm
{
	double _nextShot;

	public override void PrimaryAttack()
	{
		var clip = Clip1;
		base.PrimaryAttack();
		if ( !PrimaryAutomatic || Clip1 >= clip ) return;

		// Keep the authored cadence when a shot lands between simulation ticks.
		var now = Time.NowDouble;
		if ( now < _nextShot || now - _nextShot > Time.Delta ) _nextShot = now;
		_nextShot += PrimaryDelay;
		SetNextPrimaryFire( (float)(_nextShot - now) );
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( !Application.IsDedicatedServer && IsReloading && WeaponModel is not Source1.ViewModel && HoldGraph is not null )
			body.GetOrAddComponent<ReloadSounds>().Weapon = this;
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( !Networking.IsHost || Clip1 <= 0 || PrimaryAmmoType is null || !Inventory.IsValid() ) return;

		// Removing a partial magazine returns its rounds even when the reserve is already full.
		Inventory.SetAmmo( PrimaryAmmoType, Ammo1 + Clip1 );
		Clip1 = 0;
	}
}
