using Sandbox;
using Sandbox.Npcs;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	// INpcDrivable lives in the current game's assembly. Resolve it at hit time so
	// reloads and mounting into games without Sandbox do not leave stale types.
	static GameObject VehicleRoot( GameObject hit )
	{
		if ( !hit.IsValid() || hit.GetComponentInParent<PlayerController>().IsValid() ) return null;
		var type = Game.TypeLibrary.GetType( "INpcDrivable" )?.TargetType;
		for ( var obj = hit; obj.IsValid(); obj = obj.Parent )
		{
			if ( obj.Tags.Has( "vehicle", includeAncestors: false ) || type != null && obj.Components.Get( type, FindMode.Enabled | FindMode.InSelf ).IsValid() )
				return obj;
			// A passenger parented to a seat is still an NPC, not the chassis.
			if ( obj.GetComponent<BaseNpc>().IsValid() ) return null;
		}
		return null;
	}

	// foreign_damage.lua TryNativeVehicleDamage. Drivers, health, breakage and
	// immunities belong to the vehicle. Never retry a rejected vehicle hit.
	void VehicleHit( GameObject root, GameObject part, GameObject source, GameObject weapon,
		Vector3 point, int roll, bool light, bool projectile )
	{
		int amount = Equipment.VehicleDamage( roll, light );
		if ( amount <= 0 || !root.IsValid() || !source.IsValid() ) return;
		var info = new DamageInfo( amount, source, weapon ) { Position = point };
		if ( projectile ) BlastTags( ref info );
		else info.Tags.Add( "bullet" );
		// Prefer a damageable struck part. Stop at the vehicle, even on an attached contraption.
		for ( var obj = part; obj.IsValid(); obj = obj.Parent )
		{
			if ( obj.GetComponent<IDamageable>() is { } receiver )
			{
				SubmitWorldHit( receiver, info );
				return;
			}
			if ( obj == root ) return;
		}
	}

	bool VehicleBullet( WolfEnemy npc, GameObject target, Vector3 end, int damage )
	{
		var start = npc.WorldPosition + Vector3.Up * (ClassicMap.Height / 2);
		var ray = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "wolfdecor" ).Run();
		var part = ray.Hit ? ray.GameObject : target;
		var vehicle = VehicleRoot( part );
		// Classic actors resolve bullets without a BaseCombatWeapon. An optional
		// mounted listener receives the same event even on misses and vehicle hits.
		Game.TypeLibrary.GetType( "BlakeStone.BlakeWorld" )?.GetStaticMethod( "HearActorShot" )
			?.Invoke( null, new object[] { npc.GameObject } );
		Gunfire( npc.WorldPosition, vehicle.IsValid() && ray.Hit ? ray.EndPosition : end, (int)npc.Actor.Type );
		if ( !vehicle.IsValid() ) return false;
		VehicleHit( vehicle, part, npc.GameObject, npc.GameObject, ray.Hit ? ray.EndPosition : end, damage, !npc.Actor.Boss, false );
		return true;
	}
}
