namespace Quake.Mods.Copper;

[Hide]
public sealed class CampaignDifficulty : Component
{
	[Property] public CampaignKeys Keys { get; set; }
	[Property] public LiquidMap Liquids { get; set; }
	[Property] public Skill Current { get; set; }

	internal void Select( Skill skill )
	{
		Current = skill;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) ApplyHealth( player );
	}

	internal void ApplyHealth( PlayerController player )
	{
		if ( CampaignLoadout.Vitals( player ) is not { Health: > 0 } health ) return;
		player.GetOrAddComponent<PlayerHealth>().Difficulty = this;
		float maximum = Current == Skill.Nightmare ? 50 : 100;
		CampaignLoadout.SetMaximumHealth( health, maximum );
		health.Health = maximum;
	}
}
