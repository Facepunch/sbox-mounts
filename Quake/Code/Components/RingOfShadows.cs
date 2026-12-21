namespace Quake;

[Hide]
public sealed class RingOfShadows : Powerup
{
	protected override string WarningMessage => "Ring of Shadows magic is fading";
	[Sync( SyncFlags.FromHost )] public string EyesPath { get; set; }
	private TimeUntil nextSound, nextRefresh;
	private GameObject eyes;
	private readonly Dictionary<ModelRenderer, SceneObject> hidden = [];

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || !Effective || nextSound > 0 || EffectSound is null ) return;
		MapAudio.Play( EffectSound, WorldPosition, 0.5f );
		nextSound = Game.Random.Float( 1, 4 );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Effective || nextRefresh > 0 ) return;
		nextRefresh = 0.15f;
		if ( !eyes.IsValid() && EyesPath is not null && Model.Load( EyesPath ) is { IsError: false } model )
		{
			eyes = new GameObject( GameObject, true, "Ring eyes" ) { LocalPosition = Vector3.Up * 24, NetworkMode = NetworkMode.Never };
			eyes.AddComponent<ModelRenderer>().Model = model;
		}
		foreach ( var (renderer, obj) in hidden )
		{
			if ( renderer.IsValid() && renderer.SceneObject == obj && renderer.GameObject.IsAncestor( GameObject ) ) continue;
			if ( obj.IsValid() ) obj.RenderingEnabled = true;
			hidden.Remove( renderer );
		}
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
		{
			var obj = renderer.SceneObject;
			if ( renderer.GameObject == eyes || !obj.IsValid() || !obj.RenderingEnabled ) continue;
			hidden[renderer] = obj;
			obj.RenderingEnabled = false;
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var obj in hidden.Values )
			if ( obj.IsValid() ) obj.RenderingEnabled = true;
		hidden.Clear();
		if ( eyes.IsValid() ) eyes.Destroy();
	}
}
