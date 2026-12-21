namespace Quake.Mods.Rogue;

[Hide]
public sealed class LavaManSpawn : Component
{
	[Property] public string Prefab { get; set; }
	[Property] public Skill Skill { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public Doo OnKilled { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || PrefabFile.Load( Prefab ) is not { } prefab ) return;
		var actor = GameObject.Clone( prefab, new Transform( WorldPosition - Vector3.Up * 24, WorldRotation ) );
		var monster = actor.GetComponent<LavaMan>();
		monster.SetSkill( Skill );
		monster.Level = Level;
		monster.OnKilled = OnKilled;
		if ( Networking.IsActive ) actor.NetworkSpawn();
		monster.Wake( user );
		GameObject.Destroy();
	}
}
