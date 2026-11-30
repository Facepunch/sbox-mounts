namespace CreationEngine;

/// <summary>
/// Gives the ambient light of the light probe next to it to what the engine doesn't give any, such as aggregates. It's the
/// same throughout the scene.
/// </summary>
[Title( "Creation Engine Ambient" )]
[Category( "Creation Engine" )]
[Icon( "wb_iridescent" )]
[Hide]
public sealed class CreationAmbient : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	protected override void OnPreRender()
	{
		var texture = GetComponent<LightProbeVolume>() is { Active: true } probe ? probe.Texture : null;
		Scene.RenderAttributes.Set( "HasCreationAmbient", texture.IsValid() );
		if ( texture.IsValid() )
			Scene.RenderAttributes.Set( "CreationAmbient", texture );
	}

	protected override void OnDisabled() => Scene?.RenderAttributes.Set( "HasCreationAmbient", false );
}
