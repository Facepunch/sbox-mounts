namespace BlackOps2;

// Machines stay dark until someone turns on the power
public sealed partial class Machine
{
	/// <summary>The Pack-a-Punch that players build themselves has no lights.</summary>
	const string DarkUpgrader = "p6_anim_zm_buildable_pap";
	const float ShakeTime = 0.8f, ShakeAngle = 1.6f, PowerStep = 0.2f;

	/// <summary>The model with its lights on.</summary>
	string _lit;
	bool? _wasDark;
	TimeUntil _nextPower;
	TimeSince _sinceLit = 10;

	internal bool IsDark => Kind is { } kind && ZombiesMode.Current is { } mode && !mode.HasPower( kind, WorldPosition );

	/// <summary>The game's model of the same machine without its lights, if it has one.</summary>
	string DarkPath
	{
		get
		{
			if ( _lit is null || Mount is not { } mount ) return _lit;
			var name = System.IO.Path.GetFileNameWithoutExtension( _lit );
			if ( !name.EndsWith( "_on" ) ) return _lit;
			return mount.FindModel( name[..^3] ) ?? mount.FindModel( $"{name[..^3]}_off" ) ?? (Kind is { Upgrades: true } ? mount.FindModel( DarkUpgrader ) : null) ?? _lit;
		}
	}

	void TendPower()
	{
		if ( _lit is null || !Renderer.IsValid() ) return;
		if ( _sinceLit < ShakeTime ) Renderer.LocalRotation = Rotation.FromRoll( MathF.Sin( _sinceLit * 60 ) * ShakeAngle * (1 - _sinceLit / ShakeTime) );
		if ( !_nextPower ) return;
		_nextPower = PowerStep;
		bool dark = IsDark;
		if ( dark == _wasDark ) return;
		bool lights = _wasDark == true;
		_wasDark = dark;
		_ = Show( dark ? DarkPath : _lit );
		if ( !lights ) return;
		_sinceLit = 0;
		Mount?.Sounds?.Play( "zmb_perks_power_on", GameObject, Vector3.Up * 50 );
	}
}
