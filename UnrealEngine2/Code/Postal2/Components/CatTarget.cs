using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

internal static class CatTarget
{
	internal static BaseNpc FindTarget( GameObject cat, float radius )
	{
		float nearest = radius * radius;
		BaseNpc best = null;
		foreach ( var obj in cat.Scene.FindInPhysics( new Sphere( cat.WorldPosition, radius ) ) )
		{
			var pawn = obj.GetComponentInParent<BaseNpc>();
			if ( !pawn.IsValid() || pawn.Health <= 0 || pawn.GameObject.Tags.Has( "postal2_cat" ) ) continue;
			float distance = cat.WorldPosition.DistanceSquared( pawn.WorldPosition );
			if ( distance >= nearest ) continue;
			var hit = cat.Scene.Trace.Ray( cat.WorldPosition, pawn.WorldPosition ).IgnoreGameObjectHierarchy( cat ).WithoutTags( "trigger" ).Run();
			if ( hit.Hit && hit.GameObject.GetComponentInParent<BaseNpc>() != pawn ) continue;
			nearest = distance;
			best = pawn;
		}
		return best;
	}
}
