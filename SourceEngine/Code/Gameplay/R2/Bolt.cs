using System;

namespace Source1.R2;

/// <summary>
/// A Titanfall bolt (FireWeaponBolt): it flies at its speed, falls by its share of gravity, and grows its hit size over its
/// flight (bolt_hitsize_*) so it catches characters it passes close to. It hits for its gun's damage at the distance it flew.
/// It carries its script's projectile_trail_effect_0, the particle system the game attaches, facing along its flight; once it
/// hits, the trail stops emitting and fades out where it is. Without that system it draws a plain streak.
/// </summary>
[Title( "Titanfall Bolt" )]
[Category( "Titanfall 2" )]
public sealed class Bolt : Component
{
	/// <summary>Titanfall's sv_gravity.</summary>
	const float WorldGravity = 750;
	/// <summary>Bolts without a scripted lifetime fly until they hit or this passes.</summary>
	public const float MaxLifetime = 5;
	const float TrailLength = 160;
	/// <summary>The trail effect starts at the barrel and joins the bolt's path over this distance (projectile_adjust_to_gun_barrel).</summary>
	const float BarrelBlend = 400;

	[Property] public Firearm Weapon { get; set; }
	/// <summary>The shooter's own bolt, which deals the damage; every other peer flies a copy for its trail and impact.</summary>
	[Property] public bool Shooter { get; set; } = true;
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float GravityScale { get; set; }
	[Property] public float Lifetime { get; set; } = MaxLifetime;
	/// <summary>(seconds, size) points the hit size grows through.</summary>
	[Property] public Vector2[] HitSize { get; set; } = [];
	[Property] public Vector3 TrailStart { get; set; }
	[Property] public Color Color { get; set; } = Color.White;
	/// <summary>The particle system riding the bolt (projectile_trail_effect_0).</summary>
	[Property] public string Trail { get; set; }
	/// <summary>SetReducedEffects: the client creates no trail for the bolt (C_Projectile's trail is skipped).</summary>
	[Property] public bool ReducedEffects { get; set; }
	internal ProjectileDamageSnapshot DamageSnapshot { get; set; }

	float _age;
	float _travelled;
	float? _retainedDamage;
	Vector3? _pendingExit;

	bool IsThermite => (Weapon?.Setup.Data as WeaponScriptData)?.ClassName == "mp_titanweapon_meteor";
	LineRenderer _trail;
	GameObject _effect;
	Vector3 _barrel;

	protected override void OnStart()
	{
		if ( Velocity.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( Velocity );
		if ( ReducedEffects ) return;
		if ( MountedEffects.Prefab( Trail, "r2" ) is { } effect )
		{
			var delta = TrailStart.IsFinite ? TrailStart - WorldPosition : Vector3.Zero;
			_barrel = delta.LengthSquared <= 96f * 96f ? delta : Vector3.Zero;
			var localBarrel = WorldRotation.Inverse * _barrel;
			_effect = effect.Clone( new CloneConfig { Parent = GameObject, Transform = new Transform( localBarrel ), StartEnabled = false } );
			_effect.NetworkMode = NetworkMode.Never;
			_effect.WorldPosition = WorldPosition + _barrel;
			_effect.WorldRotation = WorldRotation;
			_effect.Enabled = true;
			return;
		}
		_trail = AddComponent<LineRenderer>();
		_trail.UseVectorPoints = true;
		_trail.VectorPoints = [TrailStart, WorldPosition];
		_trail.Color = Color;
		_trail.Width = 1.5f;
		_trail.Opaque = false;
		_trail.Additive = true;
		_trail.CastShadows = false;
		_trail.Lighting = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Weapon.IsValid() || _age > Lifetime || !float.IsFinite( Velocity.x + Velocity.y + Velocity.z ) )
		{
			// The thermite launcher's shell bursts in the air at the end of its life (MeteorAirburst).
			if ( Weapon.IsValid() && _age > Lifetime && IsThermite )
				Thermite.Burst( Weapon.GameObject.Root, WorldPosition, Velocity, false );
			GameObject.Destroy();
			return;
		}

		Velocity += Vector3.Down * WorldGravity * GravityScale * Time.Delta;
		var size = Size( _age );
		_age += Time.Delta;
		var remaining = Velocity.Length * Time.Delta;
		if ( remaining <= 0 ) return;
		var direction = Velocity.Normal;
		WorldRotation = Rotation.LookAt( direction );

		// One penetration at most. Crossing a surface consumes the same distance budget as free flight.
		while ( remaining > 0 )
		{
			if ( _pendingExit is { } exit )
			{
				var crossing = exit - WorldPosition;
				var travel = Math.Min( remaining, crossing.Length );
				_travelled += travel;
				if ( travel < crossing.Length )
				{
					WorldPosition += crossing.Normal * travel;
					return;
				}
				WorldPosition = exit;
				_pendingExit = null;
				remaining -= travel;
				continue;
			}

			var end = WorldPosition + direction * remaining;
			var hit = Weapon.TraceBolt( WorldPosition, end, size );
			if ( !hit.Hit )
			{
				_travelled += remaining;
				WorldPosition = end;
				return;
			}

			_travelled += hit.Distance;
			var surfaceExit = Vector3.Zero;
			var passes = !_retainedDamage.HasValue && Weapon.TryExitSurface( hit, direction, DamageSnapshot.Script, out surfaceExit );
			Weapon.BoltHit( hit, _travelled, Shooter, _retainedDamage ?? 1, DamageSnapshot );
			if ( !passes )
			{
				if ( IsThermite )
					Thermite.Burst( Weapon.GameObject.Root, hit.EndPosition + hit.Normal * 4, Velocity,
						hit.GameObject?.GetComponentInParent<Component.IDamageable>() is null );
				GameObject.Destroy();
				return;
			}

			_retainedDamage = DamageSnapshot.Script.PassThroughScale;
			_pendingExit = surfaceExit;
			WorldPosition = hit.EndPosition;
			remaining -= hit.Distance;
		}
	}

	protected override void OnUpdate()
	{
		if ( _effect.IsValid() )
			_effect.WorldPosition = WorldPosition + _barrel * MathF.Max( 0, 1 - _travelled / BarrelBlend );
		if ( !_trail.IsValid() ) return;
		var head = WorldPosition;
		var tail = _travelled < TrailLength ? TrailStart : head - Velocity.Normal * TrailLength;
		_trail.VectorPoints = [tail, head];
	}

	/// <summary>
	/// The trail is orphaned with the bolt and its streaks fade out where they are, but its particles that never die of age
	/// (Respawn's cores and lights, imported with an hour's life) only ride the bolt: the game's end cap takes them away when
	/// the trail stops, so they end with it here.
	/// </summary>
	protected override void OnDestroy()
	{
		if ( !_effect.IsValid() ) return;
		// The engine re-reads each particle's death from its effect's lifetime every step, so the lifetime is what ends them.
		foreach ( var effect in _effect.GetComponentsInChildren<ParticleEffect>( true ) )
			if ( effect.Lifetime.Evaluate( 0.5f, 0.5f ) > 600 )
				effect.Lifetime = 0.001f;
	}

	float Size( float age )
	{
		if ( HitSize.Length == 0 ) return 0;
		for ( var i = 1; i < HitSize.Length; i++ )
			if ( age < HitSize[i].x )
				return MathX.Lerp( HitSize[i - 1].y, HitSize[i].y, (age - HitSize[i - 1].x) / Math.Max( HitSize[i].x - HitSize[i - 1].x, 0.0001f ) );
		return HitSize[^1].y;
	}
}
