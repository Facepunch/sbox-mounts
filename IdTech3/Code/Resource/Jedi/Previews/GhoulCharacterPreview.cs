namespace IdTech3.jedi;

internal sealed class GhoulCharacterPreview : JediPreviewSceneResource
{
	protected override void BuildScene()
	{
		var paths = new[]
		{
			"kyle",
			"luke",
			"stormtrooper"
		};
		for ( int i = 0; i < paths.Length; i++ )
		{
			var go = new GameObject( paths[i] );
			go.WorldPosition = new Vector3( 0, (i - 1) * 48, 0 );
			var renderer = go.Components.Create<SkinnedModelRenderer>();
			renderer.Model = Model.Load( $"mount://jediacademy/models/players/{paths[i]}/model.glm.vmdl" );
			renderer.UseAnimGraph = false;
			renderer.Sequence.Name = i == 0 ? "idle" : i == 1 ? "walk" : "run";
			renderer.PlayAnimationsInEditorScene = true;
		}

		var sun = new GameObject( "Preview Sun" );
		sun.WorldRotation = Rotation.From( new Angles( 35, -145, 0 ) );
		sun.Components.Create<DirectionalLight>().LightColor = Color.White * 2;
		var fill = new GameObject( "Preview Fill" );
		fill.WorldRotation = Rotation.From( new Angles( 35, -145, 0 ) );
		fill.Components.Create<DirectionalLight>().LightColor = Color.White * 0.6f;
		var cameraObject = new GameObject( "Character Preview Camera" );
		cameraObject.WorldPosition = new Vector3( 230, 120, 55 );
		cameraObject.WorldRotation = Rotation.LookAt( new Vector3( 0, 0, 12 ) - cameraObject.WorldPosition );
		var camera = cameraObject.Components.Create<CameraComponent>();
		camera.FieldOfView = 45;
		camera.BackgroundColor = new Color( 0.08f, 0.1f, 0.13f );
		camera.EnablePostProcessing = false;
	}
}
