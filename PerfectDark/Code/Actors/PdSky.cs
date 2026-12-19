using Sandbox;

namespace PerfectDark;

/// <summary>
/// A level's sky colour: what the game clears the screen to before drawing a level (its
/// environment row's sky colour, src/game/env.c). The camera belongs to whoever plays the level,
/// so the colour is handed to whichever camera is drawing it.
/// </summary>
public sealed class PdSky : Component
{
	[Property] public Color Color { get; set; } = Color.Black;

	protected override void OnUpdate()
	{
		if ( Scene.Camera is { } camera && camera.BackgroundColor != Color ) camera.BackgroundColor = Color;
	}
}
