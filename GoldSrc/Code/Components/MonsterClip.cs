using Sandbox.Engine.Resources;
using Sandbox.Physics;

namespace GoldSrc.Maps;

public sealed class MonsterClip : MapEntity
{
	internal const string BrushTag = "goldsrc_monsterclip";
	private const string MonsterTag = "goldsrc_hitmonsterclip";
	internal static NavMeshAreaDefinition Area => GameResource.Load<NavMeshAreaDefinition>( "goldsrc/monsterclip.navarea" );

	protected override void OnEnabled()
	{
		var world = Scene.PhysicsWorld;
		if ( world is null ) return;
		Scene.NavMesh.ExcludedBodies.Add( BrushTag );
		MapCollision.SetPair( Scene, BrushTag, MonsterTag, CollisionRules.Result.Collide, CollisionRules.Result.Ignore );
	}

	internal static void Restrict( GameObject go )
	{
		go.Tags.Add( MonsterTag );
		if ( go.GetComponent<NavMeshAgent>( true ) is {} agent && Area is {} area )
			agent.ForbiddenAreas.Add( area );
	}
}
