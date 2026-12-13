namespace Quake.Mods.Rogue;

[Hide]
public sealed class PlasmaArc : Component
{
	private readonly LightningBeam beam = new();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Show( Vector3 start, Vector3 end, string path )
	{
		if ( Application.IsHeadless || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( true, "Plasma arc" ) { WorldPosition = start, NetworkMode = NetworkMode.Never };
		go.AddComponent<PlasmaArc>().beam.Show( go.Scene.SceneWorld, model, end, start );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.2f;
	}

	protected override void OnDestroy() => beam.Clear();
}
