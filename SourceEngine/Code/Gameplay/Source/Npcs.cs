using System;
using Sandbox.Npcs;

namespace Source1;

/// <summary>Shared by the mounted NPCs and their behaviours: hit timing, grab points and knockback.</summary>
public static class Npcs
{
	/// <summary>A melee hull can damage several props before it reaches the first hostile character.</summary>
	internal static (GameObject Character, Vector3 Position, Prop Prop, SceneTraceResult Contact) TraceMelee(
		BaseNpc attacker, GameObject weapon, SceneTrace sweep, Vector3 end, Vector3 center, float damage, float forceScale, bool hitAnyCharacter = false )
	{
		var props = new HashSet<Prop>();
		Prop lastProp = null;
		SceneTraceResult contact = default;
		foreach ( var tr in sweep.RunAll().OrderBy( hit => hit.Fraction ) )
		{
			var hit = tr.GameObject;
			if ( !hit.IsValid() ) return (null, tr.EndPosition, lastProp, contact);
			var character = hit.GetComponentInParent<BaseNpc>()?.GameObject ?? hit.GetComponentInParent<PlayerController>()?.GameObject;
			if ( character.IsValid() )
			{
				if ( hitAnyCharacter || attacker.GetDisposition( character ) == Disposition.Hostile )
					return (character, tr.EndPosition, lastProp, tr);
				continue;
			}

			var prop = hit.GetComponentInParent<Prop>();
			if ( !prop.IsValid() ) return (null, tr.EndPosition, lastProp, lastProp is null ? tr : contact);
			if ( !props.Add( prop ) ) continue;
			lastProp = prop;
			contact = tr;
			if ( damage == 0 ) continue;
			var impulse = (prop.GameObject.GetBounds().Center - center).Normal * (DamageForce.FromDamage( damage ) * forceScale);
			PropDamage.ApplyHit( prop.GameObject, attacker.GameObject, weapon, center, center, impulse, damage, ["melee"] );
		}
		return (null, end, lastProp, contact);
	}

	internal static Component.IPressable.Tooltip? FollowTooltip( bool canFollow, GameObject leader )
	{
		if ( !canFollow ) return null;
		return leader.IsValid()
			? new( "#npc.action.stop_following", "person_off", null )
			: new( "#npc.action.follow", "follow_the_signs", null );
	}

	internal static GameObject FollowPlayer( GameObject source, Vector3 npcPosition, float range = 160 )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.WorldPosition.DistanceSquared( npcPosition ) > range * range ) return null;
		return Rpc.Caller is null || player.Network.Owner == Rpc.Caller ? player.GameObject : null;
	}

	/// <summary>When a creature's attack clip lands its hits: the mounted impact markers when the author supplied them, else the fallback delay.</summary>
	public static (float Time, string Event)[] AttackCues( Model model, string clip, float fallback, int hitEvent = 0 )
	{
		if ( model?.AnimationClips().TryGetValue( clip ?? "", out var animation ) != true ) return [(fallback, null)];
		var impacts = ModelSequences.Of( model ).Get( clip )?.Events
			// AE_ZOMBIE_ATTACK_SCREAM is only the attack sound
			.Where( e => e.Name?.StartsWith( "AE_ZOMBIE_ATTACK_", StringComparison.Ordinal ) == true && e.Name != "AE_ZOMBIE_ATTACK_SCREAM"
				|| hitEvent != 0 && e.Id == hitEvent
				|| e.Name?.Contains( "_MELEE_HIT", StringComparison.Ordinal ) == true
				|| e.Name?.StartsWith( "AE_HUNTER_MELEE_ATTACK_", StringComparison.Ordinal ) == true
				|| e.Name is "AE_VORTIGAUNT_ZAP_SHOOT" or "AE_VORTIGAUNT_CLAW_LEFT" or "AE_VORTIGAUNT_CLAW_RIGHT" or "AE_VORTIGAUNT_KICK"
				or "AE_ZOMBIE_POISON_SPIT" or "AE_ANTLION_WORKER_SPIT" or "AE_HUNTER_MELEE_HIT" or "AE_ANTLIONGUARD_SHOVE" )
			.Select( e => (Time: Math.Clamp( e.Cycle, 0, 1 ) * animation.Duration, Event: e.Name) ).DistinctBy( cue => cue.Time ).OrderBy( cue => cue.Time ).ToArray();
		return impacts is { Length: > 0 } ? impacts : [(fallback, null)];
	}

	/// <summary>
	/// The health on an object that others can read and restore, or null: its first damageable with a maximum.
	/// An object can carry several damageables, such as a seat that only forwards damage.
	/// </summary>
	public static Component.IDamageable HealthOf( GameObject target )
	{
		if ( !target.IsValid() ) return null;
		foreach ( var damageable in target.GetComponents<Component.IDamageable>() )
			if ( damageable.MaxHealth > 0 ) return damageable;
		return null;
	}

	/// <summary>The armour on an object that others can read and recharge, or null: its first damageable with a maximum armour.</summary>
	public static Component.IDamageable ArmourOf( GameObject target )
	{
		if ( !target.IsValid() ) return null;
		foreach ( var damageable in target.GetComponents<Component.IDamageable>() )
			if ( damageable.MaxArmour > 0 ) return damageable;
		return null;
	}

	/// <summary>Whether this is a player: it has the engine's player controller.</summary>
	public static bool IsPlayer( GameObject go ) => go.IsValid() && go.GetComponent<PlayerController>().IsValid();

	internal static bool IsCharacter( GameObject target ) => target.IsValid()
		&& (target.GetComponentInParent<PlayerController>().IsValid() || target.GetComponentInParent<BaseNpc>().IsValid());

	/// <summary>Where a victim is grabbed or aimed at: a player's middle, else the centre of its bounds.</summary>
	public static Vector3 CapturePoint( GameObject victim )
	{
		var player = victim.GetComponent<PlayerController>();
		return player.IsValid()
			? player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.5f
			: victim.GetBounds().Center;
	}

	/// <summary>
	/// The nearest point of the victim's body to <paramref name="from"/>: where a line to its centre line meets its
	/// hitboxes or colliders. Its bounds are a box around its widest pose and reach well past the body.
	/// </summary>
	public static Vector3 BodyPoint( GameObject self, GameObject victim, Vector3 from )
	{
		var box = victim.GetBounds();
		var axis = box.Center.WithZ( Math.Clamp( from.z, box.Mins.z, box.Maxs.z ) );
		var tr = self.Scene.Trace.Ray( from, axis ).UseHitboxes().IgnoreGameObjectHierarchy( self ).WithoutTags( "trigger" ).Run();
		if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject.Root == victim.Root )
			return tr.StartedSolid ? from : tr.HitPosition;

		// Nothing of it to trace against: the box is all there is
		return box.ClosestPoint( from );
	}

	/// <summary>
	/// Whether a creature whose body reaches <paramref name="reach"/> from <paramref name="center"/> touches the victim's
	/// body at <paramref name="point"/>: the hitboxes are that close, or something solid of the victim's, such as a
	/// player's capsule, is all that keeps it from getting closer.
	/// </summary>
	public static bool Touches( GameObject self, GameObject victim, Vector3 center, float reach, out Vector3 point )
	{
		point = BodyPoint( self, victim, center );
		if ( point.Distance( center ) <= reach )
			return true;

		var toward = (point - center).Normal;
		var tr = self.Scene.Trace.Sphere( reach, center, center + toward * 4 ).IgnoreGameObjectHierarchy( self ).WithoutTags( "trigger" ).Run();
		return tr.Hit && tr.GameObject.IsValid() && tr.GameObject.Root == victim.Root;
	}

	/// <summary>Throws a player or NPC, like Source's ApplyAbsVelocityImpulse. Host only.</summary>
	public static void Knockback( GameObject victim, Vector3 velocity )
	{
		if ( !victim.IsValid() )
			return;

		if ( IsPlayer( victim ) )
		{
			CreatureNpc.KnockbackPlayer( victim, velocity );
			return;
		}

		if ( victim.GetComponent<BaseNpc>() is { } npc && npc.IsValid() && npc.Health > 0 )
			npc.Launch( BaseNpc.GetVelocity( victim ) + velocity );
	}
}
