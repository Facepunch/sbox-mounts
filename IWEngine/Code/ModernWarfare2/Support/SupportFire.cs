namespace IWEngine.ModernWarfare2;

/// <summary>Goes on whatever kills in place of a gun when someone called for help, on the host.</summary>
[Hide]
public sealed class SupportFire : Component
{
	/// <summary>The game's weapon for it, which has the picture that tells of such a kill.</summary>
	internal string Gun { get; set; }
	/// <summary>Which reward it belongs to.</summary>
	internal string Kind { get; set; }
	/// <summary>How often whoever called had died by then. Kills only add to the streak of the same life.</summary>
	internal int Life { get; set; }
	/// <summary>How many it got so far.</summary>
	internal int Kills { get; set; }

	internal string Icon => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.WeaponOf( Gun )?.KillIcon ?? Kind switch
	{
		Streak.Airstrike or Streak.Stealth or Streak.Harrier => "death_airstrike",
		Streak.Nuke => "death_nuke",
		Streak.Airdrop or Streak.MegaAirdrop => "airdrop_crate_icon",
		Streak.Sentry or Match.SentryItem => "hud_icon_sentrygun",
		Streak.Predator => "hud_icon_remote_missile",
		Streak.Gunship => "hud_icon_ac130",
		_ => "hud_icon_artillery"
	};

	internal static SupportFire On( GameObject thing, string gun, string kind, int life )
	{
		var made = thing.AddComponent<SupportFire>();
		(made.Gun, made.Kind, made.Life) = (gun, kind, life);
		return made;
	}
}
