namespace Source1.JabroniBrawl;

[Hide]
public sealed class HallucinationProp : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	internal static HallucinationProp Create( MapEntity entity, GameObject world )
	{
		if ( entity.Get( "model" ) is not { Length: > 0 } model ) return null;
		var prop = new GameObject( world, false, entity.Get( "targetname", "Hallucination prop" ) )
		{
			LocalTransform = new Transform( entity.Vector( "origin" ), Rotation.From( entity.Angles ) )
		};
		var hallucination = prop.AddComponent<HallucinationProp>();
		var renderer = prop.AddComponent<SkinnedModelRenderer>();
		hallucination.Renderer = renderer;
		renderer.UseAnimGraph = false;
		renderer.Enabled = false;
		var mounted = prop.AddComponent<MountedModel>();
		mounted.ModelPath = model;
		mounted.MountName = Mount.GameId;
		mounted.Renderer = renderer;
		prop.Enabled = true;
		return hallucination;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Renderer.IsValid() ) return;
		Renderer.Enabled = Scene.GetAllComponents<HallucinationExposure>().Any( exposure => exposure.Exposed
			&& exposure.GameObject.Parent?.GetComponent<PlayerController>() is { IsValid: true, IsProxy: false } );
	}
}
