namespace IWEngine.WorldAtWar;

/// <summary>What an enemy sounds like, by the game's names.</summary>
public sealed class ZombieVoice
{
	/// <summary>Now and then, standing or walking about.</summary>
	public string Ambient { get; set; }
	/// <summary>Now and then, on the hunt.</summary>
	public string Chase { get; set; }
	/// <summary>The same without legs.</summary>
	public string Crawl { get; set; }
	public string Attack { get; set; }
	public string Pain { get; set; }
	public string Death { get; set; }
	public string Spawn { get; set; }
	/// <summary>All the time.</summary>
	public string Hum { get; set; }
	/// <summary>For animations that mark steps without naming a sound.</summary>
	public string Step { get; set; }

	public static ZombieVoice Zombie => new() { Ambient = "amb_vocals", Chase = "sprint_vocals", Crawl = "crawl_vocals", Attack = "attack_vocals", Death = "death_vocals", Spawn = "taunt_vocals", Step = "step_zombie" };

	public static ZombieVoice Hound => new()
	{
		Ambient = "anml_dog_growl",
		Chase = "anml_dog_bark",
		Attack = "anml_dog_attack_jump",
		Pain = "anml_dog_pain",
		Death = "zombie_dog_death_vox",
		Hum = "dog_trail_fire",
		Step = "dogstep_run_default"
	};
}
