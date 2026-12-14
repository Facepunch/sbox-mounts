using Sandbox.Physics;

namespace GoldSrc.Maps;

internal static class MapCollision
{
	internal static void SetPair( Scene scene, string first, string second, CollisionRules.Result result, CollisionRules.Result fallback = CollisionRules.Result.Unset )
	{
		var world = scene.PhysicsWorld;
		if ( world is null ) return;
		var existing = world.CollisionRules;
		if ( existing?.Pairs.GetValueOrDefault( (first, second) ) == result &&
			(fallback == CollisionRules.Result.Unset || existing.Defaults.GetValueOrDefault( first ) == fallback) ) return;

		// Each scene starts with the project's shared collision rules.
		var rules = new CollisionRules();
		if ( existing is not null )
		{
			rules.Defaults = new( existing.Defaults );
			rules.Pairs = new( existing.Pairs );
		}
		if ( fallback != CollisionRules.Result.Unset ) rules.Defaults[first] = fallback;
		rules.Pairs[(first, second)] = result;
		world.CollisionRules = Json.Deserialize<CollisionRules>( Json.Serialize( rules ) );
	}
}
