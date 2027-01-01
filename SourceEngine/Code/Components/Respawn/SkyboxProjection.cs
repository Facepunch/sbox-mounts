namespace Source1;

/// <summary>
/// Configures isolated 3D skybox render attributes so miniature vista cards stay inside the near plane
/// when rendered from the main camera via SceneSkybox3D.
/// </summary>
[Hide]
public sealed class RespawnSkyboxProjection : Component, Component.ExecuteInEditor, Component.DontExecuteOnServer
{
	private const float SkyProjectionNear = 0.001f;

	private bool CanApply => !Application.IsHeadless && !Application.IsDedicatedServer && Scene.IsValid() && Scene.SceneWorld.IsValid();

	protected override void OnEnabled()
	{
		if ( !CanApply )
			return;
		// Kept on the scene rather than stamped per skybox ModelRenderer: setting SceneObject.Attributes disqualifies
		// every object from Borealis GPU-driven Resident culling, and r2_model.shader (ISurface) does not read
		// R2SkyProjectionNear.
		Scene.RenderAttributes.Set( "R2SkyProjectionNear", SkyProjectionNear );
	}

	protected override void OnDisabled()
	{
		if ( !Scene.IsValid() || !Scene.SceneWorld.IsValid() )
			return;
		Scene.RenderAttributes.Set( "R2SkyProjectionNear", 0f );
	}
}
