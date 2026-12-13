using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>UE2's <c>LT_Flicker</c>: the light's brightness jumps randomly every frame around its set value.</summary>
[Title( "Killing Floor Light Flicker" )]
[Category( "Killing Floor" )]
[Icon( "flare" )]
public sealed class KfLightFlicker : Component
{
	[Property] public PointLight Light { get; set; }
	/// <summary>Lowest brightness as a fraction of the set colour.</summary>
	[Property, Range( 0, 1 )] public float Minimum { get; set; } = 0.6f;

	Color _base;

	protected override void OnStart() => _base = Light?.LightColor ?? default;

	protected override void OnUpdate()
	{
		if ( Light.IsValid() ) Light.LightColor = _base * Game.Random.Float( Minimum, 1f );
	}
}
