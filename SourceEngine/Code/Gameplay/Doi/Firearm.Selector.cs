namespace Source1.Doi;

public partial class Firearm
{
	const string SelectorActivity = "ACT_VM_FIREMODE";

	// Secondary attack aims, so the alternate fire has a key of its own. Sandbox binds nothing to it.
	const string SelectorKey = "h";

	bool _slowFire;
	TimeUntil _selectorReady;

	// Only a weapon with a second rate of fire, the BAR, has a selector.
	float? SlowCycle => (Setup.Data as WeaponData)?.SlowCycleTime;

	void ThinkSelector()
	{
		if ( SlowCycle is not null && HasOwner && !IsReloading && !IsDeploying && _selectorReady <= 0 && Input.Keyboard.Pressed( SelectorKey ) )
			SwitchFireRate();
	}

	/// <summary>Switches between rapid and slow automatic fire, with the selector's animation, which carries its sound.</summary>
	internal void SwitchFireRate()
	{
		if ( SlowCycle is not { } slow || Setup.Data?.CycleTime is not { } rapid ) return;
		_slowFire = !_slowFire;
		PrimaryDelay = _slowFire ? slow : rapid;
		var activity = IsAiming && ViewSequence( AimSelector ) is not null ? AimSelector : SelectorActivity;
		var turning = ReadyAfter( activity );
		_selectorReady = turning + 0.2f;
		DelayPrimaryFire( turning );
		if ( WeaponModel is ViewModel view && ViewSequence( activity ) is { } clip ) view.PlaySequence( clip );
	}
}
