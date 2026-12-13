namespace Source1.Hl2;

public sealed class BugbaitWeapon : ProjectileWeapon
{
	internal override string ViewTransition( WeaponClips clips, string current, AnimationPlayer player, bool reloading )
		=> current == clips.Draw && player.Elapsed >= DeployTime ? clips.Idle : null;
}

public sealed class RocketLauncher : ProjectileWeapon
{
	internal override string ViewTransition( WeaponClips clips, string current, AnimationPlayer player, bool reloading )
	{
		if ( reloading || current is null || clips.LoweredIdle is null || !ShouldPlayIdle ) return null;
		var finishingLower = current == clips.Lower && player.InFadeOut;
		if ( !HasPrimaryAmmo() && !LiveRocket.IsValid() )
		{
			if ( current == clips.Idle ) return clips.Lower ?? clips.LoweredIdle;
			if ( current == clips.Fire || finishingLower ) return clips.LoweredIdle;
		}
		else if ( current == clips.LoweredIdle || finishingLower ) return clips.Raise ?? clips.Idle;
		return current == clips.Raise && player.InFadeOut ? clips.Idle : null;
	}
}
