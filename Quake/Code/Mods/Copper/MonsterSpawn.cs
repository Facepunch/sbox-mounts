using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Quake.Mods.Copper;

[Hide]
public sealed class MonsterSpawn : Component
{
	[Property] public Component Map { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public string Prefab { get; set; }
	[Property] public Skill Skill { get; set; }
	[Property] public int Count { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public float Variation { get; set; }
	[Property] public bool WaitForClear { get; set; }
	[Property] public bool WakeOnArrival { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public string[] Sounds { get; set; }
	[Property] public PathCorner Patrol { get; set; }
	[Property] public string CornerSound { get; set; }
	[Property] public Doo OnKilled { get; set; }

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Count == 0 || !Map.IsValid() || PrefabFile.Load( Prefab ) is not { } prefab ) return;
		var origin = WorldPosition;
		var actor = GameObject.Clone( prefab, new Transform( origin - Vector3.Up * 24, WorldRotation ), Map.GameObject, startEnabled: false );
		if ( actor.GetComponent<Monster>( true ) is not { } monster )
		{
			actor.Destroy();
			return;
		}
		monster.Level = Level;
		monster.OnKilled = OnKilled;
		monster.PatrolCorner = Patrol;
		monster.CornerSound = CornerSound;
		if ( monster is Shambler shambler ) shambler.Nightmare = Skill == SkillGate.Skill.Nightmare;
		if ( Count == -4 )
		{
			Count = System.Math.Max( 1, Connection.All.Count );
			if ( Level.IsValid() ) Level.TotalMonsters += Count;
		}
		if ( Count > 0 ) Count--;
		else if ( Level.IsValid() ) Level.TotalMonsters++;
		if ( user.IsValid() && user.GetComponent<BaseNpc>()?.ActiveSchedule is CombatEngageSchedule fight )
			user = fight.Target;
		float delay = System.MathF.Max( 0.01f, Wait ) + Game.Random.Float() * System.MathF.Max( 0.05f, Variation );
		_ = Arrive( monster, origin, delay, WakeOnArrival ? user : null, Velocity, WaitForClear, Colors, Sounds );
	}

	private static async Task Arrive( Monster monster, Vector3 origin, float delay, GameObject enemy,
		Vector3 velocity, bool waitForClear, Color32[] colors, string[] sounds )
	{
		await GameTask.DelaySeconds( delay );
		if ( !monster.IsValid() ) return;
		var hull = monster.GetComponent<BoxCollider>( true );
		var bounds = hull.IsValid() ? BBox.FromPositionAndSize( hull.Center, hull.Scale ) : default;
		if ( waitForClear && hull.IsValid() )
		{
			var area = new BBox( monster.WorldPosition + bounds.Mins, monster.WorldPosition + bounds.Maxs ).Grow( 4 );
			while ( monster.Scene.FindInPhysics( area ).Any( go => go.GetComponentInParent<BaseNpc>() is { Health: > 0 } ) )
			{
				await GameTask.DelaySeconds( 0.5f );
				if ( !monster.IsValid() ) return;
			}
		}
		var actor = monster.GameObject;
		actor.Enabled = true;
		if ( Networking.IsActive ) actor.NetworkSpawn();
		if ( colors is { Length: > 0 } || sounds is { Length: > 0 } )
			PointEffect.Teleport( origin, colors, sounds is { Length: > 0 } ? Game.Random.FromArray( sounds ) : null );
		if ( hull.IsValid() ) Telefrag.Place( actor, actor.WorldPosition, bounds, false );
		if ( !monster.IsValid() || monster.Health <= 0 ) return;
		if ( velocity != Vector3.Zero ) monster.Launch( velocity );
		if ( enemy.IsValid() ) monster.Wake( enemy );
	}
}
