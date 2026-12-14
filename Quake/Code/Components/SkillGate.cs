namespace Quake;

internal static class Difficulty
{
	internal static bool Includes( Skill skill, int flags ) =>
		(flags & (skill switch { Skill.Easy => 256, Skill.Normal => 512, _ => 1024 })) == 0;

	internal static string Destination( string map, Skill skill ) => skill switch
	{
		Skill.Easy => map + "/easy.scene",
		Skill.Hard => map + "/hard.scene",
		Skill.Nightmare => map + "/nightmare.scene",
		_ => map
	};

	internal static string CooperativeDestination( string map, Skill skill ) => skill switch
	{
		Skill.Easy => map + "/coop-easy.scene",
		Skill.Hard => map + "/coop-hard.scene",
		Skill.Nightmare => map + "/coop-nightmare.scene",
		_ => map + "/coop.scene"
	};
}

[Hide]
public sealed class SkillGate : Component, Component.ITriggerListener
{
	public enum Skill { Easy, Normal, Hard, Nightmare }

	[Property] public LevelTransition Exit { get; set; }
	[Property] public Skill Selection { get; set; }
	[Property] public Mods.Copper.CampaignDifficulty CopperDifficulty { get; set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.IsValid() && other.GetComponentInParent<PlayerController>().IsValid() ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		if ( Exit.IsValid() ) Exit.Skill = Selection;
		if ( CopperDifficulty.IsValid() ) CopperDifficulty.Select( Selection );
	}
}
