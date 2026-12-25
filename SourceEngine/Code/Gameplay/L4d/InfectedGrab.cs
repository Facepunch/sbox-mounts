using System;
using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>Only the host claims a survivor. Their owning client moves the controller and blocks weapon input.</summary>
[Hide]
public sealed class InfectedGrab : Component
{
	[Sync( SyncFlags.FromHost )] public GameObject By { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Goal { get; internal set; }
	[Sync( SyncFlags.FromHost )] public bool Riding { get; private set; }
	IDisposable _fixed, _update;
	bool _viewing, _thirdPerson;
	Vector3 _resist;

	internal static bool IsHeld( GameObject victim ) => victim.GetComponent<InfectedGrab>()?.By.IsValid() == true;

	internal static InfectedGrab Claim( GameObject victim, GameObject captor, bool riding )
	{
		if ( SpecialInfected.IsHeld( victim ) ) return null;
		var grab = victim.GetComponent<InfectedGrab>();
		var first = !grab.IsValid();
		if ( first ) grab = victim.AddComponent<InfectedGrab>();
		grab.By = captor;
		grab.Goal = riding ? Vector3.Zero : victim.WorldPosition;
		grab.Riding = riding;
		if ( first ) victim.Network.Refresh( grab );
		return grab;
	}

	internal void Free() => By = null;

	internal static void Shoved( GameObject victim )
	{
		if ( victim.GetComponent<InfectedGrab>() is { Riding: true } grab && grab.By.IsValid() )
			grab.By.GetComponent<JockeyLeap>()?.Release();
	}

	protected override void OnStart()
	{
		if ( GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		_fixed = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, Move, nameof( InfectedGrab ), "Carried survivor movement" );
		_update = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, ReadStruggle, nameof( InfectedGrab ), "Carried survivor actions" );
	}

	static readonly string[] Actions = ["attack1", "attack2", "jump", "duck", "run", "use", "reload"];
	void ReadStruggle()
	{
		_resist = Vector3.Zero;
		if ( Riding && By.IsValid() && GetComponent<PlayerController>() is { UseInputControls: true } owner )
			_resist = Rotation.FromYaw( owner.EyeAngles.yaw ) * Input.AnalogMove.WithZ( 0 ).ClampLength( 1 );
		Disarm();
	}

	void Disarm()
	{
		if ( !By.IsValid() || GetComponent<PlayerController>() is not { UseInputControls: true } ) return;
		Input.AnalogMove = Vector3.Zero;
		foreach ( var action in Actions ) Input.Clear( action );
	}

	void Move()
	{
		if ( !By.IsValid() || GetComponent<PlayerController>() is not { } player ) return;
		Disarm();
		if ( player.Body.IsValid() ) player.Body.Velocity = Riding ? player.Body.Velocity.WithX( 0 ).WithY( 0 ) : Vector3.Zero;
		var from = player.WorldPosition;
		// z_jockey_control_min/max are both 0.8. The survivor can pull against the ride.
		var to = Riding ? from + (Goal.WithZ( 0 ) * 0.8f + _resist * 50) * Time.Delta : Goal;
		// The rider overlaps the survivor's hull. Ignore both bodies while sweeping against the level.
		var hull = new BBox( new Vector3( -16, -16, 1 ), new Vector3( 16, 16, 72 ) );
		var sweep = Scene.Trace.Box( hull, from, to ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( By ).WithoutTags( "trigger", "ragdoll" );
		// The Charger sweeps these contacts itself and knocks other survivors out of the way.
		if ( !Riding ) sweep = sweep.WithoutTags( "player", "playercontroller" );
		var trace = sweep.Run();
		if ( trace.StartedSolid ) return;
		player.WorldPosition = trace.EndPosition;
		if ( !Riding || !trace.Hit ) return;

		// Preserve tangential movement at a corner. The navigation mesh uses
		// rounded clearance while the survivor sweeps an axis-aligned hull.
		var remainder = to - trace.EndPosition;
		var slide = remainder - trace.Normal * remainder.Dot( trace.Normal );
		if ( slide.LengthSquared < 0.001f ) return;
		var origin = trace.EndPosition + trace.Normal * 0.1f;
		var along = Scene.Trace.Box( hull, origin, origin + slide ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( By ).WithoutTags( "trigger", "ragdoll" ).Run();
		if ( !along.StartedSolid ) player.WorldPosition = along.EndPosition;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !By.IsValid() ) return;
		var capture = By.GetComponent<InfectedCapture>();
		if ( !capture.IsValid() || capture.Victim != this ) Free();
		else if ( !NpcConVars.Enabled || NpcConVars.NoTarget || Npcs.HealthOf( GameObject ) is not { Health: > 0 } )
			capture.Release();
	}

	protected override void OnPreRender()
	{
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() || player.IsProxy || By.IsValid() == _viewing ) return;
		if ( !_viewing ) _thirdPerson = player.ThirdPerson;
		_viewing = By.IsValid();
		player.ThirdPerson = _viewing || _thirdPerson;
	}

	protected override void OnDestroy()
	{
		_fixed?.Dispose();
		_update?.Dispose();
		if ( _viewing && GetComponent<PlayerController>() is { } player ) player.ThirdPerson = _thirdPerson;
	}
}

public abstract class InfectedCapture : CreatureBehaviour, INpcPart
{
	internal InfectedGrab Victim { get; private set; }
	protected TimeUntil Ready, NextDamage;
	protected TimeSince Started;
	protected Vector3 Direction;
	bool? _motion;
	protected abstract float Cooldown { get; }
	protected abstract void ResetAttack();

	protected bool CanTake( GameObject target ) => target.IsValid() && Npcs.IsPlayer( target ) && !L4d2.SurvivorDown.IsDown( target ) && !NpcConVars.NoTarget
		&& Npcs.HealthOf( target ) is { Health: > 0 } && !SpecialInfected.IsHeld( target ) && Npc.GetDisposition( target ) == Disposition.Hostile;

	// Evaluate the attack separately from the chase. A newly exposed group
	// can offer a better line than the survivor we followed around a corner.
	protected abstract float Opportunity( GameObject candidate, PlayerController[] survivors );

	TimeUntil _nextLook;
	protected bool CanLaunch( GameObject target, float range )
	{
		if ( !target.IsValid() || Ready > 0 || _nextLook > 0 || !Npc.IsOnGround || NpcConVars.NoTarget ) return false;
		var survivors = ((SpecialInfected)Npc).Survivors().ToArray();
		GameObject best = null;
		var score = float.NegativeInfinity;
		var distance = float.PositiveInfinity;
		foreach ( var player in survivors )
		{
			var candidate = player.GameObject;
			var delta = candidate.WorldPosition - WorldPosition;
			if ( delta.WithZ( 0 ).Length < 1 || MathF.Abs( delta.z ) > 72 || delta.Length > range || delta.Length < 40 ||
				!CanTake( candidate ) || !Visible( candidate ) ) continue;
			var value = Opportunity( candidate, survivors );
			if ( value < 0 || value < score || (value == score && delta.Length >= distance) ) continue;
			best = candidate;
			score = value;
			distance = delta.Length;
		}
		if ( !best.IsValid() )
		{
			_nextLook = 0.1f;
			return false;
		}
		Direction = (best.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		WorldRotation = Rotation.LookAt( Direction );
		Started = 0;
		return true;
	}

	protected bool Visible( GameObject target )
	{
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 36, Npcs.CapturePoint( target ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
		return !tr.Hit || tr.GameObject?.Root == target.Root;
	}

	protected void Freeze()
	{
		if ( GetComponent<Rigidbody>() is not { } body ) return;
		_motion ??= body.MotionEnabled;
		body.Velocity = Vector3.Zero;
		body.MotionEnabled = false;
	}

	protected bool Take( GameObject victim, bool riding )
	{
		Victim = InfectedGrab.Claim( victim, GameObject, riding );
		if ( !Victim.IsValid() ) return false;
		Freeze();
		NextDamage = 1;
		return true;
	}

	protected bool Holding => Victim.IsValid() && Victim.By == GameObject && !NpcConVars.NoTarget
		&& Npcs.HealthOf( Victim.GameObject ) is { Health: > 0 };

	protected void Hurt( GameObject target, float amount ) =>
		Npc.Damage( target, WorldPosition, Npcs.CapturePoint( target ), DamageTags.Melee, amount );

	internal void Release()
	{
		if ( Victim.IsValid() && Victim.By == GameObject ) Victim.Free();
		Victim = null;
		if ( _motion.HasValue && GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = _motion.Value;
		_motion = null;
		Ready = Cooldown;
		ResetAttack();
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death ) => Release();

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Release();
	}
}
