namespace Source1.Doi;

public partial class Firearm
{
	const string SelectorActivity = "ACT_VM_FIREMODE";

	// Secondary attack aims, so the alternate fire has a key of its own. Sandbox binds nothing to it.
	const string SelectorKey = "h";

	bool _slowFire;
	TimeUntil _selectorReady;

	// A weapon with a second rate of fire, the BAR, has a selector, and so has one that fires both semi-automatically and automatically.
	float? SlowCycle => (Setup.Data as WeaponData)?.SlowCycleTime;
	bool SelectsFire => (Setup.Data as WeaponData)?.SelectsFire == true;

	void ThinkSelector()
	{
		if ( (SlowCycle is not null || SelectsFire) && HasOwner && !IsReloading && !IsDeploying && _selectorReady <= 0 && Input.Keyboard.Pressed( SelectorKey ) )
			SwitchFireRate();
	}

	// A soldier has no selector to reach for, and fires its automatic setting.
	public override bool CanPrimaryAttack()
	{
		if ( SelectsFire && NpcControlled && !PrimaryAutomatic ) SetFireMode( true );
		return base.CanPrimaryAttack();
	}

	void SetFireMode( bool automatic )
	{
		PrimaryAutomatic = automatic;
		ContinuousFireRate = automatic;
	}

	/// <summary>Switches between rapid and slow automatic fire, or between semi-automatic and automatic, with the selector's animation, which carries its sound.</summary>
	internal void SwitchFireRate()
	{
		if ( SlowCycle is { } slow && Setup.Data?.CycleTime is { } rapid )
		{
			_slowFire = !_slowFire;
			PrimaryDelay = _slowFire ? slow : rapid;
		}
		else if ( SelectsFire ) SetFireMode( !PrimaryAutomatic );
		else return;
		var activity = IsAiming && ViewSequence( AimSelector ) is not null ? AimSelector : SelectorActivity;
		var turning = ReadyAfter( activity );
		_selectorReady = turning + 0.2f;
		DelayPrimaryFire( turning );
		if ( WeaponModel is ViewModel view && ViewSequence( activity ) is { } clip ) view.PlaySequence( clip );
	}
}
