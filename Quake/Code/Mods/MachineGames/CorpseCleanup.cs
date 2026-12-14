namespace Quake.Mods.MachineGames;

[Hide]
public sealed class CorpseCleanup : Component
{
	public void Activate()
	{
		if ( !Networking.IsHost || !CampaignLoadout.IsMultiplayer ) return;
		foreach ( var corpse in Scene.GetAllComponents<MonsterCorpse>().ToArray() )
			if ( corpse.IsValid() ) corpse.GameObject.Destroy();
		GameObject.Destroy();
	}
}
