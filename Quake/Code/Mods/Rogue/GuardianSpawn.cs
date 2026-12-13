namespace Quake.Mods.Rogue;

[Hide]
public sealed class GuardianSpawn : Component
{
	[Property] public string Prefab { get; set; }
	[Property] public Transform[] Destinations { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public Doo OnKilled { get; set; }
	private bool pending;
	private TimeUntil remaining;

	public void Activate()
	{
		if ( !Networking.IsHost || pending ) return;
		pending = true;
		remaining = Delay > 0 ? Delay : 0.1f;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !pending || remaining > 0 ) return;
		remaining = 0.1f;
		var hull = new BBox( new Vector3( -16, -16, -24 ), new Vector3( 16, 16, 32 ) );
		if ( Scene.Trace.Box( hull, WorldPosition, WorldPosition ).WithoutTags( "world", "trigger" ).Run().StartedSolid ) return;
		pending = false;
		if ( PrefabFile.Load( Prefab ) is not { } prefab ) return;
		var actor = GameObject.Clone( prefab, new Transform( WorldPosition - Vector3.Up * 24, WorldRotation ) );
		var guardian = actor.GetComponent<Guardian>();
		guardian.Level = Level;
		guardian.CopyPrefab = Prefab;
		guardian.Destinations = Destinations;
		guardian.OnKilled = OnKilled;
		if ( Networking.IsActive ) actor.NetworkSpawn();
		GameObject.Destroy();
	}
}
