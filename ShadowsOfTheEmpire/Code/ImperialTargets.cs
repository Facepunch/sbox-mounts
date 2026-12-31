using Sandbox;

namespace ShadowsOfTheEmpire;

// Shared by Imperial and Xizor shooters. The actual damage receiver is the targeting
// identity. Never promote a prop, child hitbox or unoccupied chair to an NPC.
internal static class ImperialTargets
{
	// Live Sandbox AI setting. Only sensing changes. CombatPlayer still owns
	// mission presence, scripts, player weapons and physical hit attribution.
	internal static bool IgnorePlayers => Sandbox.Npcs.NpcConVars.NoTarget;

	internal static bool Ignored( Component actor ) => IgnorePlayers && actor.IsValid() &&
		(actor is PlayerController or Snowspeeder or Swoop or Outrider || actor.GameObject.GetComponent<PlayerController>().IsValid());

	internal static bool IgnoredSource( GameObject obj ) => IgnorePlayers && obj.IsValid() &&
		(obj.GetComponentInParent<PlayerController>().IsValid() || obj.GetComponentInParent<Snowspeeder>().IsValid() ||
		 obj.GetComponentInParent<Swoop>().IsValid() || obj.GetComponentInParent<Outrider>().IsValid());

	internal static bool Hostile( Component actor, Component shooter = null )
	{
		if ( actor == shooter ) return false;
		bool beast = shooter is EchoCombat { Beast: true };
		return HostileToFaction( actor, shooter, !beast && shooter.IsValid() && shooter.Tags.Has( "xizor" ), beast,
			shooter.IsValid() && shooter.Tags.Has( "sewer_creature" ), Independent( shooter ) );
	}

	static bool Independent( Component shooter ) =>
		shooter is Sandbox.Npcs.BaseNpc { Faction: "swoop_gang" or "ig88" };

	static bool HostileToFaction( Component actor, Component shooter, bool xizor, bool beast, bool creature, bool independent )
	{
		if ( !actor.IsValid() || !actor.Active || actor is not Component.IDamageable { Health: > 0 } ) return false;
		if ( shooter.IsValid() && Ignored( actor ) ) return false;
		if ( shooter.IsValid() && actor is MountedNpc { CombatReady: false } ) return false;
		bool rebel = shooter is Sandbox.Npcs.BaseNpc { Faction: "sote_rebel" };
		if ( rebel && (actor is PlayerController or Snowspeeder or Swoop or Outrider ||
			actor.GameObject.GetComponent<PlayerController>().IsValid() || actor.Tags.Has( "sote_rebel" )) ) return false;
		if ( actor is Outrider ship ) return ship.Cockpit.IsOccupied || ship.Gunner.IsOccupied;
		if ( actor is Snowspeeder or Swoop ) return actor.GetComponent<BaseChair>()?.IsOccupied == true;
		var obj = actor.GameObject;
		if ( obj.Tags.Has( "sewer_creature" ) ) return !creature;
		if ( creature ) beast = true;
		if ( actor is EchoCombat { Beast: true } ) return true;
		if ( independent && actor is Sandbox.Npcs.BaseNpc other &&
			other.Faction == ((Sandbox.Npcs.BaseNpc)shooter).Faction ) return false;
		if ( obj.Tags.Has( "gladiator_zone" ) || obj.Tags.Has( "ig88" ) && actor is not Sandbox.Npcs.BaseNpc ) return false;
		if ( actor is HothZone or EchoZone ) return beast || xizor || independent || rebel;
		var npc = actor as Sandbox.Npcs.BaseNpc;
		if ( !beast && npc is Sandbox.Npcs.BaseCombatNpc && shooter.IsValid() &&
			npc.GetDisposition( shooter.GameObject ) == Sandbox.Npcs.Disposition.Friendly ) return false;
		bool participant = npc.IsValid() || actor is EchoCombat || obj.Tags.Has( "npc" );
		if ( obj.Tags.Has( "xizor" ) || npc?.Faction == "xizor" ) return participant && !xizor;
		if ( actor is EchoCombat || obj.Tags.Has( "imperial" ) || obj.Tags.Has( "sote_imperial" ) ||
			npc?.Faction is "imperial" or "sote_imperial" ||
			obj.GetComponent<EchoWalker>().IsValid() || obj.GetComponent<HothWalker>().IsValid() )
			return participant && (beast || xizor || independent || rebel);
		if ( obj.GetComponent<PlayerController>().IsValid() )
			return !obj.GetComponentInParent<Snowspeeder>().IsValid() && !obj.GetComponentInParent<Swoop>().IsValid() && !obj.GetComponentInParent<Outrider>().IsValid();
		return participant && actor is not BaseChair;
	}

	internal static Vector3 Center( Component actor )
	{
		if ( actor is Snowspeeder or Swoop or Outrider || actor.Tags.Has( "sote_wing" ) ) return actor.WorldPosition;
		if ( actor.GetComponent<PlayerController>() is {} pc ) return actor.WorldPosition + Vector3.Up * (pc.CurrentHeight * 0.5f);
		if ( actor.GetComponent<NavMeshAgent>() is {} agent ) return actor.WorldPosition + Vector3.Up * (agent.Height * 0.5f);
		if ( actor.GetComponent<BoxCollider>() is {} box ) return box.WorldTransform.PointToWorld( box.Center );
		return actor.GameObject.GetBounds().Center;
	}

	internal static bool BelongsTo( GameObject hit, Component actor )
	{
		for ( var obj = hit; obj.IsValid(); obj = obj.Parent )
			if ( obj == actor.GameObject ) return true;
		return false;
	}

	// 43EFA0 compares distances from the sensor to actor centers within
	// the cone. Sandbox extends the eligible population beyond PC Spdr.
	internal static Component Nearest( Component shooter, Vector3 origin, Vector3 forward,
		float minimumDot, float maxDistanceSquared, bool checkSight, bool allowHidden = false, Component blocked = null, float verticalLimit = float.MaxValue,
		System.Collections.Generic.List<Component.IDamageable> receivers = null )
	{
		Component best = null, hidden = null;
		bool xizor = shooter.Tags.Has( "xizor" );
		bool creature = shooter.Tags.Has( "sewer_creature" );
		bool independent = Independent( shooter );
		float nearestHidden = maxDistanceSquared;
		// Hold one contender until we can compare it with the next one.
		// Test the nearer ray first. Equal distances retain scene order.
		Component pending = null;
		Vector3 pendingPoint = default;
		float pendingDistance = 0;

		void Consider( Component target, Vector3 at, float range )
		{
			if ( target != blocked && EchoPursuit.Clear( shooter, origin, target, at ) )
			{
				best = target;
				maxDistanceSquared = range;
			}
			else if ( allowHidden && range < nearestHidden )
			{
				nearestHidden = range;
				hidden = target;
			}
		}

		void Visit( Component.IDamageable receiver )
		{
			if ( receiver is not Component candidate || candidate.GameObject == shooter.GameObject || !HostileToFaction( candidate, shooter, xizor, false, creature, independent ) ) return;
			var point = Center( candidate );
			var delta = point - origin;
			if ( System.Math.Abs( delta.z ) > verticalLimit ) return;
			float distance = delta.LengthSquared;
			if ( distance <= 0 || distance >= maxDistanceSquared || forward.Dot( delta.Normal ) < minimumDot ) return;
			if ( !checkSight )
			{
				best = candidate;
				maxDistanceSquared = distance;
				return;
			}
			if ( pending != null )
			{
				if ( distance < pendingDistance )
				{
					Consider( candidate, point, distance );
					if ( pendingDistance >= maxDistanceSquared ) pending = null;
					return;
				}
				Consider( pending, pendingPoint, pendingDistance );
				pending = null;
				if ( distance >= maxDistanceSquared ) return;
			}
			pending = candidate;
			pendingPoint = point;
			pendingDistance = distance;
		}

		if ( receivers == null )
		{
			foreach ( var receiver in shooter.Scene.GetAllComponents<Component.IDamageable>() ) Visit( receiver );
		}
		else
		{
			foreach ( var receiver in receivers ) Visit( receiver );
		}
		if ( pending != null ) Consider( pending, pendingPoint, pendingDistance );
		return best ?? hidden;
	}
}
