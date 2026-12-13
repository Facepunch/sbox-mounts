namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class FinaleView : Component
{
	[Property] public LevelTransition Transition { get; set; }
	[Property] public bool PlayerStart { get; set; }
	[Property] public Vector3 Start { get; set; }
	[Property] public Model Ranger { get; set; }
	[Property] public Sandbox.Animation.Graph Run { get; set; }
	[Property] public Sandbox.Animation.Graph Idle { get; set; }
	[Property] public Decoy.Stop[] Route { get; set; }
	[Property] public int LoopTo { get; set; }
	private bool used;

	public void Activate()
	{
		if ( used || !Transition.IsValid() || !Transition.BeginCutscene( GameObject ) ) return;
		used = true;
		if ( Ranger is not { IsError: false } || Route is not { Length: > 0 } ) return;
		var start = PlayerStart && Scene.GetAll<PlayerController>().FirstOrDefault( p => p.Active ) is { } player
			? player.WorldPosition + Vector3.Up * 24 : Start;
		var go = new GameObject( GameObject, true, "Ranger" ) { WorldPosition = CutsceneMovement.SpawnPosition( Scene, start ) };
		var visual = go.AddComponent<SkinnedModelRenderer>();
		visual.Model = Ranger;
		visual.UseAnimGraph = true;
		visual.Animation.Graph = Run;
		var hull = go.AddComponent<BoxCollider>();
		hull.Scale = new Vector3( 32, 32, 56 );
		hull.Center = Vector3.Up * 4;
		hull.IsTrigger = true;
		go.AddComponent<Rigidbody>().MotionEnabled = false;
		go.AddComponent<Decoy>().View = this;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}
}
