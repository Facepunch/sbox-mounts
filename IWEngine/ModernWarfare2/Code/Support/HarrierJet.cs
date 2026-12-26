namespace ModernWarfareTwo;

/// <summary>The jet that stays after its two others have dropped their bombs. It stands in the air over the place and shoots at whoever it sees.</summary>
[Title( "Modern Warfare 2 Harrier" ), Category( "Modern Warfare 2" ), Icon( "flight" )]
public sealed class HarrierJet : SupportCraft
{
	const float StayTime = 45, From = 15000, ComeSpeed = 3500, HoverSpeed = 260, LeaveSpeed = 4000, UsualHigh = 1100, Reach = 3500, ShotGap = 0.1f, Rest = 1, Fresh = 3, TurnRate = 70, Spread = 1.6f, RocketGap = 8, RocketCare = 400;
	const int Burst = 25;

	enum Phase { In, Hover, Out }
	[Sync( SyncFlags.FromHost )] public bool IsAxis { get; set; }
	[Sync( SyncFlags.FromHost )] bool Smokes { get; set; }

	Phase _phase;
	Vector3 _post, _goal, _moves;
	TimeUntil _stays, _nextMove, _nextLook, _nextShot, _nextRocket;
	int _shots = Burst;
	float _yaw;
	GameObject _target;
	SkinnedModelRenderer _body;
	SoundHandle _loop;
	bool _smoked;

	internal override bool CanBeLocked => true;
	protected override float Health => 1000;
	protected override float BulletShare => 0.5f;
	protected override (string, int) Prize => ("SPLASHES_DESTROYED_HARRIER", 200);
	internal override string MapPicture( bool own ) => own ? "hud_minimap_harrier_green" : "hud_minimap_harrier_red";
	private protected override (string, string) Report => ("weap_harrier_turret", "muzzleflashes/heavy");

	internal static void Call( Scene scene, Guid owner, bool axis, Vector3 at, Vector3 way, float? high, float wait, int life )
	{
		var post = at.WithZ( MathF.Max( high ?? 0, at.z + UsualHigh ) );
		Make<HarrierJet>( scene, "Harrier", Streak.Harrier, owner, life, new Transform( post - way * (From + ComeSpeed * wait), Rotation.LookAt( way ) ), "harrier_20mm_mp", x => (x.IsAxis, x._post, x._goal, x._yaw, x._stays, x._nextRocket) = (axis, post, post, way.EulerAngles.yaw, StayTime + wait + From / ComeSpeed, 12) );
	}

	internal override void Leave()
	{
		if ( _phase == Phase.Out ) return;
		(_phase, _goal) = (Phase.Out, WorldPosition + Rotation.FromYaw( _yaw ).Forward * 22000 + Vector3.Up * 4000);
		TellLeave();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void TellLeave() => Sounds?.PlayAt( "harrier_fly_away", WorldPosition );

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( _stays ) Leave();
		float far = _goal.Distance( WorldPosition ), speed = _phase switch { Phase.In => MathF.Min( ComeSpeed, MathF.Max( 150, far * 0.9f ) ), Phase.Hover => MathF.Min( HoverSpeed, far * 0.7f ), _ => LeaveSpeed };
		_moves = Vector3.Lerp( _moves, (_goal - WorldPosition).Normal * speed, MathF.Min( 1, Time.Delta * (_phase == Phase.Out ? 0.7f : 2.5f) ) );
		WorldPosition += _moves * Time.Delta;
		if ( _phase == Phase.Out && far < 2000 )
		{
			GameObject.Destroy();
			return;
		}
		if ( _phase == Phase.In && far < 200 ) (_phase, _nextMove) = (Phase.Hover, 3);
		if ( _phase == Phase.Hover && _nextMove )
		{
			// It never stands still for long
			var goal = _post + Vector3.Random.WithZ( 0 ) * 700;
			if ( !Scene.Trace.Ray( WorldPosition, goal ).Radius( 150 ).WithTag( MapFiller.LevelTag ).Run().Hit ) _goal = goal;
			_nextMove = Game.Random.Float( 3, 6 );
		}
		float aim = _phase == Phase.Hover && _target.IsValid() ? (_target.WorldPosition - WorldPosition).EulerAngles.yaw : _phase == Phase.Hover ? _yaw : _moves.EulerAngles.yaw;
		_yaw += Math.Clamp( MathX.DeltaDegrees( _yaw, aim ), -TurnRate * Time.Delta, TurnRate * Time.Delta );
		var lean = Rotation.FromYaw( _yaw ).Inverse * _moves;
		WorldRotation = Rotation.Slerp( WorldRotation, new Angles( _phase == Phase.Out ? -12 : 0, _yaw, Math.Clamp( -lean.y * 0.03f, -14, 14 ) ).ToRotation(), Time.Delta * 3 );
		if ( _phase == Phase.Hover ) Fight();
	}

	void Fight()
	{
		if ( Match.Current is not { } match || Match.IsFrozen ) return;
		if ( _nextLook )
		{
			_nextLook = 0.3f;
			_target = match.PreyOf( Owner, WorldPosition, Reach, Fresh ).Where( x => Sees( x.At ) ).OrderBy( x => x.At.Distance( WorldPosition ) ).FirstOrDefault().Thing;
			// Helicopters are worth a missile
			if ( _nextRocket && Scene.GetAllComponents<Helicopter>().FirstOrDefault( x => x.IsUp && match.AreFoes( x.Owner, Owner ) ) is { } heli && Sees( heli.WorldPosition + Vector3.Down * 60 ) )
			{
				_nextRocket = RocketGap;
				if ( !heli.TakesFlare() ) SupportRound.Launch( Scene, "harrier_ffar_mp", WorldPosition + Vector3.Down * 40, (heli.WorldPosition + Vector3.Down * 60 - WorldPosition).Normal, match.BodyOf( Owner ), GameObject, Kind, Life );
			}
		}
		if ( !_target.IsValid() || !_nextShot ) return;
		_nextShot = ShotGap;
		if ( --_shots <= 0 ) (_shots, _nextShot) = (Burst, Rest);
		var at = _target.WorldPosition + Vector3.Up * 36;
		Shoot( "harrier_20mm_mp", BoneOf( _body, "tag_flash", new Transform( WorldTransform.PointToWorld( new Vector3( 172, 0, -2 ) ) ) ).Position, at, Spread );
	}

	bool Sees( Vector3 at ) => !Scene.Trace.Ray( WorldPosition + Vector3.Down * 60, at ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run().Hit;

	protected override void Hurt( GameObject by ) => Smokes = Taken > Health / 2;

	protected override void Fall()
	{
		Blow( "explosions/aerial_explosion_harrier", "harrier_jet_crash", WorldPosition );
		GameObject.Destroy();
	}

	protected override void OnStart()
	{
		_ = show();
		async Task show()
		{
			_body = await Appear( IsAxis ? "vehicle_av8b_harrier_jet_opfor_mp" : "vehicle_av8b_harrier_jet_mp" );
			if ( !this.IsValid() ) return;
			foreach ( var bone in new[] { "tag_engine_left", "tag_engine_right", "tag_engine_left2", "tag_engine_right2" } )
				EffectSystem.PlayOn( Scene, "fire/jet_afterburner_harrier", () => !this.IsValid() ? null : BoneOf( _body, bone, WorldTransform ) );
		}
	}

	protected override void OnUpdate()
	{
		if ( Sounds is not { } sounds ) return;
		_loop ??= sounds.StartAt( sounds.FirstOf( "harrier_engine_high", "harrier_idle_high" ), WorldPosition );
		if ( _loop.IsValid() ) _loop.Position = WorldPosition;
		if ( !Smokes || _smoked ) return;
		_smoked = true;
		EffectSystem.PlayOn( Scene, "fire/jet_afterburner_harrier_damaged", () => !this.IsValid() ? null : BoneOf( _body, "tag_engine_left", WorldTransform ) );
	}

	protected override void OnDestroy() => _loop?.Stop( 0.5f );
}
