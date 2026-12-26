namespace BlackOps2;

/// <summary>What an enemy sounds like, by the game's names. A name that ends with * is any that starts like that.</summary>
public sealed class ZombieVoice
{
	/// <summary>Now and then, standing or walking about.</summary>
	public string Ambient { get; set; }
	/// <summary>Now and then, on the hunt.</summary>
	public string Chase { get; set; }
	public string Attack { get; set; }
	public string Pain { get; set; }
	public string Death { get; set; }
	public string Spawn { get; set; }
	/// <summary>All the time.</summary>
	public string Hum { get; set; }
	/// <summary>For animations that mark steps without naming a sound.</summary>
	public string Step { get; set; }

	public static ZombieVoice Zombie => new()
	{
		Ambient = "zmb_vocals_zombie_ambience",
		Chase = "zmb_vocals_zombie_sprint",
		Attack = "zmb_vocals_zombie_attack",
		Death = "zmb_vocals_zombie_death"
	};
}
