using Sandbox.Rendering;

namespace IWEngine.CallOfDuty4;

/// <summary>The fog of a map.</summary>
static class MapFog
{
	public static void PutUp( GameObject on, MapScript.Haze haze )
	{
		var fog = on.AddComponent<Fog>();
		fog.Mode = FogMode.Exponential;
		fog.Color = new( RealLight.Linear( haze.Color.r ), RealLight.Linear( haze.Color.g ), RealLight.Linear( haze.Color.b ) );
		// The engine would take the colour of the sky, and add a glare around the sun that the game doesn't have
		fog.ColorSource = FogColorSource.Constant;
		fog.SunLightingEnabled = false;
		fog.StartDistance = haze.Start;
		// The game says how far away half of everything is hidden, and the engine wants to know where all but 1/e is
		fog.AttenuationDistance = MathF.Max( 1, haze.Half ) / MathF.Log( 2 );
		// The sky has its own already
		fog.SkyAffect = 0;
		fog.HeightEnabled = false;
	}
}
