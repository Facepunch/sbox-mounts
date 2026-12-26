using System;
using System.Collections.Generic;

namespace Descent;

// Other mounts are optional packages. Resolve their actual components through the
// engine type library without adding assembly dependencies or editing their prefabs.
public sealed partial class RobotSceneState
{
	internal readonly record struct Flight( GameObject Object, GameObject Shooter, Vector3 Velocity );
	internal readonly List<Flight> Projectiles = new();
	HashSet<Guid> _seen = new();
	HashSet<Guid> _active = new();
	WeakReference<TypeDescription> _impactGrenade;

	// Registered by the component, not a tick snapshot. A projectile can
	// spawn, move, or disappear between two robots' dodge checks.
	internal readonly List<DescentShot> Shots = [];

	internal bool FindProjectile( GameObject weapon, out GameObject shooter )
	{
		shooter = null;
		if ( !weapon.IsValid() ) return false;
		foreach ( var shot in Projectiles )
		{
			if ( shot.Object != weapon ) continue;
			shooter = shot.Shooter;
			return true;
		}
		if ( weapon.Tags.Has( "projectile" ) ) return true;
		// Source Projectile.DamageVictim and Quake Nail send the launcher
		// instead of the flying object. A bolt can carry only the nevergib tag.
		if ( weapon.GetComponent<BaseCombatWeapon>() is { } launcher )
		{
			var type = Game.TypeLibrary.GetType( launcher.GetType() );
			return type?.FullName is "Source1.ProjectileWeapon" or "Quake.Nailgun";
		}
		return false;
	}

	void SampleProjectiles()
	{
		Projectiles.Clear();
		_active.Clear();
		if ( !Scene.GetAllComponents<DescentRobot>().Any( r => !r.IsProxy && !r.Dead ) )
		{
			_seen.Clear();
			_candidates = [];
			_impactGrenade = null;
			if ( _actors.Count > 0 && !Scene.GetAllComponents<DescentRobot>().Any() && !Scene.GetAllComponents<DescentCloak>().Any( c => DescentCloak.IsCloaked( c.GameObject ) ) )
			{
				_actorSlots.Clear();
				_actors.Clear();
				_lastRoster = float.NegativeInfinity;
			}
			return;
		}

		// Short-name lookup also matches Source1.JabroniBrawl.ImpactGrenade.
		// GetTypeByIdent enumerates the library on this engine build. Keep a
		// weak reference to the exact live description, never a package owner.
		if ( _impactGrenade == null || !_impactGrenade.TryGetTarget( out var impact ) ||
			!impact.IsValid || impact.FullName != "ImpactGrenade" )
		{
			impact = Game.TypeLibrary.GetTypes<Component>().FirstOrDefault( x => x.FullName == "ImpactGrenade" );
			if ( impact != null ) _impactGrenade = new( impact );
		}
		Read( impact, "Attacker", "Velocity" );
		Read( Game.TypeLibrary.GetType( "ProjectileEntity" ), "Instigator", null );
		Read( Game.TypeLibrary.GetType( "TimedExplosive" ), "Attacker", null );
		Read( Game.TypeLibrary.GetType( "Source1.Projectile" ), "Attacker", "Velocity" );
		Read( Game.TypeLibrary.GetType( "GoldSrc.HalfLife.NpcProjectile" ), "Shooter", "Velocity" );
		Read( Game.TypeLibrary.GetType( "GoldSrc.HalfLife.TimedGrenade" ), "Thrower", null );
		Read( Game.TypeLibrary.GetType( "Doom.Projectile" ), "source", "Velocity" );
		Read( Game.TypeLibrary.GetType( "NS2.GorgeProjectile" ), "owner", "velocity" );
		Read( Game.TypeLibrary.GetType( "Quake.LauncherProjectile" ), "Attacker", "Speed" );
		Read( Game.TypeLibrary.GetType( "Quake.Nail" ), "source", "speed" );
		Read( Game.TypeLibrary.GetType( "Quake.HomingSpike" ), "owner", "velocity" );
		Read( Game.TypeLibrary.GetType( "Quake.FleshImpact" ), "Thrower", "Velocity" );
		Read( Game.TypeLibrary.GetType( "Quake.Mods.Rogue.LavaBall" ), "Owner", "Velocity" );
		Read( Game.TypeLibrary.GetType( "Quake.Mods.Rogue.WrathBall" ), "owner", "velocity" );
		Read( Game.TypeLibrary.GetType( "Source1.Hl2.NpcGrenade" ), "Attacker", null );
		Read( Game.TypeLibrary.GetType( "Source1.R2.Bolt" ), "Weapon", "Velocity" );
		Read( Game.TypeLibrary.GetType( "Source1.R2.KitMissile" ), "Owner", "Speed" );
		Read( Game.TypeLibrary.GetType( "Source1.R2.SalvoRocket" ), "Owner", null, 2200 );
		Read( Game.TypeLibrary.GetType( "Quake.Mods.Hipnotic.LaserBolt" ), "shooter", null, 1000 );
		Read( Game.TypeLibrary.GetType( "Quake.Mods.Mg3.PlasmaLob" ), "Boss", "Velocity" );
		Read( Game.TypeLibrary.GetType( "Quake.Mods.Mg3.SlimeSpike" ), null, "Velocity" );
		Read( Game.TypeLibrary.GetType( "UnrealEngine2.Postal2.Weapons.Rocket" ), "Attacker", null );
		Read( Game.TypeLibrary.GetType( "UnrealEngine2.Postal2.Weapons.Grenade" ), "Thrower", null );
		Read( Game.TypeLibrary.GetType( "UnrealEngine2.Postal2.Weapons.CatProjectile" ), "owner", "velocity" );
		Read( Game.TypeLibrary.GetType( "UnrealEngine2.Postal2.Weapons.FlameProjectile" ), "attacker", "velocity" );
		Read( Game.TypeLibrary.GetType( "UnrealEngine2.Postal2.Weapons.VomitProjectile" ), "attacker", "velocity" );
		foreach ( var go in Scene.FindAllWithTag( "projectile" ) )
			if ( !_active.Contains( go.Id ) && go.GetComponent<Rigidbody>() is { } body )
				Projectiles.Add( new( go, null, body.Velocity ) );
		(_seen, _active) = (_active, _seen);
	}

	void Read( TypeDescription type, string owner, string motion, float speedAlongForward = 0 )
	{
		if ( type == null || !type.IsValid ) return;
		foreach ( var component in Scene.GetAllComponents( type.TargetType ) )
		{
			if ( !component.IsValid() || !component.Active || component.IsProxy ) continue;
			var go = component.GameObject;
			if ( type.FullName == "ImpactGrenade" && type.GetValue( component, "Detonated" ) is true ) continue;
			if ( type.FullName == "Doom.Projectile" && type.GetValue( component, "Impacted" ) is true ) continue;
			if ( type.FullName == "Quake.Mods.Mg3.PlasmaLob" && type.GetValue( component, "landed" ) is true ) continue;
			if ( !_active.Add( go.Id ) ) continue;
			var shooter = owner == null ? null : type.GetValue( component, owner ) switch
			{
				GameObject actor => actor,
				Component source when source.IsValid() => source.GameObject,
				_ => null
			};
			if ( owner == "Weapon" && shooter.IsValid() ) shooter = shooter.Root;
			if ( !_seen.Contains( go.Id ) && shooter.IsValid() ) Gunfire( shooter, go.WorldPosition );
			var body = go.GetComponent<Rigidbody>();
			var velocity = body.IsValid() && body.MotionEnabled ? body.Velocity :
				motion == null ? go.WorldRotation.Forward * speedAlongForward : type.GetValue( component, motion ) switch
				{
					Vector3 vector => vector,
					float speed => go.WorldRotation.Forward * speed,
					_ => Vector3.Zero
				};
			Projectiles.Add( new( go, shooter, velocity ) );
		}
	}
}
