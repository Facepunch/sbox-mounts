using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public abstract class PairedHandgun : BrutalFirearm
{
	internal abstract string PairedPickupPath { get; }
	internal virtual bool IsPaired => false;
	internal abstract void SwitchingFromPartner();
	internal virtual string PreferredWorldModel => "models/p_python.mdl";
	internal override string WorldModelPath => ContentMount?.FindMountPath( PreferredWorldModel ) is not null
		? PreferredWorldModel
		: "models/p_357.mdl";

	bool _nextShotLeft;

	bool IsPartner( PairedHandgun weapon ) => weapon.IsPaired != IsPaired && weapon.PairedPickupPath == PairedPickupPath;
	PairedHandgun FindPartner( BaseInventoryComponent inventory ) =>
		inventory?.Items.OfType<PairedHandgun>().FirstOrDefault( IsPartner );

	internal override void BindAmmoTypes()
	{
		base.BindAmmoTypes();
		if ( IsPaired ) SecondaryAmmoType = PrimaryAmmoType;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var existing = inventory.Items.OfType<PairedHandgun>().FirstOrDefault( weapon => weapon != this && weapon.GetType() == GetType() );
		if ( !existing.IsValid() || Slot >= 0 ) return base.OnAdding( inventory );

		var rounds = Clip1 < 0 ? ClipMaxSize : Clip1;
		if ( IsPaired )
		{
			rounds += Clip2 < 0 ? SecondaryClipSize : Clip2;
			if ( inventory.GiveAmmo( PrimaryAmmoType, rounds ) <= 0 ) return false;
		}
		else
		{
			if ( FindPartner( inventory ).IsValid() || inventory.Pickup( PairedPickupPath ) is not PairedHandgun pair )
				return base.OnAdding( inventory );
			pair.Clip2 = rounds;
		}

		GetComponent<Maps.Relay>()?.Trigger( inventory.GameObject );
		GameObject.Destroy();
		return false;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( FindPartner( inventory ) is not { } partner ) return;

		if ( !IsPaired )
		{
			if ( partner.Clip1 == 0 ) partner.Clip1 = Clip1;
			else if ( Clip1 > 0 ) inventory.GiveAmmo( PrimaryAmmoType, Clip1 );
		}

		Clip1 = partner.Clip1;
	}

	protected override void OnRemoved( BaseInventoryComponent inventory )
	{
		base.OnRemoved( inventory );
		if ( Inventory == inventory || FindPartner( inventory ) is not { } partner ) return;
		// Only one inventory entry can take the shared right-hand rounds out of the inventory.
		if ( IsPaired )
		{
			Clip1 = 0;
		}
		else
		{
			Clip1 = partner.Clip1;
			partner.Clip1 = 0;
		}
	}

	protected override bool OnHolstering( BaseInventoryItem next )
	{
		if ( !base.OnHolstering( next ) ) return false;
		if ( next is PairedHandgun weapon && IsPartner( weapon ) ) weapon.SwitchingFromPartner();
		return true;
	}

	protected override void OnHolstered()
	{
		// Pass the current right-hand magazine to the other inventory entry before it equips.
		if ( (Networking.IsHost || !IsProxy) && FindPartner( Inventory ) is { } partner )
			partner.Clip1 = Clip1;
		base.OnHolstered();
	}

	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() || (IsPaired && Clip2 > 0);
	protected override bool WantsReload() => IsPaired
		? Input.Pressed( "reload" ) || (AutoReload && !HasPrimaryAmmo() && NextPrimaryFire <= 0 && !Input.Down( "attack1" ) && !Input.Down( "attack2" ))
		: base.WantsReload();

	internal bool TrySpendPairedRound( out bool left )
	{
		left = IsHeld && Clip2 > 0 && (_nextShotLeft || Clip1 <= 0);
		if ( IsHeld && !(left ? TakeSecondaryAmmo() : TakePrimaryAmmo()) ) return false;
		_nextShotLeft = !left;
		return true;
	}

	internal void FirePairedShot( bool left, float delayWithOnePistol )
	{
		var config = Ballistics;
		var aim = Owner.IsValid() ? OffsetLaunchRay( new Vector3( 0, left ? 5 : -5, 0 ) ) : AimRay;
		var hit = BulletTrace( aim, config.Range, config.Radius ).Run();
		ShootBullet( hit, config.Damage, config.Force );
		TimeSinceShoot = 0;
		SetNextPrimaryFire( Clip1 <= 0 || Clip2 <= 0 ? delayWithOnePistol : PrimaryDelay );
		ShootEffects( new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, aim.Position ) );
	}
}
