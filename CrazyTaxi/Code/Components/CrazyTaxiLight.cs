namespace CrazyTaxi;

/// <summary>
/// Tells the game's materials they're in one of its own maps, so they light themselves the way it does, and where its
/// light comes from. Without it (its props in other maps) the scene's lights light them.
/// </summary>
public sealed class CrazyTaxiLight : Component, Component.ExecuteInEditor
{
	/// <summary>Towards the light.</summary>
	[Property] public Vector3 Direction { get; set; } = Vector3.Up;

	protected override void OnEnabled() => Apply( 1 );
	protected override void OnUpdate() => Apply( 1 );
	protected override void OnDisabled() => Apply( 0 );

	void Apply( float on )
	{
		Scene?.RenderAttributes.Set( "CrazyTaxiStage", on );
		Scene?.RenderAttributes.Set( "CrazyTaxiLightDir", Direction );
	}
}
