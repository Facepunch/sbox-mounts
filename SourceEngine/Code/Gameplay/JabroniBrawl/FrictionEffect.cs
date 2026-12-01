using System;
using Sandbox.Movement;

namespace Source1.JabroniBrawl;

public sealed class FrictionEffect : Component, IScenePhysicsEvents, Component.ICollisionListener
{
	const float Duration = 2.5f;
	const float DamageInterval = 0.5f;
	const float DirectDamage = 5;
	const float Friction = -20;
	const float SlapThreshold = 50;
	const float SlapSpeed = 500;

	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	[Sync( SyncFlags.FromHost )] bool SelfEffect { get; set; }
	GameObject _attacker;
	BaseCombatWeapon _weapon;
	TimeUntil _nextDamage;
	PlayerController _player;
	MoveModeWalk _walk;
	float _oldFriction;
	GameObject _effect;
	bool _presented;
	bool _redEffect;
	bool _direct;

	internal static void Apply( PlayerController player, GameObject attacker, BaseCombatWeapon weapon, bool direct, bool self )
	{
		if ( !Networking.IsHost || !player.IsValid() || Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) return;
		var effect = player.GameObject.Children.Select( child => child.GetComponent<FrictionEffect>() ).FirstOrDefault( value => value.IsValid() );
		if ( effect.IsValid() )
		{
			effect.Refresh( attacker, weapon, direct, self );
			effect.PlayHit();
			return;
		}

		var go = new GameObject( player.GameObject, false, "Friction grenade effect" );
		effect = go.AddComponent<FrictionEffect>();
		effect.Refresh( attacker, weapon, direct, self );
		go.Enabled = true;
		go.NetworkSpawn();
		effect.PlayHit();
	}

	void Refresh( GameObject attacker, BaseCombatWeapon weapon, bool direct, bool self )
	{
		_attacker = attacker;
		_weapon = weapon;
		_direct = direct;
		_nextDamage = DamageInterval;
		SelfEffect = self;
		Ends = Duration;
	}

	protected override void OnStart() => _player = GameObject.Parent?.GetComponent<PlayerController>();

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer && Ends > 0 && (!_presented || _redEffect != SelfEffect) )
		{
			_effect?.Destroy();
			_presented = true;
			_redEffect = SelfEffect;
			_effect = MountedEffects.Attach( SelfEffect ? "jb_weapon_fricnade_player_red" : "jb_weapon_fricnade_player",
				GameObject, Mount.GameId, new Transform( Vector3.Up * 36 ) );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !_player.IsValid() || Ends <= 0 )
		{
			RestoreFriction();
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}

		if ( !_player.IsProxy && _player.Mode is MoveModeWalk walk && walk.IsValid() && walk != _walk )
		{
			RestoreFriction();
			_walk = walk;
			_oldFriction = walk.Friction;
			walk.Friction = 0;
		}
		else if ( _player.IsProxy || _player.Mode is not MoveModeWalk ) RestoreFriction();

		if ( Networking.IsHost && _direct && _nextDamage <= 0 )
		{
			_nextDamage = DamageInterval;
			Damage( Npcs.HealthOf( _player.GameObject ), DirectDamage, _player.WorldPosition, "shock" );
		}
	}

	void IScenePhysicsEvents.PrePhysicsStep()
	{
		if ( Ends > 0 && _walk.IsValid() && _player.FeetCollider.IsValid() )
			_player.FeetCollider.Friction = 0;
	}

	void IScenePhysicsEvents.PostPhysicsStep()
	{
		if ( Ends <= 0 || !_walk.IsValid() || !_player.Body.IsValid() || !_player.Body.MotionEnabled ) return;

		var body = _player.Body;
		var relative = body.Velocity - _player.GroundVelocity;
		if ( relative.LengthSquared < SlapThreshold * SlapThreshold )
		{
			body.Velocity += new Vector3( Game.Random.Float( -SlapSpeed, SlapSpeed ),
				Game.Random.Float( -SlapSpeed, SlapSpeed ), Game.Random.Float( -SlapSpeed, SlapSpeed ) );
			return;
		}

		if ( !_player.IsOnGround ) return;
		var tangent = relative - _player.GroundNormal * relative.Dot( _player.GroundNormal );
		if ( tangent.Length < 1 ) return;
		var surfaceFriction = (_player.GroundFriction * 1.25f).Clamp( 0, 1 );
		var boost = MathF.Max( tangent.Length, _walk.StopSpeed ) * (-Friction * surfaceFriction * Time.Delta);
		body.Velocity += (tangent + tangent.Normal * boost).Clamp( -_walk.MaxVelocity, _walk.MaxVelocity ) - tangent;
	}

	void Component.ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || Ends <= 0 || !_player.IsValid() || !_player.Body.IsValid() ) return;
		var other = collision.Other.GameObject;
		if ( other?.GetComponentInParent<PlayerController>() is not { IsValid: true } victim || victim == _player ) return;

		// Use Sandbox's body-impact scale for the Source player-to-player collision.
		var body = _player.Body;
		var minimum = body.MinImpactDamageSpeed > 0 ? body.MinImpactDamageSpeed : SlapSpeed;
		var speed = MathF.Abs( collision.Contact.NormalSpeed );
		if ( speed <= minimum || body.EnableImpactDamage && !_player.IsProxy ) return;
		var amount = body.ImpactDamage > 0 ? body.ImpactDamage : body.PhysicsBody.Mass / 10;
		Damage( Npcs.HealthOf( victim.GameObject ), amount * speed / minimum, collision.Contact.Point, "impact" );
	}

	void Damage( Component.IDamageable target, float amount, Vector3 point, string tag )
	{
		if ( target is null ) return;
		var attacker = _attacker.IsValid() ? _attacker : GameObject;
		var weapon = _weapon.IsValid() ? _weapon.GameObject : GameObject;
		var damage = new DamageInfo( amount, attacker, weapon ) { Origin = WorldPosition, Position = point };
		damage.Tags.Add( tag );
		target.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayHit()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "JB.Projectile.Grenade_Friction.Hit", Mount.GameId ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}

	void RestoreFriction()
	{
		if ( _walk.IsValid() && _walk.Friction == 0 ) _walk.Friction = _oldFriction;
		_walk = null;
	}

	protected override void OnDestroy() => RestoreFriction();
}
