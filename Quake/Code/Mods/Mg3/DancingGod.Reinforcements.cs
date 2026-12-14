namespace Quake.Mods.Mg3;

public sealed partial class DancingGod
{
	[Property] public Vector3[] ZombieSpawns { get; set; }
	[Property] public string ZombiePrefab { get; set; }
	private readonly List<Zombie> reinforcements = [];
	private TimeUntil[] markerCooldown;
	private TimeUntil nextSummon;
	private bool secondSummon;

	private void SummonZombie()
	{
		if ( ZombieSpawns is not { Length: > 0 } || ZombiePrefab is null ) return;
		reinforcements.RemoveAll( x => !x.IsValid() || x.Health <= 0 );
		if ( reinforcements.Count >= 33 ) return;

		markerCooldown ??= new TimeUntil[ZombieSpawns.Length];
		int selected = -1, available = 0;
		for ( int i = 0; i < markerCooldown.Length; i++ )
			if ( markerCooldown[i] <= 0 && Game.Random.Int( 1, ++available ) == 1 ) selected = i;
		if ( selected < 0 || PrefabFile.Load( ZombiePrefab ) is not { } prefab ) return;
		var actor = GameObject.Clone( prefab, new Transform( ZombieSpawns[selected] ) );
		if ( !actor.IsValid() ) return;
		if ( actor.GetComponent<Zombie>() is not { } zombie )
		{
			actor.Destroy();
			return;
		}

		zombie.Level = Level;
		zombie.BeginBuried();
		if ( zombie.Weapon is FleshThrow hand )
		{
			hand.Npc = hand.Npc with { MaxRange = 120 };
			hand.ImmuneTag = "quake_oldone_family";
		}
		if ( Level.IsValid() ) Level.TotalMonsters++;
		reinforcements.Add( zombie );
		markerCooldown[selected] = 8;
		if ( Networking.IsActive ) actor.NetworkSpawn();
	}
}
