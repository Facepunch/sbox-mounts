namespace IWEngine.ModernWarfare2;

/// <summary>Circles high over the map and tells one side where the other is, or keeps the other from knowing.</summary>
[Title( "Modern Warfare 2 UAV" ), Category( "Modern Warfare 2" ), Icon( "radar" )]
public sealed class SpyPlane : SupportCraft
{
	const float FlyTime = 30, Around = 60;

	[Sync( SyncFlags.FromHost )] public bool Jams { get; set; }
	TimeSince _age = 0;
	Vector3 _middle;
	float _start, _high, _far;
	SoundHandle _hum;

	internal override bool CanBeLocked => true;
	protected override float Health => 100;
	protected override (string, int) Prize => (Jams ? "SPLASHES_DESTROYED_COUNTER_UAV" : "SPLASHES_DESTROYED_UAV", 50);

	internal static bool Call( Scene scene, Guid owner, bool jams, Vector3 middle )
	{
		// Far enough to be small, but not so far that nobody could hit it
		var plane = Make<SpyPlane>( scene, jams ? "Counter-UAV" : "UAV", jams ? Streak.CounterUav : Streak.Uav, owner, 0, new Transform( middle + Vector3.Up * 4000 ), null, x => (x.Jams, x._middle, x._start, x._high, x._far) = (jams, middle, Game.Random.Float( 360 ), Game.Random.Float( 3000, 4500 ), Game.Random.Float( 4000, 5500 )) );
		plane.Fly();
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( _age > FlyTime ) Leave();
		else Fly();
	}

	void Fly()
	{
		float turn = _start + _age / Around * 360;
		WorldTransform = new Transform( _middle + Rotation.FromYaw( turn ).Forward * _far + Vector3.Up * _high, new Angles( 0, turn + 90, -10 ).ToRotation() );
	}

	internal override void Leave()
	{
		Match.Current?.Expired( this );
		GameObject.Destroy();
	}

	protected override void Fall()
	{
		Blow( "explosions/helicopter_explosion_cobra_low", "cobra_helicopter_crash", WorldPosition );
		Leave();
	}

	protected override void OnStart() => _ = Appear( "vehicle_uav_static_mp" );

	protected override void OnUpdate()
	{
		_hum ??= Sounds?.StartAt( "uav_engine_loop", WorldPosition );
		if ( _hum.IsValid() ) _hum.Position = WorldPosition;
	}

	protected override void OnDestroy() => _hum?.Stop( 0.5f );
}
