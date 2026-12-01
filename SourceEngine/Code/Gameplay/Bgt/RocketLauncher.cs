using System;
using Sandbox.Npcs;

namespace Source1.Bgt;

public sealed class RocketLauncher : ProjectileWeapon
{
	const float LockTime = 1.75f;
	GameObject _candidate;
	TimeSince _tracking;
	TimeUntil _scan, _beep;
	bool _holding;
	SoundHandle _lockedSound;

	bool Locked => _holding && _candidate.IsValid() && _tracking >= LockTime;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;

	public override void PrimaryAttack()
	{
		if ( !HasOwner ) { base.PrimaryAttack(); return; }
		if ( _holding ) return;
		_holding = true;
		_tracking = 0;
		_beep = 0;
		Sounds.PlayWeaponSound( this, _candidate.IsValid() ? "melee_hit" : "melee_miss" );
	}

	protected override void Think()
	{
		base.Think();
		if ( !HasOwner ) return;
		if ( _scan <= 0 )
		{
			_scan = 0.08f;
			var next = FindTarget();
			if ( next != _candidate )
			{
				StopTone();
				_candidate = next;
				_tracking = 0;
				if ( next.IsValid() ) Sounds.PlayWeaponSound( this, "special1" );
			}
		}
		if ( !_holding ) return;
		if ( !Input.Down( "attack1" ) )
		{
			if ( Locked ) FireProjectile( _candidate );
			_holding = false;
			StopTone();
			return;
		}
		if ( !_candidate.IsValid() ) return;
		if ( Locked )
		{
			if ( !_lockedSound.IsValid() && Sounds.WeaponSound( this, "special3" ) is { } sound )
				_lockedSound = Sounds.PlayWeaponSound( this, sound );
		}
		else if ( _beep <= 0 )
		{
			_beep = 0.35f;
			Sounds.PlayWeaponSound( this, "special2" );
		}
	}

	GameObject FindTarget()
	{
		var aim = AimRay;
		GameObject best = null;
		float score = float.MinValue;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Consider( player.GameObject );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() ) Consider( npc.GameObject );
		return best;

		void Consider( GameObject target )
		{
			if ( target == Owner.GameObject ) return;
			var delta = TargetPoint( target ) - aim.Position;
			float rank = delta.Normal.Dot( aim.Forward ) - delta.Length / 500f;
			if ( rank <= score || !CanTrack( target, aim ) ) return;
			best = target;
			score = rank;
		}
	}

	internal static Vector3 TargetPoint( GameObject target ) => target.GetBounds().Center;

	internal bool CanTrack( GameObject target, Ray aim )
	{
		if ( !target.IsValid() || target == Owner?.GameObject || Npcs.HealthOf( target ) is not { Health: > 0 } ) return false;
		if ( !target.GetComponent<PlayerController>().IsValid() && !target.GetComponent<BaseNpc>().IsValid() ) return false;
		var point = TargetPoint( target );
		if ( (point - aim.Position).Normal.Dot( aim.Forward ) < MathF.Cos( 21f.DegreeToRadian() ) ) return false;
		var tr = Scene.Trace.Ray( aim.Position, point ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger" ).Run();
		return !tr.Hit || tr.GameObject.Root == target.Root;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		Mount.DrawCrosshair( this, painter, center );
		if ( !_candidate.IsValid() || !Scene.Camera.IsValid() ) return;
		var position = Scene.Camera.PointToScreenPixels( TargetPoint( _candidate ), out var behind );
		if ( !behind ) Mount.DrawCrosshair( this, painter, position, Locked ? "locked_on" : _holding ? "locking_on" : "lock_on_possible" );
	}

	void StopTone()
	{
		_lockedSound?.Stop();
		_lockedSound = null;
	}

	protected override void OnDisabled()
	{
		StopTone();
		_candidate = null;
		_holding = false;
		base.OnDisabled();
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		(eye, forward * 500);
}

[WeaponProjectile( Projectile.Kinds.BgtRocket, Model = "models/weapons/w_models/w_rocket.mdl" )]
public sealed class Rocket : Projectile
{
	internal GameObject Target { get; set; }

	public Rocket() => TrailParticle = "rocketlauncher_trail";

	protected override void Steer()
	{
		if ( !Target.IsValid() ) return;
		var direction = (RocketLauncher.TargetPoint( Target ) - WorldPosition).Normal;
		if ( Velocity.Dot( direction ) <= 0 ) { Target = null; return; }
		Velocity = Vector3.Lerp( Velocity.Normal, direction, 0.075f ).Normal * Velocity.Length;
	}

	protected override void Hit( SceneTraceResult tr )
	{
		if ( tr.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}

		Explode( particle: "standard_explosion", rotation: Rotation.LookAt( tr.Normal ), sound: "Weapon_Rocket.Explode" );
	}
}
