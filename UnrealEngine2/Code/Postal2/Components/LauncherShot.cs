using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal struct LauncherShot
{
	TimeUntil next;
	TimeUntil? release;
	public bool Ready => next <= 0 && release is null;

	public bool Start( float extra, float variation, float notify, float duration )
	{
		if ( !Ready || !float.IsFinite( extra ) || extra < 0 || extra > variation ) return false;
		release = Weapon.FireTweenDuration + notify / (1 + extra);
		next = Weapon.FireTweenDuration + duration / (1 + extra);
		return true;
	}

	public bool Take()
	{
		if ( release is not { } time || time > 0 ) return false;
		release = null;
		return true;
	}

	public void Cancel() => release = null;
}
