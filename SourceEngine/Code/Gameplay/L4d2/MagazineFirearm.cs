namespace Source1.L4d2;

public class MagazineFirearm : L4d.Firearm
{
	double _nextShot;
	TimeUntil _nextBurst;
	int _packedReserve;

	internal override bool UsesBurstFire => Burst is { Rounds: > 1 };
	protected virtual float ShotInterval => PrimaryDelay;

	public override bool CanPrimaryAttack() => _nextBurst <= 0 && base.CanPrimaryAttack();

	protected override void SetBurstCooldown( BurstSettings burst )
	{
		base.SetBurstCooldown( burst );
		// Reload is available one round interval after the final shot, before the next burst.
		_nextBurst = burst.Cycle;
		SetNextPrimaryFire( burst.Rounds * burst.Interval );
	}

	public override void PrimaryAttack()
	{
		var clip = Clip1;
		base.PrimaryAttack();
		if ( !PrimaryAutomatic || UsesBurstFire || Clip1 >= clip ) return;

		// Keep the authored cadence when a shot lands between simulation ticks.
		var now = Time.NowDouble;
		if ( now < _nextShot || now - _nextShot > Time.Delta ) _nextShot = now;
		_nextShot += ShotInterval;
		SetNextPrimaryFire( (float)(_nextShot - now) );
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		ReloadSounds.Listen( body, this );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( !Networking.IsHost || Clip1 <= 0 || PrimaryAmmoType is null || !Inventory.IsValid() ) return;

		// Removing a partial magazine returns its rounds even when the reserve is already full.
		Inventory.SetAmmo( PrimaryAmmoType, Ammo1 + Clip1 );
		Clip1 = 0;
	}

	protected override bool OnDrop()
	{
		var inventory = Inventory;
		if ( !base.OnDrop() ) return false;
		if ( !inventory.IsValid() || PrimaryAmmoType is null ) return true;

		// Sandbox can hold several guns sharing one reserve. Pack it with the last one dropped.
		if ( inventory.Items.OfType<BaseCombatWeapon>().Any( w => w != this &&
			(w.PrimaryAmmoType == PrimaryAmmoType || w.SecondaryAmmoType == PrimaryAmmoType) ) ) return true;

		var reserve = inventory.GetAmmo( PrimaryAmmoType );
		if ( reserve == int.MaxValue ) return true;
		_packedReserve = inventory.TakeAmmo( PrimaryAmmoType, reserve );
		return true;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( _packedReserve <= 0 ) return;

		if ( !inventory.HasAmmo( PrimaryAmmoType ) )
			inventory.SetAmmo( PrimaryAmmoType, _packedReserve );
		else
			inventory.GiveAmmo( PrimaryAmmoType, _packedReserve );
		_packedReserve = 0;
	}
}
