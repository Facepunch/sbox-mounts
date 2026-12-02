using System;
using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Plague Turret" )]
public sealed class PlagueTurret : StudioMonster
{
	ParticleEffect _gas;
	float? _sprayYaw;

	internal override Vector3 AttackOrigin => WorldPosition + Vector3.Up * 30;

	static bool IsHuman( GameObject target ) => ClassOf( target ) is MonsterClass.Player or MonsterClass.HumanPassive or MonsterClass.HumanMilitary or MonsterClass.PlayerAlly;

	protected override Relationship GetFallbackRelationship( GameObject other ) => new( IsHuman( other ) ? Disposition.Hostile : Disposition.Neutral );

	internal override bool InAttackRange( GameObject target, Vector3 aim ) => IsHuman( target ) && base.InAttackRange( target, aim );

	internal override void FireBullet( GameObject target, Vector3 origin, Vector3 end )
	{
		var yaw = _sprayYaw ?? WorldRotation.Yaw();
		yaw += Angles.NormalizeAngle( Rotation.LookAt( end - origin ).Yaw() - yaw ).Clamp( -6.5f, 6.5f );
		_sprayYaw = yaw;
		var direction = Rotation.FromYaw( yaw ).Forward;
		Spray( origin + direction * 40, direction );
		EmitSound( "zs_angra/agracocoon_damage.wav", WorldPosition );
		// The spray travels horizontally and damages the first object along its path.
		var hit = Scene.Trace.Ray( origin, origin + direction * Definition.Range ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().Run();
		if ( hit.GameObject?.GetComponentInParent<IDamageable>() is not { } victim ) return;
		var amount = (int)(Definition.Damage * MathF.Pow( 0.88f, origin.Distance( hit.EndPosition ) / 500 ));
		var damage = new DamageInfo { Damage = amount, Attacker = GameObject, Weapon = GameObject, Origin = origin, Position = hit.EndPosition, Hitbox = hit.Hitbox };
		damage.Tags.Add( "bullet" );
		damage.Tags.Add( "nevergib" );
		victim.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Spray( Vector3 position, Vector3 direction )
	{
		if ( !_gas.IsValid() )
		{
			if ( Sandbox.Mounting.Directory.Get( "csnz" ) is not NexonMount mount || mount.GetIndexedSprite( "flame_puff01" ) is not { } sprite ) return;
			var go = new GameObject( GameObject, false, "Plague turret gas" ) { NetworkMode = NetworkMode.Never };
			var animation = sprite.Animations[0];
			_gas = go.AddComponent<ParticleEffect>();
			_gas.Lifetime = animation.Frames.Count / 10f;
			_gas.ApplyShape = true;
			_gas.InitialScale = animation.Frames[0].Texture.Width * 0.5f;
			_gas.Scale = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, CurveA = new Curve( new Curve.Frame( 0, 0.15f ), new Curve.Frame( 1, 2 ) { Mode = Curve.HandleMode.Linear } ) };
			_gas.ApplyColor = true;
			_gas.Tint = new Color32( 10, 255, 10, 255 );
			_gas.ApplyAlpha = true;
			_gas.Alpha = 150f / 255;
			_gas.Collision = true;
			var renderer = go.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = sprite;
			renderer.Additive = true;
			go.Enabled = true;
		}
		if ( _gas.Emit( position, 0 ) is { } particle )
			particle.Velocity = direction * Game.Random.Int( 400, 405 );
	}

	internal override StudioSequence HitReaction( DamageInfo hit ) => Find( "idle" );

	// Each pulse starts the fire sequence again. A hit resets it to idle without extending the cooldown.
	internal override float[] StrikeTimes( StudioSequence attack ) => [0];
	internal override float ActionDuration( StudioSequence sequence ) => sequence.Name switch
	{
		"fire" => Data.AttackInterval, "idle" => 0, _ => base.ActionDuration( sequence )
	};
}
