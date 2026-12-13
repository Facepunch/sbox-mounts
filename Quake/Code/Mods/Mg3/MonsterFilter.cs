namespace Quake.Mods.Mg3;

[Hide]
public sealed class MonsterFilter : Component
{
	public struct Entry
	{
		public Component Actor { get; set; }
		public int ExcludedCounts { get; set; }
	}

	[Property] public List<Entry> Entries { get; set; } = [];

	internal void Apply( int runes )
	{
		int count = System.Numerics.BitOperations.PopCount( (uint)(runes & 15) );
		foreach ( var entry in Entries )
		{
			if ( (entry.ExcludedCounts & (1 << count)) == 0 || !entry.Actor.IsValid() ) continue;
			var actor = entry.Actor;
			if ( actor is Monster monster && monster.Level.IsValid() ) monster.Level.TotalMonsters--;
			var spawn = actor.GameObject.Parent?.GetComponent<MonsterSpawn>();
			var excluded = spawn.IsValid() ? spawn.GameObject : actor.GameObject;
			excluded.Enabled = false;
			excluded.Destroy();
		}
		Destroy();
	}
}
