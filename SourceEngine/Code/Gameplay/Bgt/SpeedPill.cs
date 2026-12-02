namespace Source1.Bgt;

public sealed class SpeedPill : Pill
{
	protected override void Apply( GameObject target ) => Activate<SpeedBoost>( target );
}

[Hide]
public sealed class SpeedBoost : PillEffect
{
	Vector2? _original;
	GameObject _dust;
	SoundHandle _loop;
	bool _running;
	float _lastSpeed;
	TimeUntil _nextDash, _nextSkid;

	protected override void OnUpdate()
	{
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() ) return;
		if ( Expires <= 0 )
		{
			if ( _original.HasValue ) { Restore( player ); Play( "Stop" ); }
			return;
		}
		if ( !_original.HasValue )
		{
			_original = new( player.WalkSpeed, player.RunSpeed );
			player.WalkSpeed = 100;
			player.RunSpeed = 400;
			if ( !Application.IsDedicatedServer ) _dust = MountedEffects.Attach( "speedy_dustcloud", GameObject, "bgt" );
			Play( "Use" );
		}
		if ( Application.IsDedicatedServer ) return;
		var running = player.WishVelocity.WithZ( 0 ).Length > player.WalkSpeed;
		if ( running && !_running )
		{
			if ( _nextDash <= 0 ) { Play( "Dash" ); _nextDash = 1.25f; }
			_loop = Play( "Use_Loop" );
		}
		if ( !running && _running )
		{
			_loop?.Stop();
			if ( _lastSpeed >= 390 && _nextSkid <= 0 ) { Play( "Skid" ); _nextSkid = 1.25f; }
		}
		_running = running;
		_lastSpeed = player.Velocity.WithZ( 0 ).Length;
	}

	SoundHandle Play( string suffix ) => !Application.IsDedicatedServer && Sounds.Sound( $"Aid_SpeedBoost.{suffix}", "bgt" ) is { } sound
		? GameObject.PlaySound( sound ) : null;

	protected override void OnDisabled() => Restore( GetComponent<PlayerController>() );

	void Restore( PlayerController player )
	{
		if ( _original is { } speeds && player.IsValid() )
		{
			if ( player.WalkSpeed == 100 ) player.WalkSpeed = speeds.x;
			if ( player.RunSpeed == 400 ) player.RunSpeed = speeds.y;
		}
		_original = null;
		_loop?.Stop();
		_loop = null;
		_dust?.Destroy();
		_dust = null;
		_running = false;
	}
}
