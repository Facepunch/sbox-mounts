using System;

namespace Source1;

/// <summary>First-person movement shared across weapon switches on the same player.</summary>
[Title( "Source Viewmodel Motion" )]
[Category( "Source 1" )]
[Alias( "Source1.SourceViewModelMotion", "SourceViewModelMotion" )]
public sealed class ViewModelMotion : Component
{
	[ConVar( "cl_wpn_sway_interp", Help = "Seconds of view angle history used for mounted weapon sway. Zero disables sway." )]
	public static float SwayDelay { get; set; } = 0.1f;

	[ConVar( "cl_wpn_sway_scale", Help = "Strength of mounted weapon sway when turning." )]
	public static float SwayScale { get; set; } = 1.5f;

	/// <summary>
	/// Bob cycle and sway delay are seconds. Bob acceleration limits the change in movement speed per second. Bob angles
	/// scales how far the bob turns the gun.
	/// </summary>
	public sealed record Settings( float BobCycle = 0.45f, float ForwardBob = 0.1f, float SideBob = 0.8f,
		float UpBob = 0.1f, float BobAcceleration = float.PositiveInfinity, float TurnSway = 1.5f,
		float SwayDelay = 0.1f, bool MirrorSway = true, float BobAngles = 1 )
	{
		internal static readonly Settings Default = new();
	}

	float _speed;
	double _lastTime = double.NaN;
	double _lastBobTime = double.NaN;
	double _phase;
	readonly Queue<(double Time, Rotation Rotation)> _history = new();
	(double Time, Rotation Rotation) _previous;

	// Keep sway samples in one coordinate system across teleports. The camera
	// can also be redirected independently of the body for a single frame.
	Rotation _basis = Rotation.Identity;
	(ulong Frame, Rotation Basis) _redirect;

	internal void Reorient( Rotation change ) => _basis = (change * _basis).Normal;
	internal void RedirectView( Rotation change ) => _redirect = (Application.FrameCount, change * _basis);

	void ApplyBob( ref CameraView eye, ref Angles angles, Vector3 velocity, double now, Settings settings )
	{
		var speed = Math.Min( velocity.WithZ( 0 ).Length, 320 );
		var elapsed = now - _lastBobTime;
		_lastBobTime = now;
		if ( elapsed >= 0 && float.IsFinite( settings.BobAcceleration ) )
		{
			var step = (float)elapsed * settings.BobAcceleration;
			speed = Math.Clamp( speed, _speed - step, _speed + step );
		}
		_speed = speed;
		if ( elapsed > 0 ) _phase = (_phase + elapsed * speed / 320) % (2 * settings.BobCycle);
		float Bob( double cycle ) => speed * 0.005f * (0.3f + 0.7f * (float)Math.Sin( Math.Tau * _phase / cycle ));
		var vertical = Bob( settings.BobCycle );
		var lateral = Bob( 2 * settings.BobCycle );
		eye.Position += eye.Rotation.Forward * (vertical * settings.ForwardBob) + Vector3.Up * (vertical * settings.UpBob)
			+ eye.Rotation.Right * (lateral * settings.SideBob);
		angles += new Angles( -vertical * 0.4f, -lateral * 0.3f, vertical * 0.5f ) * settings.BobAngles;
	}

	internal void Apply( ref CameraView eye, PlayerController owner, bool mirrored, float sway, Settings settings )
	{
		var now = Time.NowDouble;
		var angles = eye.Rotation.Angles();
		if ( settings.BobCycle > 0 && owner.Mode is not Sandbox.Movement.SitMoveMode )
			ApplyBob( ref eye, ref angles, owner.Velocity, now, settings );

		var rotation = angles.ToRotation();
		eye.Rotation = rotation;
		var delay = settings.SwayDelay * (SwayDelay / Settings.Default.SwayDelay);
		if ( delay <= 0 || !float.IsFinite( delay ) ) return;
		var basis = _redirect.Frame == Application.FrameCount ? _redirect.Basis : _basis;
		var sample = basis.Inverse * rotation;
		if ( !double.IsFinite( _lastTime ) || now < _lastTime )
		{
			_history.Clear();
			_previous = (now, sample);
		}
		if ( now != _lastTime ) _history.Enqueue( (now, sample) );
		_lastTime = now;
		var sampleTime = now - delay;
		while ( _history.TryPeek( out var entry ) && entry.Time <= sampleTime ) _previous = _history.Dequeue();
		var lagged = _previous.Rotation;
		if ( _history.TryPeek( out var next ) && next.Time > _previous.Time )
			lagged = Rotation.Slerp( lagged, next.Rotation, (float)((sampleTime - _previous.Time) / (next.Time - _previous.Time)) );

		// Near vertical, two nearly identical views can have opposite yaw.
		// Measure the facing direction in the earlier view's local axes.
		var facing = lagged.Inverse * sample.Forward;
		if ( mirrored && settings.MirrorSway ) facing = facing.WithY( -facing.y );
		if ( float.IsFinite( SwayScale ) )
			eye.Position += rotation * ((Vector3.Forward - facing) * (settings.TurnSway * (SwayScale / Settings.Default.TurnSway) * sway));
	}
}
