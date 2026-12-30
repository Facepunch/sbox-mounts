using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public abstract class OpposingForceRifle : BulletWeapon
{
	private TimeUntil _reloadUnlock, _finishAt;
	private string _finishSequence;
	protected bool WaitingForReloadFinish => _finishSequence is not null;
	protected bool ReloadLocked => _reloadUnlock > 0;

	protected void ScheduleReloadFinish( string sequence, float delay, float duration )
	{
		_finishSequence = sequence;
		_finishAt = delay;
		_reloadUnlock = duration;
	}

	public override bool CanPrimaryAttack() => !ReloadLocked && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !ReloadLocked && base.CanSecondaryAttack();
	public override bool CanReload() => !ReloadLocked && base.CanReload();

	protected override void Think()
	{
		base.Think();
		if ( _finishSequence is not { } sequence || _finishAt > 0 ) return;
		_finishSequence = null;
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: (float)_reloadUnlock );
	}

	protected override void OnReloadCancelled()
	{
		ClearReloadFinish();
		base.OnReloadCancelled();
	}

	protected override void OnHolstered()
	{
		ClearReloadFinish();
		base.OnHolstered();
	}

	private void ClearReloadFinish()
	{
		_finishSequence = null;
		_reloadUnlock = 0;
	}

	protected bool BelowSurface()
	{
		if ( !Owner.IsValid() || !WaterBody.Find( Scene, Owner.EyePosition ).IsValid() ) return false;
		PlaySample( "weapons/357_cock1.wav", 0.8f );
		SetNextFire( 0.15f );
		return true;
	}
}
