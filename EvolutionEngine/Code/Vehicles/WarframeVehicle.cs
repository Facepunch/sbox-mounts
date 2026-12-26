using System;
using Sandbox.Movement;

namespace EvolutionEngine;

/// <summary>
/// A vehicle is a seat, so the game itself handles getting in and out. The driver's computer moves it. The object itself never
/// turns while somebody drives: only its visuals do, because the driver looks around relative to the seat.
/// </summary>
public abstract partial class WarframeVehicle : BaseChair, Component.IDamageable
{
	/// <summary>How far above the ground the hull can start, so that it passes over steps.</summary>
	public const float StepHeight = 20;

	[Property] public Rigidbody Body { get; set; }
	/// <summary>Everything that turns.</summary>
	[Property] public GameObject Visuals { get; set; }
	/// <summary>Moved to a free spot when the driver leaves.</summary>
	[Property] public GameObject Exit { get; set; }
	/// <summary>Holds the vehicle up while nobody drives it.</summary>
	[Property] public Collider Feet { get; set; }
	[Property] public string DisplayName { get; set; }
	[Property] public float HullRadius { get; set; }
	[Property] public float HullHeight { get; set; }
	/// <summary>The driver sticks out, so whoever attacks them does not have to attack the vehicle.</summary>
	[Property] public bool HasExposedDriver { get; set; }
	[Property] public float MaxHealth { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; }

	/// <summary>Where the visuals point, relative to the object.</summary>
	[Sync] protected Rotation Facing { get; set; } = Rotation.Identity;

	/// <summary>Where the camera goes in third person, relative to where the driver looks. The first is a height above the vehicle.</summary>
	protected abstract (float Height, Vector3 Offset) CameraPlace { get; }
	/// <summary>What enemies aim at.</summary>
	public Vector3 Middle => WorldPosition + Vector3.Up * HullHeight * 0.55f;
	protected virtual float TurnSharpness => 12;

	bool _hadDriver;
	bool _destroyed;

	/// <summary>Moves the vehicle for one tick and returns its new velocity. Runs for the driver only.</summary>
	protected abstract Vector3 Drive( PlayerController driver, Vector3 velocity );

	/// <summary>Runs for the driver only, when they have left.</summary>
	protected virtual void OnParked() { }

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		var driver = GetOccupant();
		if ( Networking.IsHost && Networking.IsActive ) HandOver( driver );
		if ( Feet.IsValid() ) Feet.Enabled = !driver.IsValid();
		if ( IsProxy || !Body.IsValid() ) return;
		// The host has not handed it over yet.
		if ( driver.IsValid() && driver.IsProxy ) return;

		if ( !driver.IsValid() )
		{
			Body.Gravity = true;
			if ( _hadDriver ) Park();
			return;
		}
		if ( driver.Mode is not SitMoveMode ) return;
		_hadDriver = true;
		Body.Gravity = false;
		Body.Sleeping = false;
		Body.AngularVelocity = default;
		var velocity = Drive( driver, Body.Velocity );
		Body.Velocity = HasExposedDriver ? KeepDriverOut( velocity ) : velocity;
	}

	/// <summary>The hull does not cover an exposed driver. This stops their head and shoulders at walls and ceilings.</summary>
	Vector3 KeepDriverOut( Vector3 velocity )
	{
		const float radius = 10;
		var head = WorldPosition + Vector3.Up * (HullHeight - radius - 2);
		var trace = Scene.Trace.Ray( head, head + velocity * Time.Delta * 1.5f ).Radius( radius ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "debris" ).Run();
		return trace.Hit && !trace.StartedSolid ? velocity - trace.Normal * Math.Min( 0, velocity.Dot( trace.Normal ) ) : velocity;
	}

	void HandOver( PlayerController driver )
	{
		if ( !driver.IsValid() )
		{
			if ( _hadDriver && Network.Owner is not null ) Network.DropOwnership();
			return;
		}
		_hadDriver = true;
		if ( driver.Network.Owner is { } owner && Network.Owner != owner ) Network.AssignOwnership( owner );
	}

	/// <summary>Makes the object itself point where its visuals do, for the next driver.</summary>
	void Park()
	{
		_hadDriver = false;
		WorldRotation = Rotation.FromYaw( (WorldRotation * Facing).Yaw() );
		Facing = Rotation.Identity;
		if ( Visuals.IsValid() ) Visuals.LocalRotation = Rotation.Identity;
		Transform.ClearInterpolation();
		OnParked();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Visuals.IsValid() ) Visuals.LocalRotation = Rotation.Slerp( Visuals.LocalRotation, Facing, 1 - MathF.Exp( -Time.Delta * TurnSharpness ) );
		if ( Active ) ShowPresence();
		if ( GetOccupant() is { IsProxy: false } && Scene.Camera is { } camera )
		{
			using var hud = camera.BeginHud();
			DrawHud( hud, new Vector2( camera.ScreenRect.Width, camera.ScreenRect.Height ) );
		}
	}

	protected override void OnDisabled()
	{
		StopSounds();
		StopEffects();
		base.OnDisabled();
	}

	protected virtual void DrawHud( Painter hud, Vector2 screen )
	{
		hud.TextStyle = TextStyle.Default with { FontSize = 20, Color = Color.White, Alignment = TextFlag.Center };
		hud.Text( $"{DisplayName}  {MathF.Ceiling( Health )} / {MaxHealth}", new Rect( 0, screen.y - 80, screen.x, 40 ) );
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( GetOccupant() is not { IsProxy: false, ThirdPerson: true, Mode: SitMoveMode } driver || Scene.Camera is not { } camera ) return;
		// The Sandbox game's own camera looks at the seat, so the vehicle would hide what the driver aims at.
		var view = GetView( driver );
		camera.WorldPosition = view.Position;
		camera.WorldRotation = view.Rotation;
	}

	protected Rotation LookOf( PlayerController driver ) => WorldRotation * driver.EyeAngles.ToRotation();

	protected Transform GetView( PlayerController driver )
	{
		if ( !driver.ThirdPerson ) return CalculateEyeTransform( driver );
		var look = LookOf( driver );
		var (height, offset) = CameraPlace;
		var pivot = WorldPosition + Vector3.Up * height;
		var trace = Scene.Trace.Ray( pivot, pivot + look * offset ).Radius( 6 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
		return new Transform( trace.EndPosition, look );
	}

	/// <summary>What the middle of the driver's screen is on.</summary>
	protected Vector3 FindAim( PlayerController driver )
	{
		var view = GetView( driver );
		// Whatever is between the camera and the vehicle is not a target.
		var start = view.Position + view.Forward * Math.Max( 0, (WorldPosition - view.Position).WithZ( 0 ).Length );
		return Scene.Trace.Ray( start, view.Position + view.Forward * 10000 ).IgnoreGameObjectHierarchy( GameObject )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes( true ).Run().EndPosition;
	}

	/// <summary>How high the vehicle is above ground that it can stand on, or null when there is none within reach.</summary>
	protected float? FindGround( float reach, out Vector3 normal )
	{
		float radius = Math.Min( HullRadius * 0.6f, 12 );
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * (StepHeight + radius + 4), WorldPosition + Vector3.Up * (radius - reach) ).Radius( radius )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "debris" ).Run();
		normal = trace.Normal;
		if ( !trace.Hit || trace.StartedSolid || trace.Normal.z < 0.6f ) return null;
		return WorldPosition.z - (trace.EndPosition.z - radius);
	}

	protected float Gravity => Scene.PhysicsWorld.Gravity.z;

	/// <summary>Whether a request to the host comes from the driver.</summary>
	protected bool IsFromDriver( out PlayerController driver )
	{
		driver = GetOccupant();
		return driver.IsValid() && (!Networking.IsActive || driver.Network.Owner == Rpc.Caller);
	}

	/// <summary>The host asks this right before it picks the exit.</summary>
	public override bool CanLeave( PlayerController player )
	{
		PlaceExit();
		return base.CanLeave( player );
	}

	void PlaceExit()
	{
		if ( !Exit.IsValid() ) return;
		var body = BBox.FromHeightAndRadius( 72, 16 );
		var facing = Rotation.FromYaw( (WorldRotation * Facing).Yaw() );
		var middle = WorldPosition + Vector3.Up * 40;
		foreach ( var side in new[] { facing.Left, facing.Right, facing.Backward, facing.Forward } )
		{
			var spot = WorldPosition + side * (HullRadius + 24);
			foreach ( float height in new float[] { 4, StepHeight + 4 } )
			{
				var place = spot + Vector3.Up * height;
				if ( Scene.Trace.Box( body, place, place + Vector3.Up ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
				// Not through a wall.
				if ( Scene.Trace.Ray( middle, spot + Vector3.Up * 40 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
				Exit.WorldPosition = place;
				return;
			}
		}
		Exit.WorldPosition = WorldPosition + Vector3.Up * (HullHeight + 4);
	}

	public override void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _destroyed || damage.Damage <= 0 ) return;
		// Aiming down in first person would hit it.
		if ( GetOccupant() is { } self && damage.Attacker.IsValid() && damage.Attacker == self.GameObject ) return;
		Health -= damage.Damage;
		if ( Health > 0 ) return;
		_destroyed = true;
		// Or the driver would go with it.
		if ( GetOccupant() is { } driver )
		{
			PlaceExit();
			Eject( driver );
		}
		Explode( damage.Attacker );
		GameObject.Destroy();
	}
}
