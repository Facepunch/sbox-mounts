namespace IWEngine.CallOfDuty4;

/// <summary>Goes on whatever kills in place of a gun when someone called for help, on the host.</summary>
[Hide]
public sealed class SupportFire : Component
{
	/// <summary>The picture that tells of such a kill.</summary>
	internal string Icon { get; set; }
	/// <summary>How often whoever called had died by then. Kills only add to the streak of the same life.</summary>
	internal int Life { get; set; }

	internal static SupportFire On( GameObject thing, string icon, int life )
	{
		var made = thing.AddComponent<SupportFire>();
		(made.Icon, made.Life) = (icon, life);
		return made;
	}
}
