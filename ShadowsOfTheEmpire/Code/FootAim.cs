using Sandbox;
using Sandbox.Npcs;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class EchoEncounter
{
	static bool Boss( Component target ) => target is EchoZone or HothZone or JunkHunter ||
		target.Tags.Has( "boss" ) || target.GetComponentInParent<EchoWalker>().IsValid() ||
		target.GetComponentInParent<HothWalker>().IsValid();

	static bool PlayerEnemy( Component target, GameObject owner )
	{
		if ( Boss( target ) ) return false;
		if ( target is MountedNpc mounted ) return mounted.CombatReady;
		if ( target is TrainEnemy ) return true;
		if ( target.GetComponentInParent<BaseNpc>() is { } npc )
			return npc.GetDisposition( owner ) == Disposition.Hostile;
		return target.Tags.Has( "npc" ) && !target.Tags.Has( "friendly" ) && !target.Tags.Has( "civilian" );
	}

	Component MissileTarget( GameObject owner, Vector3 origin, Vector3 direction )
	{
		// A combat NPC supplies its own aim and faction relationships.
		if ( owner.GetComponent<BaseCombatNpc>() is { } npc )
		{
			var enemy = npc.Senses?.FindBestTarget();
			return enemy.IsValid() && npc.GetDisposition( enemy ) == Disposition.Hostile &&
				enemy.GetComponentInParent<IDamageable>() is Component target && !ImperialTargets.Ignored( target ) && !Boss( target ) ? target : null;
		}
		// Preserve an aimed hit throughout the five-second flight, including
		// a manual shot at a boss that must never become a homing target.
		var ray = Scene.Trace.Ray( origin, origin + direction * (40 * 5 * Unit) )
			.UseHitboxes().IgnoreGameObjectHierarchy( owner ).Run();
		if ( ray.GameObject.IsValid() && ray.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 } hit &&
			hit is Component actor )
			return actor is SewerShot || Boss( actor ) || actor.GetComponentInParent<PlayerController>().IsValid() ? null : actor;
		return SelectTarget( owner, origin, direction, true, out _ );
	}

	// 4089C7 clamps the test height, but 408AE1 returns the midpoint for firing.
	// Both Humn and class-four Misl use nearest-first selection (flag 1).
	Component SelectTarget( GameObject owner, Vector3 origin, Vector3 forward, bool missile, out Vector3 point )
	{
		Component best = null;
		point = default;
		float range = missile ? 500 : 150;
		float nearest = range * range * Unit; // 408927 squares the initial limit, 4290CA returns length.
		float threshold = missile ? .7071f : .906f;
		foreach ( var victim in Scene.GetAllComponents<IDamageable>() )
		{
			if ( victim is not Component c || c is SewerShot || !c.IsValid() || !c.Active || victim.Health <= 0 ||
				c.GameObject == owner || c.GetComponentInParent<PlayerController>().IsValid() ||
				(missile ? Boss( c ) : !PlayerEnemy( c, owner )) ) continue;
			var bounds = c.GameObject.GetBounds();
			if ( bounds.Mins.z > bounds.Maxs.z ) continue;
			var center = bounds.Center;
			var delta = center.WithZ( Math.Clamp( origin.z, bounds.Mins.z, bounds.Maxs.z ) ) - origin;
			float distance = delta.Length;
			if ( distance <= .5f * Unit || distance >= nearest || delta.Dot( forward ) <= threshold * distance ) continue;
			nearest = distance;
			best = c;
			point = center;
		}
		return best;
	}

	internal Vector3 AimDirection( GameObject owner, Ray aim, Vector3 origin )
	{
		var direct = Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * (200 * 5 * Unit) )
			.UseHitboxes().IgnoreGameObjectHierarchy( owner ).Run();
		var direction = (direct.EndPosition - origin).Normal;
		if ( owner.GetComponent<BaseCombatNpc>().IsValid() ) return direction;
		if ( direct.GameObject.IsValid() &&
			direct.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 } ) return direction;

		var candidate = SelectTarget( owner, aim.Position, aim.Forward, false, out var point );
		if ( !candidate.IsValid() ) return direction;
		var delta = point - origin;
		// 4142C0 compares squared distance with ((.9 - .1) * far)^2.
		float limit = .8f * (Player.IsValid() && Player.GameObject == owner ? aimFar : DefaultFar) * Unit;
		if ( delta.LengthSquared >= limit * limit || delta.Dot( aim.Forward ) <= 0 ) return direction;
		var cover = Scene.Trace.Ray( origin, point ).UseHitboxes().IgnoreGameObjectHierarchy( owner ).Run();
		if ( cover.StartedSolid || cover.Hit && !ImperialTargets.BelongsTo( cover.GameObject, candidate ) ) return direction;
		return delta.Normal;
	}
}
