namespace Quake.Mods.Mg3;

[Hide]
public sealed class SkillRelay : Component
{
	[Property] public LevelTransition Level { get; set; }
	[Property] public Skill Selection { get; set; }
	[Property] public bool Bloody { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || !Level.IsValid() || !Level.Runes.IsValid() || !user.IsValid()
			|| user.GetComponentInParent<PlayerController>() is not { } player ) return;

		Level.Skill = Selection;
		if ( Bloody ) Level.Runes.Collect( KnightHead.Active, false );
		else Level.Runes.Clear( KnightHead.Active );
		MapSecrets.ShowMessage( Bloody ? "Bloody Nightmare selected" : $"{Selection} selected", player.Network.Owner );
	}
}
