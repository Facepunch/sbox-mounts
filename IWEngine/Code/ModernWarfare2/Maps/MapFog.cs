using Sandbox.Rendering;

namespace IWEngine.ModernWarfare2;

/// <summary>The fog of a map.</summary>
static class MapFog
{
	public static void PutUp( GameObject on, MapScript.Haze haze )
	{
		var fog = on.AddComponent<Fog>();
		fog.Mode = FogMode.Exponential;
		fog.Color = Real( haze.Color );
		// The engine would take the colour of the sky, and add a glare around the sun that the game doesn't have
		fog.ColorSource = FogColorSource.Constant;
		fog.SunLightingEnabled = false;
		if ( haze.Sun is { } sun )
		{
			// Some maps have another colour towards the sun
			fog.DirectionalColorEnabled = true;
			(fog.Color, fog.SecondaryColor, fog.ColorDirection) = (Real( sun.Color ), Real( haze.Color ), sun.Way);
		}
		fog.StartDistance = haze.Start;
		// The game says how far away half of everything is hidden, and the engine wants to know where all but 1/e is
		fog.AttenuationDistance = MathF.Max( 1, haze.Half ) / MathF.Log( 2 );
		fog.MaximumOpacity = Math.Clamp( haze.Most, 0, 1 );
		// The sky has its own already
		fog.SkyAffect = 0;
		fog.HeightEnabled = false;
	}

	static Color Real( Color color ) => new( RealLight.Linear( color.r ), RealLight.Linear( color.g ), RealLight.Linear( color.b ) );
}
