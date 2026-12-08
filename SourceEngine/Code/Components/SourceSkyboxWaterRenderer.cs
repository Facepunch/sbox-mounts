namespace Source1;

public sealed class SourceSkyboxWaterRenderer : ModelRenderer
{
	protected override SceneObject CreateSceneObject( Model model )
	{
		var surface = base.CreateSceneObject( model );
		// Cheap skybox water writes its own depth. A separate prepass can leave only the camera clear color.
		surface.Flags.WantsPrePass = false;
		return surface;
	}
}
