namespace BlackOps2;

/// <summary>How the air looks somewhere.</summary>
readonly record struct AirLook( Color Color, float Start, float End, float Height, float Base )
{
	public AirLook Toward( AirLook goal, float share ) => new( Color.Lerp( Color, goal.Color, share ), MathX.Lerp( Start, goal.Start, share ), MathX.Lerp( End, goal.End, share ), MathX.Lerp( Height, goal.Height, share ), MathX.Lerp( Base, goal.Base, share ) );
}

/// <summary>The fog that hides what's far away. It changes with where someone looks from, as each part of a map has its own.</summary>
[Hide]
public sealed class MapFog : Component
{
	/// <summary>How fast it changes: most of the way in about a second.</summary>
	const float Speed = 2;

	internal MapLight Light { get; set; }
	/// <summary>Which of its fogs a map shows now.</summary>
	internal uint Bank { get; set; } = 1;

	AirLook? _shown;

	protected override void OnPreRender()
	{
		if ( Light is null || !Scene.Camera.IsValid() || GetComponent<GradientFog>() is not { } fog ) return;
		if ( ZombiesMode.FogBank( Scene ) is { } bank ) Bank = bank;
		var goal = Light.AirAt( Scene.Camera.WorldPosition, Bank );
		_shown = _shown is { } before ? before.Toward( goal, 1 - MathF.Exp( -Speed * Time.Delta ) ) : goal;
		var look = _shown.Value;
		fog.Color = look.Color;
		fog.StartDistance = look.Start;
		fog.EndDistance = look.End;
		fog.FalloffExponent = MapLight.AirCurve;
		fog.Height = look.Height;
		fog.VerticalFalloffExponent = 1;
		WorldPosition = Vector3.Up * look.Base;
	}
}
