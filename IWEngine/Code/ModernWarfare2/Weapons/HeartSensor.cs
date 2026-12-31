namespace IWEngine.ModernWarfare2;

/// <summary>
/// What's on the screen of a heartbeat sensor: a wave goes out from its holder again and again, and whoever it
/// passes shows up as a dot that fades. The game draws it over the gun, here it's painted onto the screen itself.
/// </summary>
sealed class HeartSensor : IDisposable
{
	const string Screen = "mc/mtl_motion_tracker_screen", Grid = "motiontracker3d_bg", Wave = "motiontracker3d_sweep", Foe = "motiontracker3d_ping_enemy_mp", Friend = "motiontracker3d_ping_friendly_mp";
	const int Wide = 512, High = 256;
	/// <summary>The part of the texture that the models show between the corners of their screens, in pixels.</summary>
	static Rect Shown => new( 28.5f, 28.6f, 220.6f, 186.5f );
	/// <summary>Where its holder is in it, how far from there the outer line is, and how much narrower the pixels are than they are high.</summary>
	const float MiddleX = 138.8f, MiddleY = 188.9f, Reach = 134, Squeeze = 0.874f;
	/// <summary>How far away the outer line is, how long the wave takes to get there with the pause after it, and how long dots stay.</summary>
	const float Range = 1600, WaveTime = 1, Pause = 1, FadeTime = 2, PaintTime = 1 / 20f;
	const float DotSize = 9;

	readonly Material _material;
	readonly Texture _usual, _texture;
	readonly Color32[] _base = new Color32[Wide * High], _pixels = new Color32[Wide * High];
	readonly Picture _wave, _foe, _friend;
	readonly Dictionary<GameObject, (Vector3 At, bool IsFoe, float Since)> _dots = [];
	float _time, _nextPaint;

	/// <summary>One of the game's pictures.</summary>
	sealed class Picture
	{
		readonly int _wide, _high;
		readonly Color32[] _data;

		public Picture( GameMount mount, string name )
		{
			using var texture = mount.FindMaterial( name ) is { } material ? mount.Materials.LoadImage( material, $"sensor_{name}" ) : null;
			(_wide, _high, _data) = texture is null ? (1, 1, [default]) : (texture.Width, texture.Height, texture.GetPixels());
		}

		/// <param name="x">How far to the right, from 0 to 1.</param>
		/// <param name="y">How far down.</param>
		public Color32 At( float x, float y ) => x < 0 || y < 0 || x >= 1 || y >= 1 ? default : _data[(int)(y * _high) * _wide + (int)(x * _wide)];
	}

	HeartSensor( GameMount mount, Material material )
	{
		_material = material;
		_usual = material.GetTexture( "g_tColor" );
		var (back, grid) = (new Picture( mount, Screen ), new Picture( mount, Grid ));
		(_wave, _foe, _friend) = (new( mount, Wave ), new( mount, Foe ), new( mount, Friend ));
		for ( int i = 0; i < _base.Length; i++ )
		{
			float x = (i % Wide + 0.5f) / Wide, y = (i / Wide + 0.5f) / High;
			_base[i] = Over( back.At( x, y ), grid.At( Math.Clamp( (x * Wide - Shown.Left) / Shown.Width, 0, 0.999f ), Math.Clamp( (y * High - Shown.Top) / Shown.Height, 0, 0.999f ) ), 1 );
		}
		_texture = Texture.Create( Wide, High ).WithName( "heartbeat_sensor" ).WithDynamicUsage().Finish();
		Paint();
		_material.Set( "g_tColor", _texture );
		// It shines by itself, and no light from around falls on it
		_material.Set( "g_flMetalness", 1f );
	}

	/// <returns>Null when the gun has none.</returns>
	public static HeartSensor For( GameMount mount, GunKind kind ) => kind.HasSensor && mount?.FindMaterial( Screen ) is { } screen ? new( mount, mount.Materials.Get( screen ) ) : null;

	/// <param name="heard">Everyone whose heart it can hear.</param>
	public void Update( Transform eye, IEnumerable<(GameObject Thing, bool IsFoe)> heard )
	{
		const float Round = WaveTime + Pause;
		float before = _time % Round / WaveTime * Range, now = before + Time.Delta / WaveTime * Range;
		_time += Time.Delta;
		foreach ( var (thing, isFoe) in heard )
			if ( thing.WorldPosition.WithZ( 0 ).Distance( eye.Position.WithZ( 0 ) ) is var away && away <= Range && away >= before && away < now ) _dots[thing] = (thing.WorldPosition, isFoe, _time);
		foreach ( var gone in _dots.Where( x => _time - x.Value.Since > FadeTime ).Select( x => x.Key ).ToArray() ) _dots.Remove( gone );
		if ( _time < _nextPaint ) return;
		_nextPaint = _time + PaintTime;
		Array.Copy( _base, _pixels, _base.Length );
		DrawWave( _time % Round / WaveTime * Reach );
		var turned = Rotation.FromYaw( eye.Rotation.Yaw() ).Inverse;
		foreach ( var (at, isFoe, since) in _dots.Values )
		{
			var spot = turned * (at - eye.Position) * (Reach / Range);
			DrawDot( isFoe ? _foe : _friend, MiddleX - spot.y * Squeeze, MiddleY - spot.x, 1 - (_time - since) / FadeTime );
		}
		Paint();
	}

	void Paint() => _texture.Update( _time > 0 ? _pixels : _base );

	void DrawWave( float reach )
	{
		if ( reach is < 2 or > Reach ) return;
		for ( int y = Math.Max( 0, (int)(MiddleY - reach) ); y < MiddleY; y++ )
			for ( int x = Math.Max( 0, (int)(MiddleX - reach * Squeeze) ); x < Math.Min( Wide, MiddleX + reach * Squeeze ); x++ )
				Add( x, y, _wave.At( 0.5f + (x + 0.5f - MiddleX) / (2 * reach * Squeeze), 1 - (MiddleY - y) / reach ), 1 );
	}

	void DrawDot( Picture picture, float left, float top, float share )
	{
		for ( int y = Math.Max( 0, (int)(top - DotSize) ); y < Math.Min( High, top + DotSize ); y++ )
			for ( int x = Math.Max( 0, (int)(left - DotSize * Squeeze) ); x < Math.Min( Wide, left + DotSize * Squeeze ); x++ )
				Add( x, y, picture.At( (x + 0.5f - left) / (2 * DotSize * Squeeze) + 0.5f, (y + 0.5f - top + DotSize) / (2 * DotSize) ), share );
	}

	void Add( int x, int y, Color32 color, float share ) => _pixels[y * Wide + x] = Over( _pixels[y * Wide + x], color, share );

	static Color32 Over( Color32 below, Color32 above, float share )
	{
		share *= above.a / 255f;
		byte mix( byte one, byte other ) => (byte)(one + (other - one) * share);
		return new( mix( below.r, above.r ), mix( below.g, above.g ), mix( below.b, above.b ), 255 );
	}

	public void Dispose()
	{
		if ( _material.IsValid() && _usual.IsValid() ) _material.Set( "g_tColor", _usual );
		_texture.Dispose();
	}
}
