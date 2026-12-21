using Sandbox;
using Sandbox.Npcs;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownScythe : ThrownMeleeWeapon
{
	List<GameObject> pierced;

	protected override SceneTrace FilterTrace( SceneTrace trace )
	{
		if ( pierced is not null )
			foreach ( var pawn in pierced )
				if ( pawn.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( pawn );
		return trace;
	}

	protected override bool IgnoreThrower => true;
	protected override float FlightPitch => 1;
	protected override Rotation WakeRotation => WorldRotation;
	protected override void Orient() => WorldRotation = Rotation.FromYaw( roll ) * Rotation.LookAt( -velocity );

	protected override void OnImpact( SceneTraceResult hit, bool blocked, Vector3 normal )
	{
		var pawn = hit.GameObject.GetComponentInParent<BaseNpc>()?.GameObject ?? hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
		bool actor = !blocked && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		bool flesh = !blocked && pawn.IsValid() && !Networking.IsActive;
		PlayImpact( hit.HitPosition, normal, !actor || (pawn.IsValid() && !flesh), !actor || flesh, flesh ? bodySound : wallSound, Game.Random.Float( 0.96f, 1.04f ) );
		if ( actor ) BaseCombatWeapon.ShootBullet( hit, damage, momentum, shooter, GameObject, ["melee", "slash", "sever", "scythe", "flying_scythe"], hitboxTags: false );
		if ( !blocked && pawn.IsValid() )
		{
			AddBlood( hit );
			(pierced ??= []).Add( pawn );
			// A pawn hit exhausts the flight counter. Gravity starts on the next flight tick.
			if ( falling > flightInterval ) falling = (float)falling % flightInterval;
			return;
		}
		if ( actor ) velocity = -velocity * 0.5f + Vector3.Up * Game.Random.Float( 0, 100 ) * Units.InchesPerUnit;
		Drop( velocity * 0.5f + Vector3.Up * Game.Random.Float( 0, 800 ) * Units.InchesPerUnit );
	}
}
