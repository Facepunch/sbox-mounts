using System;

namespace Descent;

public sealed partial class DescentRobot
{
	PigFile.Weapon WeaponProfile => GameMount.Current.Pig.Weapons[Info.WeaponType];
	GameObject _contact;
	float _damageAt;

	bool FireProjectile( GameObject target, Vector3 muzzle )
	{
		var w = WeaponProfile;
		var velocity = ProjectileVelocity( muzzle );
		var pos = muzzle;
		if ( w.Render == 2 )
		{
			var end = muzzle + velocity.Normal * GameMount.Current.Pig.Models[w.Model].Radius * MovementScale;
			var ray = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers().Run();
			if ( !ray.Hit && !ray.StartedSolid ) pos = end;
		}
		var extent = new Vector3( DescentShot.Radius( w ) );
		var hit = Scene.Trace.Box( new BBox( -extent, extent ), pos, pos ).IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers().Run();
		if ( hit.StartedSolid )
		{
			var normal = hit.Normal.LengthSquared < 0.001f ? WorldPosition - pos : hit.Normal;
			if ( normal.LengthSquared > 0.001f )
			{
				_muzzleRecoveryDirection = normal.Normal;
				_muzzleRecoveryUntil = Time.Now + 0.5f;
			}
			return false;
		}
		DescentShot.Launch( this, Info.WeaponType, pos, velocity, target );
		if ( IsBoss ) _teleport = (_teleport ?? Time.Now) - 4;
		DescentEffects.PlayClip( w.Flash, muzzle, w.FlashSize * MovementScale, 0, this, _nextGunIndex, 3 );
		DescentEffects.PlayGameSound( w.FireSound, muzzle );
		return true;
	}

	void DropMine()
	{
		var w = GameMount.Current.Pig.Weapons[16];
		float inherited = QuickMagnitude( Velocity ) * (Velocity.Dot( Forward ) < 0 ? -1 : 1);
		DescentShot.Launch( this, 16, WorldPosition - Forward * MovementScale,
			-Forward * (w.Speed[Difficulty] * MovementScale + inherited), null );
		_mineAt = Time.Now + 5;
		RecordAwarenessEvent( 1, WorldPosition, Enemy );
	}

	bool CanContact( GameObject target )
	{
		if ( !ValidTarget( target ) ) return false;
		target = Body( target );
		var bounds = target.GetBounds();
		if ( QuickMagnitude( bounds.Center - WorldPosition ) >= VisualRadius + bounds.Size.Length / 2 + 2 * MovementScale ) return false;
		var tr = Scene.Trace.Ray( WorldPosition, bounds.Center ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( target ).WithoutTriggers().Run();
		return !tr.Hit && !tr.StartedSolid;
	}

	// shared.lua OnMeleeAttackExecute and AI.C do_ai_robot_hit_attack.
	void TryContact()
	{
		if ( Info.AttackType != 1 ) return;
		if ( _contact.IsValid() && Time.Now >= _damageAt )
		{
			var target = _contact;
			_contact = null;
			if ( CanContact( target ) && !DescentCloak.IsCloaked( target ) )
			{
				var body = Body( target );
				var point = body.GetBounds().ClosestPoint( Center );
				if ( target.GetComponent<PlayerController>() is not null ) PlayClip( 1, point, 50 );
				var damage = new DamageInfo( Difficulty + 1, GameObject, GameObject ) { Position = point, Origin = Center };
				damage.Tags.Add( "melee" );
				body.GetComponentInParent<IDamageable>()?.OnDamage( damage );
			}
		}
		if ( Time.Now < _nextFire || _animationReaction == "flinch" || !CanContact( Enemy ) ) return;
		_contact = Enemy;
		_damageAt = Time.Now + 0.01f;
		AdvanceFireDeadline();
		_contactAt = _nextFire;
		_aiGoal = 6;
		_animationReaction = "recoil";
		DescentEffects.PlayGameSound( Info.ClawSound, Center );
	}

	internal sealed record ImpactData( Vector3 Position, GameObject Target, Vector3 Velocity );
	internal readonly record struct DamageContext( PigFile.Weapon Weapon, ImpactData Impact, bool Blast,
		Vector3 InflictorPosition, float? RadiusDamageRadius, int? Difficulty, bool AttackerIsPlayer,
		float DirectDamage, bool Bullet, Vector3 Force, GameObject Attacker, Vector3 AttackerShootPosition );

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		if ( hit.AcceptedDamage <= 0 || GameMount.Current is null ) return;
		var info = hit.DamageInfo;
		if ( info.Tags.Has( "descent_generator" ) ) return;
		var attacker = info.Attacker;
		var shot = info.Weapon.IsValid() ? info.Weapon.GetComponent<DescentShot>() : null;
		bool projectile = Shared.FindProjectile( info.Weapon, out var shooter );
		if ( !IsLiveTarget( attacker ) && shooter.IsValid() ) attacker = shooter;
		projectile = (projectile && info.Weapon != attacker) || info.Tags.Has( "projectile" );
		bool bullet = info.Tags.Has( "bullet" ) || info.Tags.Has( "buckshot" );
		bool blast = info.Tags.Has( "explosion" );
		// Sandbox RadiusDamage.Position is the nearest point on the victim,
		// whereas the Lua blast contact test uses the explosion center.
		var point = blast ? info.Origin : info.Position;
		bool direct = blast ? GameObject.GetBounds().ClosestPoint( point ).Distance( point ) <= 8
			: bullet || info.Tags.Has( "energy" ) || info.Tags.Has( "plasma" ) || info.Tags.Has( "shock" )
			|| info.Tags.Has( "dissolve" ) || (projectile
				&& !info.Tags.Has( "crush" ) && !info.Tags.Has( "fall" ) && !info.Tags.Has( "melee" )
				&& !info.Tags.Has( "club" ) && !info.Tags.Has( "slash" ));
		if ( shot is null && direct && IsLiveTarget( attacker ) )
			RegisterDirectWeaponHit( attacker, bullet && !blast && !projectile, point );
		RefreshCloakBelief( attacker, true );
		var impact = shot is null ? null : new ImpactData( info.Position, shot.DirectTarget, shot.Speed );
		WeaponImpact( new( shot?.Profile, impact, blast, point, null, shot?.Difficulty,
			attacker.IsValid() && attacker.GetComponent<PlayerController>() is not null, blast ? 0 : info.Damage,
			bullet, info.Impulse ?? Vector3.Zero, attacker, info.Origin ) );
	}
}
