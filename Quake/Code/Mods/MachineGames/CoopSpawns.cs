namespace Quake.Mods.MachineGames;

[Hide]
public sealed class CoopSpawns : Component
{
	public readonly record struct Start( SpawnPoint Point, string Group, bool InitiallyActive );
	[Property] public List<Start> Starts { get; set; } = [];
	[Property] public CampaignLoadout Loadout { get; set; }
	internal int Weapons { get; private set; }
	private string selected;
	private bool? multiplayer;

	protected override void OnStart() => Refresh();

	internal void Refresh()
	{
		if ( !Networking.IsHost ) return;
		bool connected = CampaignLoadout.IsMultiplayer;
		if ( multiplayer == connected ) return;
		multiplayer = connected;
		if ( !connected )
		{
			selected = null;
			Weapons = 0;
		}
		Apply();
	}

	public void SelectGroup( string group )
	{
		if ( !Networking.IsHost ) return;
		Refresh();
		if ( multiplayer != true ) return;
		selected = group;
		Weapons = Loadout.IsValid() ? Loadout.PartyWeapons() : 0;
		Apply();
	}

	private void Apply()
	{
		foreach ( var start in Starts )
		{
			if ( !start.Point.IsValid() ) continue;
			bool active = selected is null ? start.InitiallyActive : start.Group == selected;
			start.Point.Enabled = multiplayer == true && active;
			start.Point.Priority = 6;
		}
	}
}
