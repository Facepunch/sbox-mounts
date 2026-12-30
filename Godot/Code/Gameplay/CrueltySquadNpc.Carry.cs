using System;

namespace CrueltySquad;

/// <summary>
/// Picking one up with Sandbox's physics gun (either way it grabs) and throwing it. The game has nothing like it. An NPC
/// walks on a CharacterController, with a rigidbody that stays off; while it's held, and until it lands, that rigidbody
/// moves it instead, kept upright. It then goes on as it was: turning on whoever threw it, or running from them.
/// </summary>
public sealed partial class CrueltySquadNpc : Component.ICollisionListener
{
	// How hard a landing hurts, as the engine's own NPCs have it (BaseNpc's MaxSafeImpactSpeed and FatalImpactSpeed).
	const float SafeImpact = 350, FatalImpact = 1100;

	[Property] public Rigidbody Body { get; set; }

	bool _carried, _held;
	float _settled;
	int _carryCheck = Random.Shared.Next( 3 );
	GameObject _holder, _holderGun;
	TimeSince _sinceImpact;

	/// <summary>Whether it's in someone's physics gun, or in the air from it. Returns true while physics has it.</summary>
	bool UpdateCarried( float dt )
	{
		if ( !Body.IsValid() )
			return false;

		if ( _gibbed )
		{
			_carried = _held = false;
			Body.MotionEnabled = false;
			return false;
		}

		if ( !_carried )
		{
			// Its beam switches the rigidbody on by itself; its pull waits for it to be on.
			if ( !Body.MotionEnabled && (++_carryCheck % 3 != 0 || !FindHolder()) )
				return false;
			PickUp();
		}

		_held = FindHolder();
		if ( _held )
		{
			_settled = 0;
			return true;
		}

		var speed = Body.Velocity.Length;
		var still = speed < 20 || (speed < 120 && OnGround());
		_settled = still ? _settled + dt : 0;
		if ( _settled > 0.2f )
			PutDown();
		return true;
	}

	bool OnGround() => Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up * 6 ).IgnoreGameObjectHierarchy( GameObject )
		.WithoutTags( "trigger", "debris" ).Run().Hit;

	void PickUp()
	{
		_carried = true;
		_settled = 0;
		_launch = 0;
		_path.Clear();
		_portal = null;
		_beyond = null;
		_velocity = Vector3.Zero;
		if ( Controller.IsValid() )
			Controller.Enabled = false;
		Body.Gravity = true;
		Body.Locking = new PhysicsLock { Pitch = true, Roll = true };
		Body.MotionEnabled = true;
		if ( !IsDead && !_knockedOut && !_undying )
			Play( "Idle" );
	}

	void PutDown()
	{
		_carried = false;
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
		Body.MotionEnabled = false;
		_corpseStill = false;

		_lookYaw = _idleYaw = WorldRotation.Yaw();
		WorldRotation = Rotation.FromYaw( _lookYaw );
		_velocity = Vector3.Zero;
		if ( IsDead )
			return;

		if ( Controller.IsValid() )
			Controller.Enabled = true;
		// Its beat is where it is now, not across the map.
		if ( _patrolA is { } a && _patrolB is { } b )
		{
			_patrolA = WorldPosition;
			_patrolB = WorldPosition + (b - a);
		}
		if ( Civilian )
			Alert( WorldPosition );
		else
			Push( Vector3.Zero, _holder );
	}

	/// <summary>A thrown one hitting something: nothing up to a drop it could take, dead from a fall it couldn't.</summary>
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( IsProxy || !_carried || _held || _gibbed || _sinceImpact < 0.25f )
			return;

		var damage = MathX.Remap( MathF.Abs( collision.Contact.NormalSpeed ), SafeImpact, FatalImpact, 0, 100 );
		if ( damage < 1 )
			return;
		_sinceImpact = 0;

		var at = collision.Contact.Point;
		OnDamage( new DamageInfo
		{
			Damage = damage,
			Position = at,
			Origin = at,
			Attacker = _holder.IsValid() ? _holder : null,
			Weapon = _holderGun.IsValid() ? _holderGun : null,
		} );
	}

	// ---- Sandbox's Physgun: its own code, so found through the type library. IsGrabbing( root ) says what it has hold of.

	static TypeDescription _physgun;
	static MethodDescription _isGrabbing;
	static bool _physgunMissing;
	static Scene _physgunScene;

	bool FindHolder()
	{
		if ( HolderOf( Scene, GameObject.Root ) is not { } gun )
			return false;
		_holder = gun.Root;
		_holderGun = gun;
		return true;
	}

	/// <summary>The physics gun that has hold of something, or null.</summary>
	public static GameObject HolderOf( Scene scene, GameObject held )
	{
		// Another scene can be another game, with another physics gun or none.
		if ( _physgunScene != scene )
		{
			_physgunScene = scene;
			_physgun = null;
			_isGrabbing = null;
			_physgunMissing = false;
		}
		if ( _physgunMissing || scene is null )
			return null;
		if ( _physgun is null || _isGrabbing is null )
		{
			_physgun = TypeLibrary.GetType( "Physgun" );
			_isGrabbing = _physgun?.GetMethod( "IsGrabbing" );
			if ( _isGrabbing is null )
			{
				_physgunMissing = true;
				return null;
			}
		}

		try
		{
			foreach ( var gun in scene.GetAllComponents( _physgun.TargetType ) )
			{
				if ( !gun.IsValid() || !_isGrabbing.InvokeWithReturn<bool>( gun, [held] ) )
					continue;
				return gun.GameObject;
			}
		}
		catch ( Exception e )
		{
			_physgunMissing = true;
			Log.Warning( $"Cruelty Squad: can't tell what the physics gun is holding: {e.Message}" );
		}
		return null;
	}
}
