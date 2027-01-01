using System;
using Sandbox;
using Sandbox.Movement;

namespace Prey.Maps;

/// <summary>How a player gets about where the station has no gravity: they float the way they look, Jump and Duck take them up and down, and its lifts carry them.</summary>
[Title( "Talos I Zero Gravity" ), Category( "Prey" ), Icon( "flutter_dash" ), Hide]
public sealed class StationFloat : MoveMode, BaseCombatWeapon.IEvents
{
	/// <summary>
	/// What somebody shoots at is told to the host, who has gloo and things of the station's as well, but not the same ones. So those that they
	/// have hit are hit right here if they aren't the host. Where the things go from there is up to who has hit them.
	/// </summary>
	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( IsProxy || name != WeaponEvents.Attack || !weapon.IsValid() || Controller is not { } player || weapon.Holder != player )
			return;
		var eyes = player.EyeTransform;
		bool swung = weapon.GetType().Name.Contains( "Melee" ) || weapon.GetType().Name.Contains( "Wrench" ) || weapon.GetType().Name.Contains( "Crowbar" );
		var hit = Scene.Trace.Ray( eyes.Position, eyes.Position + player.EyeAngles.Forward * (swung ? 95 : 5000) ).IgnoreGameObjectHierarchy( GameObject.Root ).Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() )
			return;
		if ( hit.GameObject.Tags.Has( StationProps.Tag ) )
			StationWorld.Strike( Scene, hit.GameObject );
		if ( Networking.IsHost )
			return;
		if ( hit.GameObject.GetComponent<StationGloo>() is Component.IDamageable gloo )
			gloo.OnDamage( new DamageInfo( MathF.Max( weapon.Ballistics.Damage, 4 ), GameObject, weapon.GameObject ) { Position = hit.HitPosition } );
		else if ( hit.GameObject.Tags.Has( StationProps.Tag ) && hit.Body.IsValid() )
			hit.Body.ApplyImpulseAt( hit.HitPosition, player.EyeAngles.Forward * weapon.Ballistics.Force );
	}

	/// <summary>How fast a lift goes.</summary>
	const float LiftSpeed = 190;

	Vector3 carry;
	bool lift;

	public override bool AllowGrounding => false;
	public override bool AllowFalling => false;

	public override int Score( PlayerController controller ) => StationWorld.Floats( Scene, controller.WorldPosition + Vector3.Up * 30, out carry, out lift ) ? 50 : -1000;

	public override void UpdateRigidBody( Rigidbody body )
	{
		body.Gravity = false;
		body.LinearDamping = lift ? 4f : 1.6f;
		body.AngularDamping = 1f;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var wish = eyes * input;
		if ( Input.Down( "Jump" ) )
			wish += Vector3.Up;
		if ( Input.Down( "Duck" ) )
			wish += Vector3.Down;
		return base.UpdateMove( Rotation.Identity, wish );
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		var wish = Controller.WishVelocity + carry * LiftSpeed;
		if ( wish.IsNearZeroLength )
			return;
		body.Velocity = body.Velocity.AddClamped( wish * (lift ? 0.25f : 0.08f), wish.Length );
	}
}
