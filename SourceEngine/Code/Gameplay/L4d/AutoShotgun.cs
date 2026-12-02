namespace Source1.L4d;

public sealed class AutoShotgun : Firearm
{
	bool _repeating;

	internal override float ScriptCycleTime( float cycle ) => 0.25f;

	protected override bool WantsPrimaryAttack()
	{
		if ( !Input.Down( "attack1" ) ) _repeating = false;
		// Keeping the trigger down adds a short pause after the normal shot cooldown.
		return base.WantsPrimaryAttack() && (!_repeating || NextPrimaryFire <= -0.2f);
	}

	protected override Vector2 PrepareVolley()
	{
		_repeating = true;
		return base.PrepareVolley();
	}
}
