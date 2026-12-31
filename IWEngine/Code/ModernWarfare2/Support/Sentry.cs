namespace IWEngine.ModernWarfare2;

/// <summary>A gun on three legs that shoots at every enemy it sees. Whoever put it down can move it.</summary>
[Title( "Modern Warfare 2 Sentry Gun" ), Category( "Modern Warfare 2" ), Icon( "smart_toy" )]
public sealed class Sentry : SupportCraft
{
	// By the game's own script
	const float StayTime = 90, Reach = 2500, SideArc = 80, UpArc = 40, DownArc = 50, TurnRate = 200, ShotGap = 0.05f, MostHeat = 6, Spread = 1.4f, AimHigh = 49, SpinUp = 0.5f, DeadTime = 3;
	internal const float CarryReach = 70;

	[Sync( SyncFlags.FromHost )] Vector2 Aim { get; set; }
	[Sync( SyncFlags.FromHost )] bool Shoots { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dead { get; set; }

	TimeUntil _nextLook, _nextShot, _burstPause;
	TimeSince _sinceDead, _sinceFound = 0;
	int _burst;
	GameObject _target;
	SkinnedModelRenderer _body;
	SoundHandle _spin;
	Vector2 _shown;
	float _barrel, _speed;
	bool _shownDead;

	protected override float Health => 1000;
	internal override bool IsUp => base.IsUp && !Dead;
	internal override string MapPicture( bool own ) => own ? "compassping_sentry_friendly" : null;
	internal override float SizeOnMap => 12;
	protected override (string, int) Prize => ("SPLASHES_DESTROYED_SENTRY", 100);
	private protected override (string, string) Report => ("sentry_minigun_fire", "muzzleflashes/heavy");
	internal float Left => Ends;

	/// <param name="left">For how long it still works, when it has been somewhere else before.</param>
	internal static bool Place( Scene scene, Guid owner, Vector3 at, float yaw, int life )
	{
		if ( Match.Current is not { } match || match.BodyOf( owner, true ) is not { } body || body.WorldPosition.Distance( at ) > 200 ) return false;
		float left = match.TakeCarried( owner ) ?? StayTime;
		Make<Sentry>( scene, "Sentry Gun", Match.SentryItem, owner, life, new Transform( at, Rotation.FromYaw( yaw ) ), "sentry_minigun_mp", x => x.Ends = left );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( Dead )
		{
			if ( _sinceDead > DeadTime ) GameObject.Destroy();
			return;
		}
		if ( Ends <= 0 )
		{
			Expire();
			return;
		}
		if ( Match.Current is not { } match || Match.IsFrozen )
		{
			Shoots = false;
			return;
		}
		if ( _nextLook )
		{
			_nextLook = 0.2f;
			var before = _target;
			_target = match.PreyOf( Owner, WorldPosition, Reach, 1 ).Where( x => IsInArc( x.At ) && Sees( x.Thing, x.At ) ).OrderBy( x => x.At.Distance( WorldPosition ) * (x.Thing == before ? 0.7f : 1) ).FirstOrDefault().Thing;
			if ( _target.IsValid() && !before.IsValid() ) _sinceFound = 0;
		}
		Shoots = _target.IsValid();
		if ( !Shoots ) return;
		var from = WorldPosition + Vector3.Up * AimHigh;
		var chest = match.PreyOf( Owner, WorldPosition, float.MaxValue, 0 ).FirstOrDefault( x => x.Thing == _target ).At;
		if ( chest == Vector3.Zero ) return;
		var want = AnglesTo( chest );
		var gap = want - Aim;
		float most = TurnRate * Time.Delta;
		Aim += new Vector2( Math.Clamp( gap.x, -most, most ), Math.Clamp( gap.y, -most, most ) );
		if ( gap.Length > 6 || _sinceFound < SpinUp || !_nextShot || !_burstPause ) return;
		_nextShot = ShotGap;
		if ( _burst <= 0 ) _burst = Game.Random.Int( 20, 120 );
		if ( --_burst <= 0 ) _burstPause = Game.Random.Float( 0.15f, 0.35f );
		var way = (WorldRotation * new Angles( Aim.x, Aim.y, 0 ).ToRotation()).Forward;
		Shoot( "sentry_minigun_mp", from + way * 40, from + way * 1000, Spread );
	}

	Vector2 AnglesTo( Vector3 at )
	{
		var turn = Rotation.LookAt( WorldTransform.PointToLocal( at ) - Vector3.Up * AimHigh ).Angles();
		return new( MathX.NormalizeDegrees( turn.pitch + 180 ) - 180, MathX.NormalizeDegrees( turn.yaw + 180 ) - 180 );
	}
	bool IsInArc( Vector3 at ) => AnglesTo( at ) is var turn && MathF.Abs( turn.y ) < SideArc && turn.x > -UpArc && turn.x < DownArc;
	bool Sees( GameObject other, Vector3 at ) => !Scene.Trace.Ray( WorldPosition + Vector3.Up * AimHigh, at ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( other ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", EnemySoldier.PassableTag ).Run().Hit && !SmokeCloud.Hides( Scene, WorldPosition + Vector3.Up * AimHigh, at );

	void Expire()
	{
		(Dead, Shoots, _sinceDead) = (true, false, 0);
		TellGone( Owner, false );
	}

	protected override void Fall()
	{
		(Dead, Shoots, _sinceDead) = (true, false, 0);
		Blow( "explosions/sentry_gun_explosion", "sentry_explode", WorldPosition + Vector3.Up * 30 );
		TellGone( Owner, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellGone( Guid owner, bool broken )
	{
		if ( owner == Match.MyId ) Match.Current?.Announce( broken ? "sentry_destroyed" : "sentry_gone" );
	}

	/// <summary>Whoever put it there takes it up again.</summary>
	internal float? Lift()
	{
		if ( Dead ) return null;
		float left = Ends;
		GameObject.Destroy();
		return left;
	}

	protected override void OnStart()
	{
		Sounds?.PlayAt( "sentry_gun_plant", WorldPosition );
		_ = show();
		async Task show()
		{
			_body = await Appear( "sentry_minigun", false );
			if ( !this.IsValid() ) return;
			var box = AddComponent<BoxCollider>();
			(box.Center, box.Scale) = (new Vector3( 0, 0, 30 ), new Vector3( 30, 30, 60 ));
		}
	}

	protected override void OnUpdate()
	{
		if ( Sounds is not { } sounds ) return;
		_shown = Vector2.Lerp( _shown, Aim, MathF.Min( 1, Time.Delta * 12 ) );
		_speed = MathX.Lerp( _speed, Shoots ? 1400 : 0, Time.Delta * 4 );
		_barrel = (_barrel + _speed * Time.Delta) % 360;
		if ( Shoots && !_spin.IsValid() )
		{
			sounds.PlayAt( "sentry_minigun_spinup1", WorldPosition );
			_spin = sounds.StartAt( "sentry_minigun_spinloop", WorldPosition );
		}
		else if ( !Shoots && _spin.IsValid() )
		{
			_spin.Stop( 0.2f );
			_spin = null;
			sounds.PlayAt( "sentry_minigun_spindown1", WorldPosition );
		}
		if ( !Dead || _shownDead ) return;
		_shownDead = true;
		if ( _body.IsValid() ) _body.Destroy();
		_ = SupportCraft.ShowModel( GameObject, "sentry_minigun_destroyed" );
		Effects.PlayOn( Scene, "smoke/sentry_turret_overheat_smoke", () => this.IsValid() ? new Transform( WorldPosition + Vector3.Up * AimHigh, WorldRotation ) : null );
	}

	protected override void OnPreRender()
	{
		if ( !Dead ) Turn( _body, ("tag_aim", new Angles( _shown.x, _shown.y, 0 ).ToRotation()), ("j_spin", Rotation.FromRoll( _barrel )) );
	}

	protected override void OnDestroy() => _spin?.Stop( 0.1f );
}
