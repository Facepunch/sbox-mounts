using System;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's viewmodel sway and bob, as client.dll does them: the weapon settings fill a hip set and a _zoomed
/// set; each frame the viewmodel updates a sway state and turns the gun about its SWAY_ROTATE attachment by it. The zoomed set is used as soon as the gun is aimed at all.
/// <list type="bullet">
/// <item>Bob, on the ground only: the phase runs at RemapValClamped( local horizontal speed, bob_min_speed, bob_max_speed )
/// seconds per second through two bob_cycle_times; vertical is sin over one cycle, horizontal sin over two. Off the ground or
/// still, the phase settles to the nearest rest point. Every output eases by exp(-bob_gain dt).</item>
/// <item>Sway: velocity in the view's frame times dt drives the sway_move_* offsets (forward/back, left/right, up/down by
/// sign), and the view's angular speed averaged over five frames times dt drives sway_turn_*. The sum is clamped to
/// sway_min/max_*, and the state eases to it by exp(-sway_translate_gain dt) and exp(-sway_rotate_gain dt).</item>
/// <item>The gun turns by sway plus bob angles about the pivot, then moves by sway plus bob offsets in its own frame.</item>
/// </list>
/// </summary>
internal sealed class ViewModelSway
{
	/// <summary>A sway set: the script's keys in client.dll's struct order (offsets 0x50 to 0x19c after the attachment name).</summary>
	public sealed class Settings
	{
		static readonly string[] Directions = ["move_forward", "move_back", "move_left", "move_right", "move_up", "move_down", "turn_left", "turn_right", "turn_up", "turn_down"];

		public static readonly string[] Keys =
		[
			"sway_rotate_attach_blend_time", "sway_min_x", "sway_min_y", "sway_min_z", "sway_max_x", "sway_max_y", "sway_max_z",
			"sway_min_pitch", "sway_min_yaw", "sway_min_roll", "sway_max_pitch", "sway_max_yaw", "sway_max_roll",
			"sway_translate_gain", "sway_rotate_gain", "bob_cycle_time", "bob_min_speed", "bob_max_speed", "bob_vert_dist", "bob_horz_dist",
			"bob_pitch", "bob_yaw", "bob_roll", "bob_gain",
			.. Directions.SelectMany( d => new[] { "translate_x", "translate_y", "translate_z", "rotate_pitch", "rotate_yaw", "rotate_roll" }.Select( a => $"sway_{d}_{a}" ) ),
		];

		public string Attach { get; init; }
		readonly float[] _values = new float[Keys.Length];

		/// <summary>A value by its client.dll struct offset, as the update reads them.</summary>
		public float this[int offset] => _values[(offset - 0x50) / 4];

		/// <summary>The set with the <paramref name="suffix"/> ("" or "_zoomed"); unset keys take client.dll's defaults.</summary>
		public static Settings Read( Func<string, string> text, Func<string, float?> number, string suffix )
		{
			var settings = new Settings { Attach = text( "sway_rotate_attach" + suffix ) };
			for ( var i = 0; i < Keys.Length; i++ )
				settings._values[i] = number( Keys[i] + suffix ) ?? Keys[i] switch
				{
					"sway_translate_gain" or "sway_rotate_gain" => suffix.Length == 0 ? 12 : 24,
					"bob_min_speed" => 0.1f,
					"bob_max_speed" => 0.2f,
					"bob_gain" => 12,
					_ => 0,
				};
			return settings;
		}
	}

	Vector3 _translation, _bobTranslation;
	Angles _angles, _bobAngles;
	float _phase, _verticalSine, _horizontalSine, _vertical, _horizontal;
	Angles? _previous;
	readonly Vector2[] _turnRates = new Vector2[5];
	readonly float[] _target = new float[6];
	int _turnIndex;
	float _pivotBlend = -1;

	/// <summary>Advances the state by a frame; <paramref name="zoom"/> is how far the gun is aimed.</summary>
	public void Update( Settings hip, Settings zoomed, bool enableZoomed, float dt, Vector3 velocity, Angles eyes, bool onGround, float zoom )
	{
		var s = zoom > 0 && enableZoomed ? zoomed : hip;
		var local = eyes.ToRotation().Inverse * velocity;
		float Ease( float gain ) => MathF.Exp( -gain * dt );

		// Bob.
		var cycle = s[0x8c];
		float verticalSine = 0, horizontalSine = 0, vertical = 0, horizontal = 0;
		var moving = false;
		if ( onGround && cycle > 0 )
		{
			var speed = RemapClamped( MathF.Sqrt( local.x * local.x + local.y * local.y ), s[0x90], s[0x94] );
			if ( speed > 0 )
			{
				moving = true;
				_phase = (speed * dt + _phase) % (cycle * 2);
				verticalSine = MathF.Sin( _phase % cycle * MathF.Tau / cycle );
				horizontalSine = MathF.Sin( _phase * MathF.Tau / (cycle * 2) );
				vertical = verticalSine * s[0x98];
				horizontal = horizontalSine * s[0x9c];
			}
		}
		if ( !moving )
		{
			var rest = _phase > cycle * 1.5f ? cycle * 2 : _phase < cycle * 0.5f ? 0 : cycle;
			var e = Ease( s[0xac] );
			_phase = (1 - e) * rest + e * _phase;
		}
		var bob = Ease( s[0xac] );
		_verticalSine = (1 - bob) * verticalSine + bob * _verticalSine;
		_horizontalSine = (1 - bob) * horizontalSine + bob * _horizontalSine;
		_vertical = (1 - bob) * vertical + bob * _vertical;
		_horizontal = (1 - bob) * horizontal + bob * _horizontal;
		_bobTranslation = new Vector3( 0, _horizontal, _vertical );
		_bobAngles = new Angles( _verticalSine * s[0xa0], _horizontalSine * s[0xa4], _horizontalSine * s[0xa8] );

		// Sway from movement: each axis picks its direction's six coefficients by its sign.
		var target = _target;
		Array.Clear( target );
		void Add( float amount, int positive, int negative )
		{
			var at = amount < 0 ? negative : positive;
			for ( var i = 0; i < 6; i++ ) target[i] += MathF.Abs( amount ) * s[at + i * 4];
		}
		Add( local.x * dt, 0xb0, 0xc8 );
		Add( local.y * dt, 0xe0, 0xf8 );
		Add( local.z * dt, 0x110, 0x128 );

		// Sway from turning: degrees per second over the last five frames, times the frame.
		var previous = _previous ?? eyes;
		_previous = eyes;
		var inverse = dt > 0 ? 1 / dt : 0;
		_turnIndex = (_turnIndex + 1) % _turnRates.Length;
		_turnRates[_turnIndex] = new Vector2( AngleDiff( eyes.pitch, previous.pitch ), AngleDiff( eyes.yaw, previous.yaw ) ) * inverse;
		var rate = Vector2.Zero;
		foreach ( var r in _turnRates ) rate += r * 0.2f;
		Add( rate.x * dt, 0x188, 0x170 );
		Add( rate.y * dt, 0x140, 0x158 );

		var translation = new Vector3( Clamp( target[0], s[0x54], s[0x60] ), Clamp( target[1], s[0x58], s[0x64] ), Clamp( target[2], s[0x5c], s[0x68] ) );
		var angles = new Angles( Clamp( Angles.NormalizeAngle( target[3] ), s[0x6c], s[0x78] ), Clamp( Angles.NormalizeAngle( target[4] ), s[0x70], s[0x7c] ),
			Clamp( Angles.NormalizeAngle( target[5] ), s[0x74], s[0x80] ) );
		var move = Ease( s[0x84] );
		_translation = (1 - move) * translation + move * _translation;
		var turn = 1 - Ease( s[0x88] );
		_angles = new Angles( _angles.pitch + AngleDiff( angles.pitch, _angles.pitch ) * turn, _angles.yaw + AngleDiff( angles.yaw, _angles.yaw ) * turn,
			_angles.roll + AngleDiff( angles.roll, _angles.roll ) * turn );

		// Aimed, the state is held within the limits blended from the hip's to the zoomed set's over the first 5% of the aim.
		if ( enableZoomed )
		{
			var z = Math.Clamp( zoom * 20, 0, 1 );
			float Limit( float value, int min, int max ) => Clamp( value, MathX.Lerp( hip[min], zoomed[min], z ), MathX.Lerp( hip[max], zoomed[max], z ) );
			_angles = new Angles( Limit( _angles.pitch, 0x6c, 0x78 ), Limit( _angles.yaw, 0x70, 0x7c ), Limit( _angles.roll, 0x74, 0x80 ) );
		}
	}

	/// <summary>The viewmodel's offset in its own frame: the sway and bob turn about <paramref name="pivot"/>, then move it.</summary>
	public Transform Offset( Transform pivot )
	{
		var rotation = pivot.Rotation * (_angles + _bobAngles).ToRotation() * pivot.Rotation.Inverse;
		return new Transform( pivot.Position - rotation * pivot.Position + _translation + _bobTranslation, rotation );
	}

	/// <summary>
	/// The pivot: the hip SWAY_ROTATE attachment, blending to the zoomed one at 1 / sway_rotate_attach_blend_time(_zoomed) per
	/// second while aimed. A missing attachment pivots at the viewmodel's origin.
	/// </summary>
	public Transform Pivot( Settings hip, Settings zoomed, bool aimed, float dt, Transform? hipAttachment, Transform? zoomedAttachment )
	{
		var target = aimed ? 1f : 0f;
		var time = aimed ? zoomed[0x50] : hip[0x50];
		_pivotBlend = _pivotBlend < 0 || time <= 0 ? target : Math.Clamp( _pivotBlend + MathF.Sign( target - _pivotBlend ) * dt / time, 0, 1 );
		var from = hipAttachment ?? Transform.Zero;
		var to = zoomedAttachment ?? Transform.Zero;
		return new Transform( Vector3.Lerp( from.Position, to.Position, _pivotBlend ), Rotation.Slerp( from.Rotation, to.Rotation, _pivotBlend ) );
	}

	static float AngleDiff( float to, float from ) => Angles.NormalizeAngle( to - from );

	/// <summary>Raised to the minimum, then lowered to the maximum, in client.dll's order (no throw when they cross).</summary>
	static float Clamp( float value, float min, float max ) => MathF.Min( MathF.Max( value, min ), max );

	/// <summary>RemapValClamped( value, low, high, 0, 1 ).</summary>
	static float RemapClamped( float value, float low, float high ) => low == high ? (value >= high ? 1 : 0) : Math.Clamp( (value - low) / (high - low), 0, 1 );
}
