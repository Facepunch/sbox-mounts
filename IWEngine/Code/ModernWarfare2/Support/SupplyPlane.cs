namespace IWEngine.ModernWarfare2;

/// <summary>Brings crates: a little helicopter with one, or a large plane with four.</summary>
[Title( "Modern Warfare 2 Airdrop" ), Category( "Modern Warfare 2" ), Icon( "flight" )]
public sealed class SupplyPlane : SupportCraft
{
	internal const int Most = 3;
	const float HeliFrom = 9000, HeliSpeed = 1320, HeliAway = 2640, HeliHigh = 1000, PlaneFrom = 16000, PlaneSpeed = 3000, PlaneHigh = 2000, DropGap = 0.35f, DropWait = 0.4f;

	Vector3 _spot, _way, _moves;
	float _yaw;
	int _left;
	bool _dropped;
	TimeUntil _next = 0;
	GameObject _load;
	SkinnedModelRenderer _body;
	SoundHandle _loop;
	float _rotor;

	bool IsBig => Kind == Streak.MegaAirdrop;
	protected override float Health => IsBig ? 4000 : 500;
	protected override float BulletShare => 0.5f;
	internal override string MapPicture( bool own ) => IsBig ? own ? "compass_objpoint_c130_friendly" : "compass_objpoint_c130_enemy" : own ? "compass_objpoint_littlebird_friendly" : "compass_objpoint_littlebird_busy";

	internal static bool Call( Scene scene, string kind, Guid owner, Vector3 at, SkyMarks sky )
	{
		bool big = kind == Streak.MegaAirdrop;
		float yaw = Game.Random.Float( 360 ), high = MathF.Max( at.z + (big ? PlaneHigh : HeliHigh), (sky?.StrikeHigh ?? 0) + (big ? 800 : 0) );
		var way = Rotation.FromYaw( yaw ).Forward;
		Make<SupplyPlane>( scene, "Airdrop", kind, owner, -1, new Transform( at.WithZ( high ) - way * (big ? PlaneFrom : HeliFrom), Rotation.FromYaw( yaw ) ), null, x => (x._spot, x._way, x._yaw, x._left, x._moves) = (at.WithZ( high ), way, yaw, big ? 4 : 1, way * (big ? PlaneSpeed : HeliSpeed)) );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		float ahead = Vector3.Dot( _spot - WorldPosition, _way );
		if ( !IsBig )
		{
			// It stops over the place, lets go and hurries away
			float speed = _dropped ? _next ? HeliAway : 0 : MathF.Min( HeliSpeed, MathF.Max( 40, ahead * 0.9f ) );
			_moves = _moves.LerpTo( _way * speed + (_dropped && _next ? Vector3.Up * 300 : 0), Time.Delta * 2 );
			if ( !_dropped && ahead < 30 )
			{
				Drop();
				(_dropped, _next) = (true, DropWait);
			}
		}
		else if ( _left > 0 && ahead < 600 && _next )
		{
			Drop();
			_next = DropGap;
		}
		WorldPosition += _moves * Time.Delta;
		float lean = Math.Clamp( _moves.Length * 0.008f, 0, 14 );
		WorldRotation = Rotation.Slerp( WorldRotation, new Angles( IsBig ? 0 : lean, _yaw, 0 ).ToRotation(), Time.Delta * 2 );
		if ( ahead < (IsBig ? -PlaneFrom : -HeliFrom) ) GameObject.Destroy();
	}

	void Drop()
	{
		_left--;
		SupplyCrate.Drop( Scene, Kind, Owner, WorldPosition + Vector3.Down * (IsBig ? 60 : 190), IsBig ? _moves * 0.25f + Vector3.Random.WithZ( 0 ) * 160 : Vector3.Zero, _yaw );
		LetGo();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void LetGo()
	{
		if ( _load.IsValid() ) _load.Destroy();
	}

	protected override void Fall()
	{
		if ( !IsBig && !_dropped ) Drop();
		Blow( "explosions/helicopter_explosion_cobra_low", "littlebird_helicopter_crash", WorldPosition );
		GameObject.Destroy();
	}

	protected override void OnStart()
	{
		_ = show();
		async Task show()
		{
			_body = await Appear( IsBig ? "vehicle_ac130_low_mp" : "vehicle_little_bird_armed" );
			if ( IsBig || !this.IsValid() || Application.IsDedicatedServer ) return;
			// The crate hangs under it
			_load = new GameObject( GameObject, true, "Crate" ) { LocalPosition = Vector3.Down * 190 };
			_load.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			await ShowModel( _load, SupplyCrate.ModelFor( Owner ) );
		}
	}

	protected override void OnUpdate()
	{
		if ( Sounds is not { } sounds ) return;
		_loop ??= sounds.StartAt( IsBig ? "veh_ac130_ext_dist" : "littlebird_engine_high", WorldPosition );
		if ( _loop.IsValid() ) _loop.Position = WorldPosition;
	}

	protected override void OnPreRender()
	{
		_rotor = (_rotor + Time.Delta * 1300) % 360;
		var spin = Rotation.FromRoll( _rotor );
		if ( IsBig ) Turn( _body, ("prop_l_1", spin), ("prop_l_2", spin), ("prop_r_1", spin), ("prop_r_2", spin) );
		else Turn( _body, ("main_rotor_jnt", Rotation.FromYaw( _rotor )), ("tail_rotor_jnt", Rotation.FromPitch( _rotor * 1.7f )) );
	}

	protected override void OnDestroy() => _loop?.Stop( 0.5f );
}
