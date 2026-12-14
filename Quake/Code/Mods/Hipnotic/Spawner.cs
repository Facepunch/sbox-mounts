namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Spawner : Component
{
	[Property] public string Prefab { get; set; }
	[Property] public string[] RandomMonsters { get; set; }
	[Property] public bool Repeat { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public Doo OnUsed { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public string[] Sounds { get; set; }
	private bool spent;

	public void Activate() => Spawn( null );

	public void Conjure( GameObject user )
	{
		if ( user.IsValid() ) Spawn( user );
	}

	private void Spawn( GameObject charmer )
	{
		if ( !Networking.IsHost || spent ) return;
		if ( Prefab is null && RandomMonsters is { Length: 5 } )
			Prefab = RandomMonsters[Game.Random.Float() switch { < 0.5f => 0, < 0.8f => 1, < 0.92f => 2, < 0.97f => 3, _ => 4 }];
		if ( Prefab is null || PrefabFile.Load( Prefab ) is not { } prefab ) return;
		var actor = GameObject.Clone( prefab, WorldTransform );
		if ( !actor.IsValid() ) return;
		if ( actor.GetComponent<Monster>() is { } monster )
		{
			actor.WorldPosition -= Vector3.Up * 24;
			monster.Level = Level;
			monster.OnKilled = OnUsed;
			if ( monster is Shambler shambler ) shambler.Nightmare = Level.IsValid() && Level.Skill == Skill.Nightmare;
			if ( charmer.IsValid() )
			{
				monster.Faction = Sandbox.Npcs.Factions.Ally;
				monster.Leader = charmer;
			}
			else if ( Repeat && Level.IsValid() ) Level.TotalMonsters++;
		}
		else if ( actor.GetComponent<SpikeMine>() is { } mine )
		{
			mine.Level = Level;
			mine.OnKilled = OnUsed;
			if ( Repeat && Level.IsValid() ) Level.TotalMonsters++;
		}
		else if ( actor.GetComponent<AmmoPickup>() is { } ammo ) ammo.OnPickup = OnUsed;
		else if ( actor.GetComponent<HealthPickup>() is { } health ) health.OnPickup = OnUsed;
		if ( Networking.IsActive ) actor.NetworkSpawn();
		spent = !Repeat && !charmer.IsValid();
		if ( Colors is { Length: > 0 } ) ShowSplash();
		if ( Sounds is { Length: > 0 } ) MapAudio.Play( Game.Random.FromArray( Sounds ), WorldPosition, delay: 0.2f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSplash()
	{
		if ( !Application.IsHeadless ) Splash.Teleport( WorldPosition, Colors );
	}
}
