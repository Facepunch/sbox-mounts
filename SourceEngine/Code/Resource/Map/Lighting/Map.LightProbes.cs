namespace Source1;

partial class MapLoader
{
	private BspProbeTextures _probeTextures;

	private void BuildLightProbes( GameObject world, MapLightingBuilder lightingBuilder, Task<MapLightingBuilder.PreparedProbes> probes, bool skybox = false )
	{
		_probeTextures = new BspProbeTextures( ResourcePrefix );
		var prepared = probes is null ? lightingBuilder.PrepareLightProbes( skybox, _lighting ) : probes.GetAwaiter().GetResult();
		lightingBuilder.BuildLightProbes( world, skybox, _probeTextures, prepared );
	}
}
