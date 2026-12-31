namespace IWEngine.WorldAtWar;

/// <summary>
/// What being teleported looks like to whoever is. The kinds and their times are the original's, the colors are close
/// to its own, which the engine can't use as they are.
/// </summary>
sealed class TripSight
{
	enum Kind { Zoom, Blast, Shock, Grey, Red, Flashes, Flare }
	public const int Kinds = 7;
	/// <summary>The one that electricity has as well.</summary>
	public const int Jolt = (int)Kind.Shock;
	/// <summary>And the one for a blow to the head.</summary>
	public const int Daze = (int)Kind.Blast;

	const float ZoomTime = 0.5f, ZoomFrom = 30f / 65, ShockTime = 4, FadeIn = 0.4f, Stays = 1.25f, FadeOut = 1, FlashTime = 0.4f, FlashFade = 5;

	Kind? _kind;
	RealTimeSince _since;
	ColorAdjustments _colors;
	Blur _blur;
	ChromaticAberration _split;

	/// <summary>How red everything is, from 0 to 1. The HUD draws it.</summary>
	public float Redness { get; private set; }

	public void Begin( int kind ) => (_kind, _since) = ((Kind)kind, 0);

	/// <param name="near">How close someone on a pad is to leaving, from 0 to 1.</param>
	public void Update( CameraComponent camera, float near )
	{
		if ( _kind is null && near <= 0 )
		{
			Clear();
			return;
		}
		if ( !_colors.IsValid() || _colors.GameObject != camera.GameObject )
		{
			Clear();
			_colors = Add<ColorAdjustments>( camera );
			_blur = Add<Blur>( camera );
			_split = Add<ChromaticAberration>( camera );
		}
		float t = _since, blur = 0, split = 0, red = 0;
		var look = (Saturation: 1f, Hue: 0f, Brightness: 1f, Contrast: 1f, Share: 0f);
		if ( near > 0 )
		{
			// Flickers more and more
			float flicker = near * (0.6f + 0.4f * MathF.Sin( RealTime.Now * 47 ) * MathF.Sin( RealTime.Now * 31 ));
			look = (1 - near * 0.7f, 0, 1 + near * near * 3 * flicker, 1 + 0.4f * near, 1);
			split = flicker;
			blur = near * near * 0.15f;
		}
		else if ( _kind is { } kind )
		{
			float slow = MathF.Min( MathF.Min( 1, t / FadeIn ), Math.Clamp( (FadeIn + Stays + FadeOut - t) / FadeOut, 0, 1 ) );
			float wear = Math.Clamp( 1 - t / ShockTime, 0, 1 );
			bool done = false;
			switch ( kind )
			{
				case Kind.Zoom:
					camera.FieldOfView *= ZoomFrom + (1 - ZoomFrom) * MathF.Min( 1, t / ZoomTime );
					done = t > ZoomTime;
					break;
				case Kind.Blast:
					blur = wear * 0.35f;
					look = (1 - wear * 0.5f, 0, 1, 1, 1);
					done = wear <= 0;
					break;
				case Kind.Shock:
					split = wear * (0.6f + 0.4f * MathF.Sin( t * 40 ));
					look = (1 - wear * 0.4f, 0, 1 + wear * 0.5f * MathF.Max( 0, MathF.Sin( t * 23 ) * MathF.Sin( t * 37 ) ), 1, 1);
					done = wear <= 0;
					break;
				case Kind.Grey:
					look = (0, 0, 1.9f, 1.25f, slow);
					done = t > FadeIn + Stays + FadeOut;
					break;
				case Kind.Red:
					look = (0, 0, 2, 1.2f, slow);
					red = slow;
					done = t > FadeIn + Stays + FadeOut;
					break;
				case Kind.Flashes:
					int step = (int)(t / FlashTime);
					look = step switch { 0 => (0, 0, 2.5f, 1.3f, 1), 1 => (0, 0, 1.2f, 1.2f, 1), 2 => (1.5f, 180, 2, 1.2f, 1), _ => (1, 0, 1.3f, 1.2f, Math.Clamp( 1 - (t - FlashTime * 4) / FlashFade, 0, 1 )) };
					done = t > FlashTime * 4 + FlashFade;
					break;
				case Kind.Flare:
					look = (0.6f, 0, 1.9f, 1.2f, slow);
					blur = slow * 0.05f;
					done = t > FadeIn + Stays + FadeOut;
					break;
			}
			if ( done ) _kind = null;
		}
		(_colors.Saturation, _colors.HueRotate, _colors.Brightness, _colors.Contrast, _colors.Blend) = (look.Saturation, look.Hue, look.Brightness, look.Contrast, look.Share);
		_blur.Size = blur;
		_split.Scale = split;
		Redness = red;
	}

	static T Add<T>( CameraComponent camera ) where T : Component, new()
	{
		var made = camera.AddComponent<T>();
		made.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
		return made;
	}

	void Clear()
	{
		if ( _colors.IsValid() ) _colors.Destroy();
		if ( _blur.IsValid() ) _blur.Destroy();
		if ( _split.IsValid() ) _split.Destroy();
		Redness = 0;
		(_colors, _blur, _split) = (null, null, null);
	}
}
