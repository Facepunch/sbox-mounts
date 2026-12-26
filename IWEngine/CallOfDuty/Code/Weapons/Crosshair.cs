namespace CallOfDuty;

/// <summary>What the game draws in the middle of the screen.</summary>
static class Crosshair
{
	/// <summary>The game's screen is this high, whatever its real size is.</summary>
	const float ScreenHeight = 480;

	static readonly Dictionary<(string, bool, bool), Texture> _turned = [];

	/// <summary>A picture the other way around, as the game only has one of its sides.</summary>
	public static Texture Turned( string picture, bool right, bool low, bool aside = false )
	{
		if ( _turned.TryGetValue( (picture + (aside ? "|" : ""), right, low), out var known ) && known.IsValid() ) return known;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true } mount || mount.ReadPicture( picture ) is not { } pixels ) return null;
		var data = Formats.TextureDecoder.ToRgba( pixels );
		var (w, h) = (pixels.Width, pixels.Height);
		var into = new byte[data.Length];
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
			{
				var (fromX, fromY) = (right ? w - 1 - x : x, low ? h - 1 - y : y);
				if ( aside && w == h ) (fromX, fromY) = (fromY, fromX);
				data.AsSpan( (fromY * w + fromX) * 4, 4 ).CopyTo( into.AsSpan( (y * w + x) * 4 ) );
			}
		return _turned[(picture + (aside ? "|" : ""), right, low)] = Texture.Create( w, h ).WithName( $"cod_turned_{picture}_{right}_{low}_{aside}" ).WithData<byte>( into ).Finish();
	}

	/// <param name="spread">How far from the middle shots can go, in degrees.</param>
	public static void Draw( Painter painter, Vector2 middle, GunKind kind, float spread, CameraComponent camera )
	{
		var gun = kind.Weapon;
		float unit = painter.Bounds.Height / ScreenHeight;
		if ( gun["reticleCenter"] is { } center && HudPicture.Load( center ) is { IsValid: true } dot )
		{
			float size = gun.Number( "reticleCenterSize", 32 ) * unit;
			painter.Texture( dot, new Rect( middle.x - size / 2, middle.y - size / 2, size, size ), Color.White );
		}
		if ( gun["reticleSide"] is not { } side || !camera.IsValid() ) return;
		float length = gun.Number( "reticleSideSize", 8 ) * unit, tall = painter.Bounds.Height / 2;
		float view = camera.FovAxis == CameraComponent.Axis.Vertical ? Held.HalfTan( camera.FieldOfView ) : Held.HalfTan( camera.FieldOfView ) * painter.Bounds.Height / painter.Bounds.Width;
		float far = MathF.Max( gun.Number( "reticleMinOfs" ) * unit, MathF.Tan( spread.DegreeToRadian() ) / view * tall );
		for ( int i = 0; i < 4; i++ )
		{
			// The picture is the one on the right... of which the others are turned copies
			var (way, aside, flip) = i switch { 0 => (new Vector2( 0, -1 ), false, false), 1 => (new Vector2( 0, 1 ), false, true), 2 => (new Vector2( -1, 0 ), true, false), _ => (new Vector2( 1, 0 ), true, true) };
			if ( Turned( side, aside && flip, !aside && flip, aside ) is not { } line ) return;
			var at = middle + way * (far + length / 2);
			painter.Texture( line, new Rect( at.x - length / 2, at.y - length / 2, length, length ), Color.White );
		}
	}

	/// <summary>The lines in a scope, which the game draws by itself.</summary>
	public static void DrawScopeLines( Painter painter, Vector2 middle, float half, string kind )
	{
		painter.Fill = Color.Black;
		float thin = MathF.Max( 1, half / 300 ), thick = MathF.Max( 3, half / 60 );
		if ( kind.Equals( "Springfield", StringComparison.OrdinalIgnoreCase ) )
		{
			painter.Rect( new Rect( middle.x + (-half), middle.y + (-thin / 2), half * 2, thin ) );
			painter.Rect( new Rect( middle.x + (-thin / 2), middle.y + (-half), thin, half * 2 ) );
			return;
		}
		// The german one has a post and two bars
		painter.Rect( new Rect( middle.x + (-half), middle.y + (-thick / 2), half * 0.8f, thick ) );
		painter.Rect( new Rect( middle.x + (half * 0.2f), middle.y + (-thick / 2), half * 0.8f, thick ) );
		painter.Rect( new Rect( middle.x + (-thick / 2), middle.y + (0), thick, half ) );
	}
}
