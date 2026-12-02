using System;

namespace Source1.JabroniBrawl;

public sealed class BoomerangProjectile : Projectile
{
	internal const string FlightModel = "models/jb/proj_boomerang.mdl";
	internal static readonly Vector3 Hull = new( 10, 10, 4 );
	const string FlightSound = "JB.Projectile.Boomerang.Flight";
	const string BeepSound = "JB.Projectile.Boomerang.Beep";
	const string BlastSound = "JB.Projectile.Boomerang.Explode";
	const float BeepInterval = 0.25f;
	const float HookTime = 1.25f;
	const float TrackInterval = 0.25f;
	const float TrackMinSpeed = 200;
	const float TrackMaxSpeed = 500;
	const float TrackRampTime = 110;

	[Sync( SyncFlags.FromHost )] public bool Returning { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Hooked { get; private set; }

	readonly List<Vector3> _returnPath = [];
	TimeUntil _nextTrack;
	TimeUntil _nextBeep;
	TimeUntil _detonate;
	GameObject _hookTarget;
	Transform _hookPose;
	Vector3 _returnDirection;
	bool _finishedPath;
	SoundHandle _flight;
	AnimationPlayer _animation;

	protected override float Lifetime => float.PositiveInfinity;
	protected override GameObject FlightIgnoreRoot => Returning ? null : base.FlightIgnoreRoot;
	protected internal override BlastMode Blast => BlastMode.Traced;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Hull );

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsHost ) _returnPath.Add( WorldPosition );
		if ( !Application.IsDedicatedServer && Sounds.Sound( FlightSound, MountName ) is { } sound )
			_flight = GameObject.PlaySound( sound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Hooked && _flight is not null )
		{
			_flight.Stop();
			_flight = null;
		}
		if ( !Renderer.IsValid() || Renderer.Model is not { IsError: false } || !Renderer.Enabled ) return;
		var clip = Hooked ? "static" : "spin";
		_animation ??= new();
		if ( !_animation.Ensure( Renderer, [("spin", true), ("static", false)], clip ) ) return;
		_animation.Play( clip );
		_animation.Tick();
	}

	protected override bool Simulate()
	{
		if ( !Hooked ) return true;
		if ( _hookTarget.IsValid() ) WorldTransform = _hookTarget.WorldTransform.ToWorld( _hookPose );
		if ( _detonate <= 0 ) Detonate();
		else if ( _nextBeep <= 0 )
		{
			_nextBeep = BeepInterval;
			PlayBeep( WorldPosition );
		}
		return false;
	}

	protected override void Steer()
	{
		if ( !_finishedPath && _nextTrack <= 0 )
		{
			_nextTrack = TrackInterval;
			UpdateReturnPath();
		}
		if ( !Returning ) return;

		var speed = TrackMinSpeed + (TrackMaxSpeed - TrackMinSpeed) * ((float)Age / TrackRampTime).Clamp( 0, 1 );
		while ( _returnPath.Count > 0 && _returnPath[0].DistanceSquared( WorldPosition ) <= 0.25f )
			_returnPath.RemoveAt( 0 );
		if ( _returnPath.Count == 0 )
		{
			_finishedPath = true;
			Velocity = _returnDirection * speed;
			return;
		}

		var remaining = _returnPath[0] - WorldPosition;
		_returnDirection = remaining.Normal;
		Velocity = _returnDirection * MathF.Min( speed, remaining.Length / Time.Delta );
	}

	void UpdateReturnPath()
	{
		if ( !Attacker.IsValid() || Npcs.HealthOf( Attacker ) is { Health: <= 0 } ) return;
		var destination = Npcs.IsPlayer( Attacker ) ? Attacker.GetComponent<PlayerController>().EyeTransform.Position : Attacker.GetBounds().Center;
		if ( _returnPath.Count > 0 && _returnPath[^1].DistanceSquared( destination ) < 81 ) return;
		var direct = FlightHull( Scene.Trace.Ray( WorldPosition, destination )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "projectile", "trigger" ) ).Run();
		if ( !direct.Hit && !direct.StartedSolid ) _returnPath.Clear();
		_returnPath.Add( destination );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		var actor = contact.GameObject?.GetComponentInParent<PlayerController>()?.GameObject
			?? contact.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( actor.IsValid() || Returning )
		{
			Hook( contact, actor );
			return;
		}

		Returning = true;
		_returnDirection = -Velocity.Normal;
		WorldPosition = contact.EndPosition + contact.Normal;
		Velocity = Vector3.Zero;
		_nextTrack = 0;
	}

	void Hook( SceneTraceResult contact, GameObject actor )
	{
		var normal = contact.Normal.LengthSquared > 0 ? contact.Normal : -_returnDirection;
		var pose = WorldTransform.WithPosition( contact.EndPosition + normal * 0.03125f );
		WorldTransform = pose;
		Transform.ClearInterpolation();
		Velocity = Vector3.Zero;
		_hookTarget = actor;
		if ( actor.IsValid() ) _hookPose = actor.WorldTransform.ToLocal( pose );
		_nextBeep = BeepInterval;
		_detonate = HookTime;
		Hooked = true;
	}

	void Detonate()
	{
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _hookTarget )
			.WithoutTags( "projectile", "trigger", "player", "npc" ).Run();
		if ( ground.Hit && !ground.StartedSolid )
		{
			WorldPosition = ground.EndPosition + ground.Normal * 4;
			var mark = WeaponEffects.DecalTransform( ground.GameObject, ground.HitPosition, ground.Normal );
			Scorch( ground.GameObject, mark, MountName, large: false );
		}

		ExplosionEffect.Shake( WorldPosition, 15, Radius, duration: 2 );
		Explode( particle: "jb_explosion_base", sound: BlastSound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayBeep( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( BeepSound, Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		_animation?.Dispose();
		base.OnDestroy();
	}
}
