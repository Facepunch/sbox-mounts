using System;
using Sandbox.Npcs;
using Source1.Portals;

namespace Source1.Portal;

/// <summary>Locks its aim before firing so the player can dodge or redirect the missile.</summary>
[Title( "Aperture Rocket Turret" )]
public sealed class RocketSentry : Component, IMapInput, IMapOutputs
{
	const float Range = 8192;
	const float ThinkInterval = 0.05f;
	enum Mode { Inactive, Opening, Tracking, Locking, Firing, Closing, Destroyed }
	static readonly (string, bool)[] Clips =
	[
		("inactive", true), ("open", false), ("idle", true),
		("load", false), ("fire", false), ("close", false)
	];

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool StartInactive { get; set; }
	[Property] public Doo OnFoundTarget { get; set; }
	[Property] public Doo OnLostTarget { get; set; }

	[Sync( SyncFlags.FromHost )] Mode State { get; set; }
	[Sync( SyncFlags.FromHost )] Angles Aim { get; set; } = new( 0, 90, 0 );

	readonly AnimationPlayer _animation = new();
	readonly TurretLaser _laser = new();
	Mode? _shown;
	TimeSince _elapsed;
	int _lockBeeps;
	TimeUntil _nextScan, _cooldown;
	GameObject _target, _assigned;
	SentryMissile _missile;
	string _mount;

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnFoundTarget = output( "OnFoundTarget", true );
		OnLostTarget = output( "OnLostTarget", true );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" => this.Call( nameof( TurnOn ) ),
		"disable" => this.Call( nameof( TurnOff ) ),
		"toggle" => this.Call( nameof( Toggle ) ),
		"settarget" => this.Call( nameof( SetTarget ), new Doo.LiteralExpression { LiteralValue = parameter } ),
		"destroy" => this.Call( nameof( Break ) ),
		_ => null
	};

	public void TurnOn()
	{
		if ( State is Mode.Inactive or Mode.Closing ) Enter( Mode.Opening );
	}

	public void TurnOff()
	{
		if ( State is Mode.Inactive or Mode.Closing or Mode.Destroyed ) return;
		SetVisibleTarget( null );
		Enter( Mode.Closing );
	}

	public void Toggle()
	{
		if ( State is Mode.Inactive or Mode.Closing ) TurnOn();
		else TurnOff();
	}

	public void SetTarget( string name ) => _assigned = Scene.GetAllObjects( true )
		.FirstOrDefault( o => string.Equals( o.Name, name, StringComparison.OrdinalIgnoreCase ) );

	public void Break()
	{
		SetVisibleTarget( null );
		Enter( Mode.Destroyed );
	}

	void Enter( Mode next )
	{
		State = next;
		_elapsed = 0;
	}

	void SetVisibleTarget( GameObject target )
	{
		if ( _target == target ) return;
		if ( _target.IsValid() ) RunDoo( OnLostTarget, c => c.SetArgument( "user", _target ) );
		_target = target;
		if ( target.IsValid() ) RunDoo( OnFoundTarget, c => c.SetArgument( "user", target ) );
	}

	protected override void OnStart()
	{
		_mount = MountContent.Of( Renderer.Model );
		if ( Networking.IsHost && !StartInactive ) Enter( Mode.Tracking );
	}

	protected override void OnUpdate()
	{
		if ( !_animation.Ensure( Renderer, Clips ) ) return;
		if ( _shown != State )
		{
			_shown = State;
			_animation.Play( State switch
			{
				Mode.Opening => "open",
				Mode.Tracking => "idle",
				Mode.Locking => "load",
				Mode.Firing => "fire",
				Mode.Closing => "close",
				_ => "inactive"
			} );
			Renderer.MaterialGroup = Renderer.Model.GetMaterialGroupName( State switch
			{
				Mode.Locking => 1, Mode.Firing => 2, _ => 0
			} );
		}

		// The barrel faces local +Y, and the model's yaw controller runs backwards.
		_animation.SetPoseParameter( "aim_yaw", new Angles( 0, -Aim.yaw - 90, 0 ).Normal.yaw );
		_animation.SetPoseParameter( "aim_pitch", Aim.pitch );
		_animation.Tick();

		if ( !Networking.IsHost || Renderer.GetAttachment( "barrel" ) is not { } muzzle ) return;
		switch ( State )
		{
			case Mode.Opening when _animation.Finished:
				Enter( Mode.Tracking );
				break;
			case Mode.Closing when _animation.Finished:
				Enter( Mode.Inactive );
				break;
			case Mode.Tracking when _nextScan <= 0:
				_nextScan = ThinkInterval;
				Scan( muzzle.Position );
				break;
			case Mode.Locking when _elapsed < 2:
				if ( _lockBeeps < 3 && _elapsed >= _lockBeeps * 0.5f )
				{
					_lockBeeps++;
					Play( _lockBeeps == 3 ? "NPC_FloorTurret.LockedBeep" : "NPC_RocketTurret.LockingBeep" );
				}
				break;
			case Mode.Locking:
				var velocity = WorldRotation * Aim.ToRotation().Forward * 550;
				_missile = Projectile.Spawn<SentryMissile>( GameObject, _mount, muzzle.Position, velocity, 200, 25, "models/props_bts/rocket.mdl" );
				Enter( Mode.Firing );
				Play( "NPC_FloorTurret.RocketFire" );
				break;
			case Mode.Firing when !_missile.IsValid():
				_cooldown = 4;
				Enter( Mode.Tracking );
				break;
		}
	}

	void Scan( Vector3 origin )
	{
		var sight = new TurretSight( GameObject, origin, Range, -1, throughGlass: true );
		if ( _assigned.IsValid() )
			sight.Consider( _assigned, _assigned.GetBounds().Center );
		else
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( BaseNpc.IsLiveTarget( player.GameObject ) )
					sight.Consider( player.GameObject, player.WorldPosition + player.BodyBox().Center );

		SetVisibleTarget( sight.Target );
		if ( !_target.IsValid() || State != Mode.Tracking ) return;
		var delta = sight.Point - origin;
		var goal = Rotation.LookAt( delta );
		var facing = Rotation.Slerp( WorldRotation * Aim.ToRotation(), goal, 0.05f );
		Aim = (WorldRotation.Inverse * facing).Angles().WithRoll( 0 );
		if ( _cooldown > 0 || _missile.IsValid() ) return;

		// Aiming close to the target isn't sufficient. The beam must actually hit it.
		var ray = new Ray( origin, facing.Forward );
		var trace = TurretSight.Trace( GameObject, origin, origin + ray.Forward * Range, throughGlass: true );
		if ( Scene.Get<PortalSurface>() is { } portal )
			trace = portal.TraceRay( trace, ray, Range, 0, out _, out _ );
		var hit = trace.Run();
		if ( !hit.Hit || (hit.GameObject != _target && !hit.GameObject.IsDescendant( _target )) ) return;
		Enter( Mode.Locking );
		_lockBeeps = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string cue )
	{
		if ( Sounds.Sound( cue, _mount ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override void OnPreRender()
	{
		if ( !Renderer.IsValid() || Renderer.GetAttachment( "barrel" ) is not { } muzzle ) return;
		var ray = new Ray( muzzle.Position, WorldRotation * Aim.ToRotation().Forward );
		_laser.Draw( GameObject, _mount, ray, Range, State == Mode.Locking ? Color.Red : Color.Cyan, State is Mode.Tracking or Mode.Locking );
	}

	protected override void OnDisabled() => _laser.Hide();
	protected override void OnDestroy() => _animation.Dispose();
}
